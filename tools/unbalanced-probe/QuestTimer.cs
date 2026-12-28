using System.Numerics;
using DdoMeter;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;

namespace Unbalanced;

// All mutations are under the probe lock. Keep early action times while quest metadata loads.
internal sealed class QuestTimer
{
    public uint Quest {get;private set;}
    public long? Start {get;private set;}
    public long? End {get;private set;}
    public string? Reason {get;private set;}
    public bool Partial {get;private set;}
    public bool Loading {get;private set;}
    public bool Waiting {get;private set;}=true;
    public int Generation {get;private set;}
    (long Time,string Reason)? first;
    long? completion;
    bool entry;
    Vector3? position;
    int steps;
    long firstMove;

    public void Portal()
    {
        Generation++;
        Loading=true;
        Waiting=false;
        first=null;
        completion=null;
        position=null;
        steps=0;
    }
    public void Area()
    {
        if(!Loading && !Waiting){first=null;completion=null;}
        Generation++;
        entry=true;
        Loading=false;
        Waiting=true;
        position=null;
        steps=0;
    }
    public void Resolve(uint quest)
    {
        if(Loading || !Waiting)return;
        Waiting=false;
        if(quest!=Quest || End!=null || Quest==0){
            Quest=quest;
            Start=null; End=null; Reason=null;
            Partial=!entry && quest!=0;
        }
        if(quest!=0 && first is {} action)Action(action.Time,action.Reason);
        if(quest!=0 && completion is long stop)Complete(stop);
        first=null;
        completion=null;
    }
    public void Action(long time,string reason)
    {
        if(Loading)return;
        if(Waiting){if(first==null || time<first.Value.Time)first=(time,reason);return;}
        if(Quest==0 || Start!=null || End!=null)return;
        Start=time;Reason=reason;
    }
    public void Move(long time,Vector3 point)
    {
        if(Loading || (!Waiting && (Start!=null || Quest==0)))return;
        var previous=position;
        position=point;
        if(previous==null)return;
        var distance=Vector3.Distance(point,previous.Value);
        // Ignore spawn jumps and require two successive small movement samples.
        if(!float.IsFinite(distance) || distance<.005f || distance>4f){steps=0;return;}
        if(steps++==0)firstMove=time;
        if(steps>=2)Action(firstMove,"movement");
    }
    public void Complete(long time)
    {
        if(Loading)return;
        if(Waiting){completion??=time;return;}
        if(Quest!=0 && Start is long start && time>=start)End??=time;
    }
    public long? Elapsed(long now)=>Start is long start?Math.Max(0,(End??now)-start):null;
}

#if DEV
public sealed partial class Plugin
{
    QuestTimer clock=new();
    long nextCheck,nextMovement;
    int checking=-1;
    uint area;
    long? recordedStart,recordedEnd;
    void ResetClock()
    {
        clock=new();
        area=0;
        nextCheck=nextMovement=0;
        checking=-1;
        recordedStart=recordedEnd=null;
    }
    void Timing(ProbeJournal active)
    {
        if(clock.Start is long start && start!=recordedStart){
            recordedStart=start;
            active.Write("questStart",new {questDid=clock.Quest,area,startedMs=start,reason=clock.Reason,partial=clock.Partial});
        }
        if(clock.End is long end && end!=recordedEnd){
            recordedEnd=end;
            active.Write("questEnd",new {questDid=clock.Quest,endedMs=end,durationMs=clock.Elapsed(end),partial=clock.Partial});
        }
    }
    Task Transit(string kind,uint? map=null){
        Transfer(kind=="portalStart",map);
        return Write(kind,()=>{
        if(kind=="portalStart")clock.Portal();
        else {
            if(map.HasValue)area=map.Value;
            clock.Area();
            nextCheck=(journal?.ElapsedMs??0)+350;
        }
        return new {area};
    });}
    void Act(string reason)
    {
        BeginAction(reason);
        if(journal is not {} active)return;
        clock.Action(active.ElapsedMs,reason);
        Timing(active);
    }
    void ScriptClock(ScriptEventArgs e,string name)
    {
        if(journal is not {} active)return;
        if(e.ScriptTargetIid==player && name=="Quest_Player__QuestComplete"){
            clock.Complete(active.ElapsedMs);
            Timing(active);
        }
        if(e.ScriptSourceIid==player && (name.StartsWith("Combat_Anim_Player___attk_",StringComparison.Ordinal) ||
            name.StartsWith("Combat_Anim_Agent___Cast_",StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Action_Monitor_Agent__Feat_",StringComparison.Ordinal) ||
            name.StartsWith("Skill_Anim_Player___",StringComparison.Ordinal) && name.EndsWith("_Start",StringComparison.Ordinal) ||
            name is "Combat_Commands_Player___Jumping" or "Combat_Commands_Player__eBlockStart"))Act(name);
    }
    void CheckClock(ProbeJournal active)
    {
        int generation;
        IDdoGameDataProvider provider;
        lock(gate){
            if(journal!=active || game==null || clock.Loading || clock.End!=null && !clock.Waiting)return;
            var now=active.ElapsedMs;
            if((clock.Waiting || clock.Quest!=0 && clock.Start==null) && now>=nextMovement){
                nextMovement=now+50;
                try {
                    if(entities.TryGetValue(player,out var actor) && actor.Position is {} pos){
                        clock.Move(now,pos);
                        Timing(active);
                    }
                } catch {entityErrors++;}
            }
            if(!clock.Waiting || now<nextCheck || checking==clock.Generation)return;
            generation=checking=clock.Generation;
            provider=game;
            nextCheck=now+500;
        }
        _=ResolveZone(provider,active,generation);
    }
    async Task ResolveZone(IDdoGameDataProvider provider,ProbeJournal active,int generation)
    {
        try {
            var quest=await provider.GetInstanceQuestDidAsync();
            var town=await provider.InTownAsync();
            lock(gate){
                if(journal!=active || generation!=clock.Generation)return;
                if(town==true || quest is >0){
                    clock.Resolve(town==true?0:quest!.Value);
                    active.Write("zone",new {areaDid=area,questDid=clock.Quest,town,partial=clock.Partial});
                    Timing(active);
                } else nextCheck=active.ElapsedMs+1000;
            }
        }catch{lock(gate)if(active==journal)entityErrors++;}
        finally {lock(gate)if(journal==active && checking==generation)checking=-1;}
    }
}
#endif
