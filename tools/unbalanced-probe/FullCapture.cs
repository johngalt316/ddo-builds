using System.Text.Json;
using System.Text.Json.Serialization;
using DdoMeter;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

public sealed partial class Plugin
{
    readonly Dictionary<ulong,IEntity> entities=new();
    readonly HashSet<ulong> pending=new();
    readonly Dictionary<ulong,long> refreshed=new();
    readonly Dictionary<(ulong,string),Dictionary<string,string>> snapshots=new();
    readonly Dictionary<ulong,object> vitals=new();
    readonly Dictionary<ulong,object> health=new();
    long nextPoll;
    bool TrackHp(ulong id)=>id!=player && (soloTarget==0 || id==soloTarget);
    void PollTarget(ProbeJournal active)
    {
        ulong id;
        lock(gate){
            var now=Environment.TickCount64;
            if(active!=journal || now<nextPoll)return;
            nextPoll=now+100;
            id=soloTarget!=0?soloTarget:selected;
            if(id==0 || id==player || !entities.ContainsKey(id))return;
        }
        _=Observe(active,id,"poll");
    }
    readonly Dictionary<ulong,int> maxima=new();
    readonly HashSet<uint> definitions=new();
    int clipped,entityErrors;
    static readonly JsonSerializerOptions json=new(){NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};
    void ResetActors()
    {
        health.Clear();nextPoll=0;
        entities.Clear(); pending.Clear(); refreshed.Clear(); snapshots.Clear(); vitals.Clear(); maxima.Clear(); definitions.Clear();
    }
    Task Write(string kind,Func<object> data)
    {
        if(journal is not {} active)return Task.CompletedTask;
        lock(gate){
            if(journal!=active || active.Done)return Task.CompletedTask;
            try { active.Write(kind,data()); } catch { errors++; }
        }
        return Task.CompletedTask;
    }
    object[] Fields(IEnumerable<IProperty>? values)
    {
        if(values==null)return [];
        List<object> list=[];
        int left=16384;
        foreach(var item in values){
            if(left<=0){clipped++;break;}
            try {list.Add(Field(item,0,ref left));}catch{errors++;}
        }
        return list.ToArray();
    }
    void Subscribe(IDdoEventProvider events)
    {
        events.OnStopScript.AddHandler(e=>OnScript(e,true));
        events.OnEnterPortalSpace.AddHandler(()=>Transit("portalStart"));
        events.OnExitPortalSpace.AddHandler(()=>Transit("portalExit"));
        events.OnMapAreaChange.AddHandler(map=>Transit("mapChange",map));
        events.OnWorldPropertiesReceived.AddHandler(e=>Write("world",()=>new {fields=Fields(e?.Properties)}));
        events.OnWorldPropertyReceived.AddHandler(e=>Write("worldUpdate",()=>new {fields=Fields([e])}));
        events.OnHotbarUsage.AddHandler(e=>{
            lock(gate) Act("hotbar");
            return Write("hotbar",()=>new {e.Bar,e.Slot,e.ShortcutType,e.ReferenceDid,
            item=Who(e.ItemIid),e.WeaponSet,e.MetamagicsOn,e.MetamagicsOff});});
        events.OnEffectExpress.AddHandler(e=>Write("express",()=>new {e.EffectDid,e.EffectId,e.Duration,e.StackSize,
            e.AblativeReduction,e.AblativeResistance,e.ApplicationTimestamp,fields=Fields(e.Properties)}));
        events.OnEffectDialog.AddHandler(e=>Write("effect",()=>new {e.EffectDid,e.EffectId,e.Duration,e.ApplicationTimestamp,
            e.EffectSpellDid,source=Who(unchecked((ulong)e.EffectSource)),originator=Who(unchecked((ulong)e.EffectOriginator)),
            fields=Fields(e.Properties)}));
        events.OnEffectUpdateDuration.AddHandler(e=>Write("duration",()=>new {e.EffectId,e.OriginalDuration,e.RemainingSeconds,e.IsPaused}));
        events.OnEffectSuppress.AddHandler(id=>Write("suppress",()=>new {id}));
        events.OnEffectAblativeUse.AddHandler(e=>Write("absorption",()=>new {e.EffectId,e.DamageAmount}));
        events.OnQuestExperienceReport.AddHandler(e=>{ReceiveReport(e);return Write("questReport",()=>new {e.CharacterLevel,e.Difficulty,e.QuestLevel,e.ReaperSkullLevel,e.ExperienceType,
            e.TotalXp,e.TotalReaperXp,e.BaseXp,e.BaseReaperXp,e.CompletionTime,e.Deaths,e.Reentries});});

        events.OnObjectDestroy.AddHandler(id=>{lock(gate)if(!entities.ContainsKey(id))return Task.CompletedTask;return Write("destroy",()=>{
            var actor=Who(id);
            entities.Remove(id);refreshed.Remove(id);vitals.Remove(id);maxima.Remove(id);health.Remove(id);
            snapshots.Remove((id,"instance"));snapshots.Remove((id,"detailed"));
            return new {actor};
        });});
        events.OnSelectObject.AddHandler(id=>ObjectEvent(id,true));
        events.OnObjectUpdate.AddHandler(id=>ObjectEvent(id,false));
    }
    Task ObjectEvent(ulong id,bool selected)
    {
        if(journal is not {} active)return Task.CompletedTask;
        lock(gate){
            if(journal!=active || active.Done)return Task.CompletedTask;
            if(!selected && id!=player && !entities.ContainsKey(id))return Task.CompletedTask;
            active.Write(selected?"focus":"update",new {actor=Who(id)});
        }
        return Observe(active,id,selected?"focus":"update");
    }
    void Sample(ProbeJournal active,ulong id,IEntity entity,string reason)
    {
        if(entity.HitPoints_Max is >0 and int max && maxima.GetValueOrDefault(id)!=max){
            maxima[id]=max;
            active.Write("maxHp",new {actor=Who(id),max,did=entity.WeenieId});
        }
        if(TrackHp(id) && entity.HitPoints_Max is >0 && entity.HitPoints_Current is int hp){
            var snapshot=new {hp,max=entity.HitPoints_Max,temp=entity.HitPoints_Temp};
            if(!snapshot.Equals(health.GetValueOrDefault(id))){
                health[id]=snapshot;
                active.Write("targetHp",new {actor=Who(id),hp,snapshot.max,snapshot.temp,reason});
            }
        }
        if(id!=soloTarget)return;
        var state=new {hp=entity.HitPoints_Current,max=entity.HitPoints_Max,temp=entity.HitPoints_Temp,
            sp=entity.SpellPoints_Current,maxSp=entity.SpellPoints_Max,tempSp=entity.SpellPoints_Temp,
            ki=entity.Ki_Current,maxKi=entity.Ki_Max};
        if(vitals.TryGetValue(id,out var prior)&&state.Equals(prior))return;
        vitals[id]=state;
        active.Write("vitals",new {actor=Who(id),state.hp,state.max,state.temp,state.sp,state.maxSp,state.tempSp,state.ki,state.maxKi,reason});
    }
    void Snapshot(ProbeJournal active,ulong id,string scope,IPropertyCollection? data)
    {
        if(data?.Properties is not {} props)return;
        var key=(id,scope);
        snapshots.TryGetValue(key,out var old);
        Dictionary<string,string> next=new();
        Dictionary<uint,int> counts=new();
        List<object> changes=[];
        foreach(var item in props){
            var index=counts.GetValueOrDefault(item.PropertyId);
            counts[item.PropertyId]=index+1;
            var path=$"{item.PropertyId}:{index}";
            int remaining=16384;
            var field=Field(item,0,ref remaining);
            var encoded=JsonSerializer.Serialize(field,json);
            next[path]=encoded;
            if(old?.GetValueOrDefault(path)!=encoded)changes.Add(new {path,field});
        }
        if(old!=null)foreach(var path in old.Keys)if(!next.ContainsKey(path))changes.Add(new {path,removed=true});
        if(old==null || changes.Count>0)active.Write("entityFields",new {actor=Who(id),scope,baseline=old==null,changes});
        snapshots[key]=next;
    }
    // SDK entity fetches can take a frame. Do not wait for them inside the recording lock.
    async Task Observe(ProbeJournal active,ulong id,string reason)
    {
        if(id==0)return;
        IEntity? entity;
        IDdoGameDataProvider provider;
        lock(gate){
            if(journal!=active || active.Done || game==null)return;
            provider=game;
            if(entities.TryGetValue(id,out entity)){
                if(TrackHp(id) || !maxima.ContainsKey(id))try {Sample(active,id,entity,reason);}catch{entityErrors++;}
                if(!TrackHp(id) && id!=player && maxima.ContainsKey(id))return;
                if(Environment.TickCount64-refreshed.GetValueOrDefault(id)<(id==player?250:100))return;
            }
            if(!pending.Add(id))return;
            refreshed[id]=Environment.TickCount64;
        }
        try {
            if(entity==null)entity=await provider.GetEntityAsync(id);
            else await entity.UpdateAsync();
            lock(gate){
                if(journal!=active || active.Done || !refreshed.ContainsKey(id))return;
                if(entity==null || entity.InstanceId!=id){entityErrors++;return;}
                if(id!=player && (Id(entity.InstanceProperties,P.Entity_IsPlayer)>0 || Id(entity.WeeniePropertyCollection,P.Entity_IsPlayer)>0))return;
                entities[id]=entity;
                if(TrackHp(id) || !maxima.ContainsKey(id))Sample(active,id,entity,reason);
                if(id!=player)return;
                Snapshot(active,id,"instance",entity.InstanceProperties);
                Snapshot(active,id,"detailed",entity.DetailedProperties);
                if(entity.WeeniePropertyCollection is {} template && entity.WeenieId is uint did && definitions.Add(did))
                    active.Write("definition",new {actor=Who(id),did=entity.WeenieId,fields=Fields(template.Properties)});
            }
        } catch {lock(gate)if(journal==active)entityErrors++;}
        finally {lock(gate)if(journal==active)pending.Remove(id);}
    }
}
