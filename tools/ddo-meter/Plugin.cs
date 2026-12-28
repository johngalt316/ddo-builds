using System.Text.Json;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Plugins;

namespace DdoMeter;

public sealed class Plugin : IDdoPlugin
{
    public Guid PluginId => new("268b61d9-e40d-43cb-b434-738bf7df2b58");
    public GameId Game => GameId.DDO;
    public string PluginKey => "ddobuilds-target-meter";
    public string Name => MeterConnection.Label;
    public string Description => "Target HP loss per second and combat event diagnostics";
    public string Author => "Kemton";
    public Version Version { get; } = new(typeof(Plugin).Assembly.GetName().Version!.ToString(3));
    readonly object gate = new();
    Meter meter = new();
    AttackContext actions=new();

    readonly Dictionary<ulong,Meter> extras=new();
    Meter Track(ulong id)
    {
        var next=new Meter();
        next.Observed+=d=>{
            run.Add(d,id);
            if(!pinned || id==target) segment.Add(d,id);
        };
        return next;
    }

    void Focus(ulong id,long now)
    {
        if(id==target) return;
        var old=meter;
        if(target!=0 && old.Pending(now)) extras[target]=old;
        else old.Finish();
        meter=extras.Remove(id,out var existing) ? existing : Track(id);
        meter.History.Clear();
        meter.History.AddRange(old.History);
        old.History.Clear();
        run.ForgetTarget();
        target=id;
        probe?.ProbeFocus(now,id);
    }
    IDdoGameDataProvider game = null!;
    MeterUi ui = null!;
    ulong target, player;
    readonly Dictionary<ulong,string> actors = new();
    string label = "Select a target";
    ZoneReader zones = null!;
    Zone zone = Zone.Empty;
    string? gameBuild;
    Instance run = new(Environment.TickCount64);
    UploadSegment segment=new(false);
    internal CompletionStore Completions {get;init;}=new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DdoMeter","Completions"));
    internal bool CountOverkill {get;set;}
    bool remembered;
    string? completionError;
    void SaveCompletion(bool closing=false)
    {
        if(remembered || !segment.Finished || (!closing && segment.CanSettle)) return;
        try {
            var data=segment.Snapshot(zone,Version.ToString(),gameBuild);
            var info=new Completion(data.Id,DateTime.UtcNow,pinned?"Target":"Instance",
                pinned?label:zone.Place+" "+zone.Difficulty,segment.DurationMs,segment.Damage);
            Completions.Remember(info,data,Completions.Enabled);
            remembered=true;
            completionError=null;
        } catch(InvalidOperationException ex) { completionError=ex.Message; }
    }
    void BeginSegment(bool focused)
    {
        SaveCompletion(true);
        remembered=false;
        segment=new(focused,()=>ClockNow);
    }
    internal string? CompletionError=>completionError??Completions.Warning;
    long? pausedAt;
    long pausedDuration;
    long ClockNow { get { lock(gate) return (pausedAt ?? Environment.TickCount64)-pausedDuration; } }
    internal bool Capturing { get { lock(gate) return !pausedAt.HasValue; } }
    internal void SetCapture(bool enabled)
    {
        lock(gate)
        {
            if(enabled==!pausedAt.HasValue) return;
            if(!enabled)
            {
                if(trace!=null) throw new InvalidOperationException("Export the active trace before pausing.");
                SaveCompletion(true);
                EndProbe("paused");
                pausedAt=Environment.TickCount64;
                // Don't attribute HP changes or pending hits across an unobserved interval.
                meter.Finish();
                extras.Clear();
                run.ClearSamples();
                actions=new();
                return;
            }
            pausedDuration+=Environment.TickCount64-pausedAt!.Value;
            pausedAt=null;
            BeginSegment(pinned);
            nextZone=0;
        }
        Tick();
    }
    readonly List<object> previous = new();
    long nextZone;
    bool pinned;
    bool inferredTarget;
    Trace? trace,probe;
    ProbeJournal? journal;
    string? lastProbeStatus;
    int marker;
    internal string MarkProbe()
    {
        lock(gate)
        {
            if(journal==null)return "Probe off";
            journal.Write("mark",new {trial=++marker});
            return $"Trial {marker} marked.";
        }
    }
    internal bool Probing { get { lock(gate) return journal!=null; } }
    internal string StartProbe(string folder)
    {
        var self=game.GetCurrentCharacterId();
        lock(gate)
        {
            if(stopped || self is null or 0) throw new InvalidOperationException("Log in to a character first.");
            if(pausedAt.HasValue) throw new InvalidOperationException("Enable Capture first.");
            if(trace!=null || journal!=null) throw new InvalidOperationException("Finish the current recording first.");
            player=self.Value;
            gameBuild??=GameVersion.Read(game);
            journal=new ProbeJournal(folder,Version.ToString(),gameBuild,pinned);
            marker=0;
            probe=new Trace(game,player,0,ClockNow,journal:journal);
            lastProbeStatus=null;
            journal.Zone(zone,gameBuild,pinned);
            probe.ProbeFocus(ClockNow,target);
            foreach(var id in new[]{player,target}.Where(id=>id!=0))
            {
                try { if(game.GetEntity(id) is {} actor) probe.SampleEntity(ClockNow,id,actor,"start"); }
                catch {probe.Errors++;}
            }
            return journal.FilePath;
        }
    }
    internal string EndProbe(string reason="manual")
    {
        lock(gate)
        {
            if(journal==null)return lastProbeStatus??"Probe off";
            journal.Write("delivery",new {scripts=probe?.Delivery(),errors=probe?.Errors});
            journal.Stop(reason);
            lastProbeStatus=journal.Failed?"Probe write failed. Check disk space.":journal.Full?"Probe stopped at size limit.":"Probe saved locally.";
            probe=null;
            journal=null;
            return lastProbeStatus;
        }
    }
    long started;
    bool stopped;
    public IPluginUI GetPluginUI() => ui;

    public void Initialize(IDdoGameDataProvider provider, string folder)
    {
        game = provider;
        gameBuild=GameVersion.Read(provider);
        zones = new ZoneReader(game);
        ui = new MeterUi(this);
        var events = game.EventProvider;
        events.OnRunScript.AddHandler(e => {
            lock (gate)
            {
                if (stopped || pausedAt.HasValue) return Task.CompletedTask;
                var receiver=e.ScriptTargetIid;
                if(pinned && receiver!=target && receiver!=player && receiver!=0) return Task.CompletedTask;
                if(trace!=null || probe!=null) Record((t,n)=>t.Script(n,e));
                var effect=((VoK.Sdk.Ddo.Enums.FX)e.FxId).ToString();
                var stamp=ClockNow;
                if(receiver==player && player!=0 && effect=="Quest_Player__QuestComplete" &&
                    !pinned && zone.QuestId!=0 && segment.QuestComplete()) SaveCompletion();
                if(pinned && receiver==target && effect is "SL_OnDeath" or "Death_RunScriptLinks" or "Death_Agent__Fatality")
                {
                    segment.TargetDied();
                    SaveCompletion();
                }
                if(pinned && e.ScriptSourceIid==player && player!=0 &&
                    (receiver==player || receiver==target || receiver==0) &&
                    (effect.StartsWith("Combat_Anim_Player___attk_",StringComparison.Ordinal) ||
                     effect.StartsWith("Combat_Anim_Agent___Cast_",StringComparison.OrdinalIgnoreCase) ||
                     effect.StartsWith("Combat_Anim_Player___Cast_",StringComparison.OrdinalIgnoreCase) ||
                     effect.StartsWith("Combat_Callbacks_Player__",StringComparison.Ordinal) ||
                     effect.StartsWith("Action_Monitor_Agent__Feat_",StringComparison.Ordinal) ||
                     effect=="Action_Monitor_Agent__TacticalFeat" ||
                     (effect.StartsWith("Spell_",StringComparison.Ordinal) && effect.EndsWith("_Agent__EffectMonitor",StringComparison.Ordinal))))
                    segment.FirstAction();
                uint? parent=null;
                if(player!=0 && e.ScriptSourceIid==player && effect=="Combat_OnHit_Agent__Melee")
                {
                    try
                    {
                        var actor=game.GetEntity(player);
                        if(actor is { IsDeleted:false } && actor.InstanceId==player)
                        {
                            const uint key=(uint)VoK.Sdk.Enums.DdoProperty.Action_Agent_m_didCurrentParentAction;
                            var prop=actor.InstanceProperties?.Properties?.GetValueOrDefault(key) ?? actor.GetProperty(key);
                            if(prop?.PropertyId==key) parent=Convert.ToUInt32(Trace.Number(prop));
                        }
                    }
                    catch { /* A missing parent leaves the ordinary melee signal intact. */ }
                }
                if(player!=0 && (receiver==player || e.ScriptSourceIid==player))
                {
                    var hate=effect=="Abilities_Barbarian_Player__HateTrigger" ||
                        e.SecondaryFxId==(uint)VoK.Sdk.Ddo.Enums.FX.Abilities_Barbarian_Player__HateTrigger;
                    if(hate) run.Signal(stamp,"Hate trigger FX");
                    if((trace!=null || probe!=null) && (hate || effect=="Combat_OnHit_Agent__Melee" ||
                        effect.StartsWith("Combat_Callbacks_Player__") || effect.StartsWith("Combat_Anim_Player___attk_")))
                        Record((t,n)=>t.AttackSample(n,effect,receiver));
                }
                if(player!=0 && receiver==player && e.ScriptSourceIid==player &&
                    effect.StartsWith("Spell_") && effect.EndsWith("_Agent__EffectMonitor"))
                {
                    var name=effect[6..^"_Agent__EffectMonitor".Length];
                    run.Signal(stamp,name=="Moonlance" ? "Moonlance FX (cold, user label)" : $"{name} FX","Self",name);
                }
                if(effect is "OnDamage" or "OnPhysicalDamage" or "Combat_OnHit_Agent__HealSpell")
                {
                    if(receiver!=0 && (receiver==player || receiver==target || (player!=0 && e.ScriptSourceIid==player)))
                    {
                        var to=receiver==player?"Self":receiver==target?"Target":"Other";
                        if(effect=="Combat_OnHit_Agent__HealSpell")
                            run.HealSignal(stamp,e.ScriptSourceIid==0?"Unknown":e.ScriptSourceIid==player?"Self":"Other",to);
                        else run.Signal(stamp,$"{to} {effect}");
                        InspectProperties(receiver);
                    }
                    return Task.CompletedTask;
                }
                var outgoing=player!=0 && e.ScriptSourceIid==player && receiver!=0 && receiver!=player;
                if(player!=0 && receiver==player && e.ScriptSourceIid==player)
                    actions.Observe(ClockNow,((VoK.Sdk.Ddo.Enums.FX)e.FxId).ToString(),e.SecondaryFxId);
                if ((target != 0 && receiver == target) || outgoing || extras.ContainsKey(receiver))
                {
                    var fx = ((VoK.Sdk.Ddo.Enums.FX)e.FxId).ToString();
                    if (fx.StartsWith("Combat_OnHit_Agent__",StringComparison.OrdinalIgnoreCase))
                    {
                        var id = e.ScriptSourceIid;
                        if (!actors.TryGetValue(id,out var source))
                            actors[id] = source = id == 0 ? "Unknown" : id == player ? "Self" : $"Other {actors.Count+1}";
                        var now=ClockNow;
                        var inferred=outgoing && fx=="Combat_OnHit_Agent__Melee" ? actions.Resolve(now,e.SecondaryFxId) : null;
                        if(outgoing && fx=="Combat_OnHit_Agent__Melee" && inferred==null &&
                            MeleeModifier.Matches(parent,e.SecondaryFxId))
                        {
                            inferred=MeleeModifier.Label;
                            Record((t,n)=>t.Add(n,"meleeModifier",new { modifier="Hate",parent,target=run.TargetLabel(receiver) }));
                        }
                        var signalName=inferred ?? fx["Combat_OnHit_Agent__".Length..];
                        run.Signal(now,signalName+" signal",$"{source} → {run.TargetLabel(receiver)}",signalName);
                        bool attack=fx is "Combat_OnHit_Agent__Melee" or "Combat_OnHit_Agent__Ranged"
                            || fx.EndsWith("Spell",StringComparison.Ordinal);
                        if (outgoing && receiver!=target && !pinned && (trace==null || target==0) && attack)
                        {
                            try
                            {
                                var selection=game.GetSelectedObjectId();
                                if (selection==receiver || (target==0 && (selection is null or 0 || selection==player)))
                                {
                                    var entity=game.GetEntity(receiver);
                                    if(entity is { IsDeleted:false })
                                    {
                                        Focus(receiver,now);
                                        inferredTarget=true;
                                        label=entity.Name ?? "Attack target";
                                        meter.Sample(now,entity.HitPoints_Current,entity.HitPoints_Max);
                                        Record((t,n)=>{
                                            t.ChangeTarget(n,receiver,meter.Hp);
                                            if(t.Scan!=null) t.ScanEntity(n,receiver,entity);
                                        });
                                    }
                                }
                            }
                            catch { /* Keep the signal even if the entity is gone. */ }
                        }
                        var cast=outgoing && fx=="Combat_OnHit_Agent__Melee" ? actions.MatchedCast(now,e.SecondaryFxId,inferred) : 0;
                        if(pinned && outgoing && receiver==target && attack && fx!="Combat_OnHit_Agent__HealSpell")
                            segment.FirstAction();
                        if(receiver!=0 && (!pinned || receiver==target) && attack)
                            segment.Signal(receiver,source,e.FxId,e.SecondaryFxId,cast,inferred??signalName);
                        if(receiver==target)
                        {
                            meter.Script(now,source,fx,e.SecondaryFxId,inferred,outgoing?parent:null,cast);
                        }
                        else if(receiver!=0)
                        {
                            if(!extras.TryGetValue(receiver,out var watch) && outgoing && extras.Count<64 && attack)
                            {
                                try
                                {
                                    var entity=game.GetEntity(receiver);
                                    if(entity is { IsDeleted:false })
                                    {
                                        extras[receiver]=watch=Track(receiver);
                                        watch.Sample(now,entity.HitPoints_Current,entity.HitPoints_Max);
                                        Record((t,n)=>t.OtherHealth(n,receiver,watch.Hp,true));
                                    }
                                }
                                catch { /* Keep signal without inventing an HP baseline. */ }
                            }
                            watch?.Script(now,source,fx,e.SecondaryFxId,inferred,outgoing?parent:null,cast);
                        }
                    }
                }
                return Task.CompletedTask;
            }
        });
        events.OnStopScript.AddHandler(e => Record((t,n) => t.Script(n,e,true)));
        events.OnEffectDialog.AddHandler(e => Record((t,n) => t.Dialog(n,e)));
        events.OnEffectExpress.AddHandler(e => Record((t,n) => t.Express(n,e)));
        events.OnHotbarUsage.AddHandler(e => Record((t,n) => {
            t.Hotbar(n,e);
            t.AttackSample(n,"hotbar",player);
        }));
        events.OnEffectSuppress.AddHandler(id=>Record((t,n)=>{
            if(t.Scan!=null || t.Probing) t.Add(n,"suppress",new { effectId=id });
        }));
        events.OnEffectUpdateDuration.AddHandler(e=>Record((t,n)=>{
            if(t.Scan!=null || t.Probing) t.Add(n,"duration",new { e.EffectId,e.OriginalDuration,e.RemainingSeconds,e.IsPaused });
        }));
        events.OnEffectAblativeUse.AddHandler(e => Record((t,n) =>
            t.Add(n,"absorption",new { e.EffectId, e.DamageAmount })));
        events.OnObjectUpdate.AddHandler(id => {
            Poll(id);
            InspectProperties(id);
            return Task.CompletedTask;
        });
        events.OnObjectDestroy.AddHandler(id => {
            lock (gate) { extras.Remove(id); if (id == target && !segment.Dead) Release(); }
            return Task.CompletedTask;
        });
        events.OnMapAreaChange.AddHandler(_ => {
            lock(gate) { journal?.Write("mapChange",new {}); nextZone=0; }
            return Task.CompletedTask;
        });
        events.OnLogout.AddHandler(() => {
            lock (gate) { EndProbe("logout"); Reset(Zone.Empty); trace = null; previous.Clear(); player=0; nextZone=0; }
            return Task.CompletedTask;
        });
    }

    Task Record(Action<Trace,long> callback)
    {
        lock (gate)
        {
            if (trace != null && !trace.Truncated && ClockNow - started < 30000)
                try { callback(trace, ClockNow); } catch { trace.Errors++; }
            if(probe!=null && journal is {Done:false})
                try { callback(probe,ClockNow); } catch { probe.Errors++; }
        }
        return Task.CompletedTask;
    }

    void Release()
    {
        if(pinned) BeginSegment(false);
        meter.Finish();
        target = 0;
        Record((t,n)=>t.ChangeTarget(n,0,null));
        label = "Select a target";
        pinned = false;
        inferredTarget = false;
    }

    void Reset(Zone next)
    {
        var now=ClockNow;
        if(run.HasActivity) previous.Insert(0,run.Export(zone,now));
        if(previous.Count>20) previous.RemoveAt(20);
        Release();
        meter.History.Clear();
        actors.Clear();
        extras.Clear();
        actions=new();
        BeginSegment(false);
        zone=next;
        run=new Instance(now);
    }

    internal void ClearAllData()
    {
        lock(gate)
        {
            if(trace!=null || probe!=null) throw new InvalidOperationException("Finish the current recording first.");
            var keepFocus=pinned;
            var id=target;
            var name=label;
            Reset(zone);
            previous.Clear();
            Completions.ClearSession();
            completionError=null;
            BeginSegment(keepFocus);
            if(keepFocus)
            {
                Focus(id,ClockNow);
                pinned=true;
                label=name;
            }
        }
    }

    internal void Tick()
    {
        var now=ClockNow;
        bool refresh;
        lock(gate)
        {
            if(stopped || pausedAt.HasValue) return;
            SaveCompletion();
            if(journal is {Done:true}) EndProbe("timeout");
            journal?.Zone(zone,gameBuild,pinned);
            refresh=now>=nextZone;
            if(refresh) nextZone=now+1000;
        }
        if(refresh)
        {
            try
            {
                var self=game.GetCurrentCharacterId();
                lock(gate) if(self is >0) player=self.Value;
            }
            catch { /* Character data isn't available during loading. */ }
            try
            {
                gameBuild??=GameVersion.Read(game);
                var sample=zones.Sample();
                if(sample!=null) lock(gate)
                {
                    if(zone.Different(sample) && (zone.QuestId!=0 || zone.AreaId!=0))
                        Reset(sample);
                    zone=sample;
                }
            }
            catch { /* Wait for a usable map during loading. */ }
        }
        try
        {
            var selected=game.GetSelectedObjectId();
            bool follow;
            lock(gate) follow=!pinned && selected is >0 && selected!=target && selected!=player;
            if(follow) LockTarget(false);
        }
        catch { /* Selection can disappear during a loading screen. */ }
        Poll();
        Poll(player);
        ulong[] ids;
        lock(gate) ids=extras.Keys.ToArray();
        foreach(var id in ids) Poll(id);
    }

    internal (bool Active,bool Available,string Description) FocusState()
    {
        lock(gate) if(pinned)return (true,true,label);
        try
        {
            var selected=game.GetSelectedObject();
            if(game.GetCurrentCharacterId() is ulong self && self!=0 &&
                selected is { IsDeleted:false, InstanceId:>0 } && selected.InstanceId!=self &&
                selected.InstanceId==game.GetSelectedObjectId())
                return (false,true,selected.Name ?? "Selected target");
        }
        catch { }
        return (false,false,"Select a target first");
    }

    internal void LockTarget(bool pin=true)
    {
        var entity = game.GetSelectedObject();
        var self = game.GetCurrentCharacterId();
        if (entity == null || entity.IsDeleted || entity.InstanceId == 0 || self is null or 0 ||
            entity.InstanceId == self || (pin && entity.InstanceId!=game.GetSelectedObjectId())) throw new InvalidOperationException("Select another target first.");
        lock (gate)
        {
            if(!pin && pinned)return;
            if(pin && pinned && entity.InstanceId!=target)Release();
            Focus(entity.InstanceId,ClockNow);
            if(pin) {
                extras.Clear();
                if(!pinned) {
                    BeginSegment(true);
                    meter.Finish();
                    actions=new();
                }
            }
            Record((t,n)=>{
                t.ChangeTarget(n,target,entity.HitPoints_Current);
                if(t.Scan!=null) t.ScanEntity(n,target,entity);
            });
            player = self.Value;
            pinned = pin;
            inferredTarget = false;
            label = entity.Name ?? "Selected target";
        }
        Poll();
    }

    internal void Poll(ulong? changed = null)
    {
        ulong id;
        lock (gate)
        {
            id = changed ?? target;
            if(stopped || pausedAt.HasValue || id==0 || (id!=player && id!=target && !extras.ContainsKey(id))) return;
        }
        try
        {
            var entity = game.GetEntity(id);
            lock (gate)
            {
                if(stopped || pausedAt.HasValue) return;
                if(probe!=null && entity!=null)
                {
                    try {probe.SampleEntity(ClockNow,id,entity,changed.HasValue?"update":"tick");}
                    catch {probe.Errors++;}
                }
                if(id==player || id==target)
                {
                    var current=entity is { IsDeleted:false } && entity.InstanceId==id ? entity : null;
                    var reading=current?.HitPoints_Current;
                    var cap=current?.HitPoints_Max;
                    if(trace!=null) Record((t,n)=>t.ObserveCap(n,id,reading,cap));
                    if(!segment.Dead) segment.TargetRun?.SampleGain(ClockNow,id==player,id,reading,cap);
                    var amount=run.SampleGain(ClockNow,id==player,id,reading,cap);
                    if(id==player) {
                        if(amount>0 && reading is int after) segment.Gain(after-amount,after);
                    }
                    else if(pinned && !segment.Dead && cap>0) segment.MaxHp=cap;
                    if(amount>0) Record((t,n)=>t.Add(n,"hpGain",new { recipient=id==player?"self":"target",
                        amount,before=reading-amount,hp=reading,max=cap,reachedCap=reading==cap }));
                    if(id==player) return;
                }
                if(target!=id)
                {
                    if(!extras.TryGetValue(id,out var watch)) return;
                    var now=ClockNow;
                    if(entity is { IsDeleted:false } && watch.Pending(now))
                    {
                        var before=watch.Hp;
                        var sampled=entity.HitPoints_Current;
                        watch.Sample(now,sampled,entity.HitPoints_Max);
                        if(sampled!=before) Record((t,n)=>t.OtherHealth(n,id,sampled,false));
                        if(watch.Pending(now)) return;
                    }
                    extras.Remove(id);
                    return;
                }
                if(segment.Dead && (remembered || !segment.CanSettle || entity==null || entity.IsDeleted || entity.HitPoints_Current is not <=0)) return;
                if (entity == null || entity.IsDeleted) { Release(); return; }
                var hp = entity.HitPoints_Current;
                if (hp != meter.Hp)
                    Record((t,n) => t.Health(n,hp,entity.HitPoints_Max));
                meter.Sample(ClockNow, hp, entity.HitPoints_Max);
                if(pinned && hp<=0 && entity.HitPoints_Max>0) {
                    segment.TargetDied();
                    SaveCompletion();
                }
            }
        }
        catch { lock (gate) { if (target == id) meter.Finish(); else extras.Remove(id); } }
    }

    void InspectProperties(ulong id)
    {
        Trace? active;
        lock (gate)
        {
            active = trace;
            if (active == null || stopped || active.Truncated || (id != target && id != player) ||
                id == 0 || ClockNow - started >= 30000) return;
        }
        try
        {
            var entity=game.GetEntity(id);
            var properties = entity?.InstanceProperties?.Properties;
            lock (gate)
                if (active == trace)
                {
                    var time=ClockNow;
                    if(entity!=null && active.Scan!=null) active.ScanEntity(time,id,entity);
                    active.Snapshot(time,id,properties);
                }
        }
        catch { lock (gate) if (active == trace) active.Errors++; }
    }

    void BeginTrace(long now,bool discover)
    {
        started=now;
        trace=new Trace(game,player,target,started,discover);
        trace.Health(started,meter.Hp,null,true);
    }

    internal void StartTrace(bool discover=false)
    {
        var self = game.GetCurrentCharacterId();
        ulong locked;
        lock (gate)
        {
            if (self is null or 0) throw new InvalidOperationException("Log in to a character first.");
            if(pausedAt.HasValue) throw new InvalidOperationException("Enable Capture to start a trace.");
            if(probe!=null) throw new InvalidOperationException("Stop the local probe first.");
            lastProbeStatus=null;
            if (trace != null) throw new InvalidOperationException("Save the previous trace first.");
            player=self.Value;
            BeginTrace(ClockNow,discover);
            locked = target;
        }
        Poll(self.Value);
        if(locked!=0) InspectProperties(locked);
        InspectProperties(self.Value);
    }

    internal bool TraceDue
    {
        get { lock (gate) return trace != null && ClockNow - started >= 30000; }
    }

    internal void Follow()
    {
        lock(gate) {
            if(pinned) BeginSegment(false);
            pinned=false;
        }
    }

    internal string TraceStatus
    {
        get { lock(gate) return trace==null ? journal?.Status??lastProbeStatus??"Trace off" :
            (trace.Scan==null?"":$"{trace.Scan.Count} fields {(trace.Scan.Limited?"LIMIT":"")}  ")+$"{trace.Events.Count} events    {Math.Max(0,30-(ClockNow-started)/1000)}s left    {trace.Errors} errors"; }
    }

    internal void ExportBuild(string path)
    {
        var snapshot=CharacterSnapshot.Read(game);
        var xml=BuildExport.Create(snapshot);
        // SaveFileDialog obtains overwrite confirmation before this call.
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { xml.Save(temp); File.Move(temp,path,true); }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }

    internal byte[]? IconBytes(uint imageId)=>game.ImageExporter?.GetPngImageBytes(imageId);

    internal int WindowSeconds { get; set; }=10;
    internal MeterFrame View(bool live,bool? chartByAbility=null)
    {
        lock(gate)
        {
            long now=ClockNow;
            int duration=WindowSeconds;
            var display=pinned ? segment.TargetRun??new Instance(now) : run;
            var f=live ? display.Rolling(now,null,duration) : display.Total;
            var seconds=live ? duration : pinned ? segment.DurationMs/1000d : Math.Max(1,(now-run.Start)/1000d);
            var rows=f.Rows.OrderByDescending(x=>x.Value.Loss+(CountOverkill?x.Value.Overkill:0)).Select(x=>
                new DamageLine(x.Key.Action,x.Key.Source,x.Value.Loss+(CountOverkill?x.Value.Overkill:0),x.Value.Drops,CountOverkill?x.Value.RawPeak:x.Value.Largest,
                    x.Value.Definition,x.Value.Casts)).ToArray();
            var place=zone.Place+(zone.Difficulty=="Unknown"?"":"  /  "+zone.Difficulty);
            var context=live ? target==0 ? "Attack or select a target to begin" :
                segment.Dead ? $"{label}   /   Defeated   /   Clear focus to record again" :
                $"{label}   /   {meter.Hp?.ToString("N0") ?? "Unknown"} HP   /   {(pinned?"Focused":inferredTarget?"From attack":"Following selection")}"
                : pinned ? $"{(segment.Waiting?"Waiting for action":segment.Dead?"Defeated":"Focus Target")}   /   {label}" : "Includes downtime   /   Estimated attribution";
            var gains=display.Gains(now,live,duration);
            return new MeterFrame(place,context,zone.ClassText,seconds,f.RawHpDecrease,gains.Self,gains.Target,rows,run.Recent(now,live,duration),zone.CharacterName,
                !live && chartByAbility.HasValue ? display.Chart(seconds,null,chartByAbility.Value,CountOverkill) : null);
        }
    }

    internal bool HasTrace { get { lock(gate) return trace!=null; } }

    internal void Save(string path)
    {
        Trace? t;
        object[] history, instances;
        lock (gate)
        {
            instances = previous.Prepend(run.Export(zone,ClockNow)).ToArray();
            t = trace;
            trace = null;
            history = meter.History.Prepend(meter.Current).OfType<Fight>().Select(f=>f.Summary).ToArray();
        }
        try
        {
            var report = new { schema = "ddobuilds.target.v1", meterVersion = Version.ToString(), gameBuild, metric = "observed-target-hp-loss",
                instances, fights = history, scope = "instance-history", attribution = "estimated-450ms",
                fieldScan=t?.Scan?.Report(), scriptDelivery=t?.Delivery(), traceOnly = t?.Window(), multiTargetWindow=t?.MultiTargetWindow(),
                abilities = t?.Names(), iconIds=t?.IconIds, definitionFields = t?.DefinitionFields, events = t?.Events,
                truncated = t?.Truncated, errors = t?.Errors };
            File.WriteAllText(path,JsonSerializer.Serialize(report,new JsonSerializerOptions { WriteIndented = t?.Scan==null, NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
        }
        catch { lock (gate) trace ??= t; throw; }
    }

    public void Terminate()
    {
        lock (gate) { stopped = true; SaveCompletion(true); EndProbe("unloaded"); Release(); trace = null; }
        ui?.Dispose();
    }
}
