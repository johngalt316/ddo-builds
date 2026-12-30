using DdoMeter;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;
public sealed partial class Plugin
{
    PersonalRun run=new()
        {Strict=true}
        ;
    QuestTimer timer=new();
    Zone zone=Zone.Empty;
    ZoneReader? reader;
    ulong self,selected;
    IEntity? me;
    string? gameBuild;
    long refreshAt,frameAt,lastRangedMonitor;
    uint liveArea;
    bool capturing=true,busy,autoSave;
    int? previousHp,previousMax;
    string note="";
    // Tests set this so they never touch real runs, settings or maps.
    internal static string? TestFolder;
    static string Home=>TestFolder is {} test?Path.Combine(test,"Home"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DdoMeter");
    // Maps and saved runs. The website asks for this folder, and browsers do not open anything inside AppData.
    // Documents can be inside OneDrive, which would upload gigabytes of maps, so use the profile folder then.
    internal static string LibraryFor(string documents,string profile,string? cloud)=>
        Path.Combine(documents=="" || !string.IsNullOrEmpty(cloud) && (documents+"\\").StartsWith(cloud.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)?profile:documents,"Unbalanced");
    internal static string Library=>TestFolder is {} test?Path.Combine(test,"Library"):LibraryFor(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),Environment.GetEnvironmentVariable("OneDrive"));
    readonly CompletionStore history=new(Path.Combine(Library,"Runs"));
    readonly HashSet<ulong> lookingUp=new();
    static long Now=>Environment.TickCount64;
    PersonalRun? single;
    void ResetRun(){
        if(single?.End!=null && self!=0)FinishTarget(true);
        single=null;
        run=new(){Partial=timer.Start!=null
            ,Strict=true,Path=run.Path.Since(arrivedAt)
        };
        merge.Clear();
        lookingUp.Clear();partyCheck=0;
        previousHp=previousMax=null;
    }
    void CreateTarget(){
        if(!capturing || timer.Loading || single!=null || selected==0 || selected==self)return;
        single=new(){Focus=selected
            ,Strict=true
        };
        note="";
        _=FindTarget(run,selected);
        SyncTarget();
    }
    void SyncTarget(){
        if(single is not {} target)return;
        if(run.Targets.TryGetValue(target.Focus,out var enemy))target.Targets[target.Focus]=enemy;
        else if(!lookingUp.Contains(target.Focus)){
            single=null;
            note="Select a non-player target with a known maximum HP.";
        }
    }
    void FinishTarget(bool force=false){
        if(single is not {} target)return;
        bool done=target.End is long end && (force || Now-end>850);
        target.Flush(Now,done);
        if(!done)return;
        single=null;
        if(target.Events.Count>0)SaveRun(target);
        else note="Target defeated without recorded personal damage.";
    }
    void Logout(){
        lock(gate){
            self=selected=0;me=null;timer=new();zone=Zone.Empty;liveArea=0;refreshAt=0;activeReport=pendingReport=null;
            ResetRun();history.ClearSession();choices=[];CloseTrace();
        }
    }
    void Transfer(bool entering,uint? map)
    {
        lock(gate){
            if(entering){pendingReport=null;timer.Portal();}
            else {
                if(timer.Loading || !timer.Waiting)arrivedAt=Now;
                timer.Area();
                if(map.HasValue)liveArea=map.Value;
                refreshAt=Now+400;
            }
        }
    }
    void BeginAction(string reason)
    {
        if(!capturing || self==0 || timer.Loading)return;
        timer.Action(Now,reason);
        if(run.Focus==0 && timer.Quest!=0)run.Start??=Now;
    }
    static ulong Id(IPropertyCollection? data,P key){
        try {
            var value=DamageProbe.Number(data?.GetProperty((uint)key)??data?.Properties?.FirstOrDefault(x=>x.PropertyId==(uint)key));
            return value is long n?unchecked((ulong)n):Convert.ToUInt64(value);
        }catch{return 0;}
    }
    static float Fraction(IPropertyCollection? data,P key)=>
        (data?.GetProperty((uint)key) as IFloatProperty)?.FloatValue ??
        (data?.Properties?.FirstOrDefault(x=>x.PropertyId==(uint)key) as IFloatProperty)?.FloatValue??0;
    internal static bool Mine(ulong player,ScriptEventArgs e){
        if(player==0)return false;
        var origin=Id(e.Properties,P.Damage_Originator);
        if(origin!=0)return origin==player;
        return e.ScriptSourceIid==player;
    }
    internal static string BasicMelee(VoK.Sdk.Ddo.Enums.CombatStyle style,bool twoHanded)=>style switch {
        VoK.Sdk.Ddo.Enums.CombatStyle.Unarmed or VoK.Sdk.Ddo.Enums.CombatStyle.Unarmed_Shield
            or VoK.Sdk.Ddo.Enums.CombatStyle.PunchWeapon=>"Unarmed",
        _=>twoHanded?"Two-handed melee":"Melee"
    };
    void Combat(ScriptEventArgs e,string fx,bool mine)
    {
        if(!capturing || self==0 || timer.Loading || (run.Saved && single==null))return;
        var now=Now;
        var id=e.ScriptTargetIid;
        if(fx=="Quest_Player__QuestComplete" && id==self){
            partyCheck=0;CheckParty();
            timer.Complete(now);
            if(!zone.IsExplorer && run.Focus==0 && zone.QuestId!=0 && run.Start!=null)run.End??=now;
            return;
        }
        if(fx=="SL_OnDeath"){
            // On a quick kill this can arrive just before the first damage.
            if(!run.Saved && id!=self)run.Death(id,now);
            TrackDeath(id,now);
            if(single?.Focus==id){
                single.Start??=now;
                single.Death(id,now);
            }
            return;
        }
        if(!mine){
            if(fx is "OnDamage" or "OnPhysicalDamage")CheckParty(e);
            return;
        }
        var props=e.Properties;
        if(fx is "OnDamage" or "OnPhysicalDamage"){
            if(!run.Accept(id) || id==self)return;
            var fraction=Fraction(props,P.Damage_Percentage);
            if(!(fraction>0))return;
            BeginAction("damage");
            var hit=new Pending(now,id,e.FxId,(uint)Id(props,P.DamageFlags),fraction,Fraction(props,P.Damage_Percentage_Current));
            if(!float.IsFinite(fraction))return;
            FirstHit(id);
            merge.Script(hit);
            _=FindTarget(run,id);
            return;
        }
        if(fx.StartsWith("Skill_Anim_Player___")&&fx.EndsWith("_Start") ||
            fx is "Combat_Commands_Player___Jumping" or "Combat_Commands_Player__eBlockStart")BeginAction(fx);
        bool ranged=fx.StartsWith("Action_Monitor_Agent__RangedAttack",StringComparison.Ordinal)
            || fx is "Action_Monitor_Agent__BigXBowAttack" or "Action_Monitor_Agent__Feat_MissileAttack";
        if(ranged)lastRangedMonitor=now;
        else if(fx is "Action_Anim_Agent___BowShoot" or "Action_Anim_Agent___BowShootAndReload"
                 or "Action_Anim_Agent___ThrownShoot" or "Action_Anim_Agent___ThrownShootAndReload"
                 || fx.StartsWith("Combat_Anim_Player___Ranged_Attk_fire_",StringComparison.Ordinal)){
            if(now-lastRangedMonitor<150)return;
            ranged=true;
        }
        bool anim=fx.StartsWith("Combat_Anim_Player___attk_",StringComparison.Ordinal);
        bool cast=fx.StartsWith("Combat_Anim_Agent___Cast_",StringComparison.OrdinalIgnoreCase) ||
            fx.StartsWith("Combat_Anim_Player___Cast_",StringComparison.OrdinalIgnoreCase);
        if(HitScript(now,fx,id,props))return;
        if(!cast && NamedAttack(now,fx,(uint)Id(props,P.Action_ScriptParams_m_didAction),
            (uint)Id(props,P.Action_ScriptParams_m_didParentAction),Id(props,P.Action_ScriptParams_m_iidTarget)))return;
        if(!ranged && !anim && !cast && !fx.StartsWith("Action_Monitor_Agent__Feat_") && !fx.StartsWith("Combat_Callbacks_Player__"))return;
        var did=(uint)Id(props,P.Action_ScriptParams_m_didParentAction);
        var intended=Id(props,P.Action_ScriptParams_m_iidTarget);
        if(intended!=0 && intended!=self && run.Accept(intended))_=FindTarget(run,intended);
        if(fx=="Combat_Callbacks_Player__Punch"){
            if(!run.Saved)run.ConfirmPunch(now,intended);
            single?.ConfirmPunch(now,intended);
            return;
        }
        if(fx.StartsWith("Combat_Callbacks_Player__") && did!=MeleeModifier.Hate)return;
        if(fx.Contains("WhirlwindAttack"))did=1879048376;
        if(fx.EndsWith("_trip"))did=1879063010;
        if(fx.EndsWith("aoedoubleswing") && did==1879048376)return;
        Skill? spell=null;
        uint kinds=0;
        if(cast || ranged){
            // Ranged monitors carry the specific action. The parent of an
            // ordinary crossbow shot is shared with melee. Ignore duplicate animations.
            var variant=(uint)Id(props,P.Action_ScriptParams_m_didAction);
            var fallback=(uint)Id(props,P.ScriptParam_SpellDID);
            spell=Spell(variant)??(ranged && did==1879070391?null:Spell(did))??Spell(fallback);
            if(ranged && spell==null)did=variant;
            did=spell?.Definitions[0]??(did!=0?did:variant!=0?variant:fallback);
            kinds=ranged?DamageKinds.Physical:Elements(variant!=0?variant:did);
            if(IsHealing(did))kinds|=1u<<22;
        }
        if(!ranged && fx.StartsWith("Action_Monitor_Agent__Feat_") && did!=MeleeModifier.Hate && Skills.Find(did,"")==null)return;
        var name=spell?.Name??(ranged?"Ranged":Skills.Find(did,"")?.Name)??(cast?"Unassigned":fx.Contains("ranged")?"Ranged":"Two-handed melee");
        if(anim && name=="Two-handed melee"){
            var state=me?.InstanceProperties;
            name=BasicMelee((VoK.Sdk.Ddo.Enums.CombatStyle)Id(state,P.CL_CombatStyle),Id(state,P.Feat_IsTwoHandedFighting)>0);
        }
        if(ranged && name=="Ranged" && Attack(did)?.Style=="Thrown")name="Thrown";
        // Boosts, shouts and other activations are not attacks.
        if(!cast && !ranged && name is ("Two-handed melee" or "Melee" or "Unarmed" or "Melee + Hate" or "Whirlwind Attack" or "Trip" or "Sunder"))
            kinds=DamageKinds.Physical;
        uint definition=0;
        string? attackStyle=null;
        definition=(uint)Id(props,P.Action_ScriptParams_m_didAction);
        if(kinds!=0)Engage(intended);
        // Ranged and thrown basic attacks share scripts. The weapon in hand decides.
        if(kinds==DamageKinds.Physical)attackStyle=AttackStyle(ranged?"Ranged":"Melee",(VoK.Sdk.Ddo.Enums.CombatStyle)Id(me?.InstanceProperties,P.CL_CombatStyle));
        BeginAction(name);
        bool healing=cast && IsHealing(did);
        if(!run.Saved)run.Action(now,name,did,cast || ranged,healing,intended,kinds,definition,attackStyle);
        if(intended==0 || intended==self || intended==single?.Focus)single?.Action(now,name,did,cast || ranged,healing,intended,kinds,definition,attackStyle);
    }
    void FirstHit(ulong id)
    {
        if(single?.Focus==id)single.FirstDamageZone??=zone.ForTarget();
        if((!zone.IsExplorer && run.Build==null) || single is {Build:null}){
            Task<RunBuild?>? shared=null;
            Task<RunBuild?> Capture()=>shared??=CaptureBuild(self,"first_damage");
            if(!zone.IsExplorer)run.StartBuild(id,Capture);
            single?.StartBuild(id,Capture);
        }
    }
    async Task FindTarget(PersonalRun current,ulong id)
    {
        if(game==null || id==0 || id==self || current.Targets.ContainsKey(id) || !lookingUp.Add(id))return;
        try {
            var entity=await game.GetEntityAsync(id);
            if(entity==null || entity.InstanceId!=id || entity.HitPoints_Max is not >0)return;
            if(Id(entity.InstanceProperties,P.Entity_IsPlayer)>0 || Id(entity.WeeniePropertyCollection,P.Entity_IsPlayer)>0)return;
            var did=entity.WeenieId??0;
            // Only use a static creature definition. No other character's live name.
            var title=reader?.Name(did,P.Name)??"Target";
            lock(gate)if(current==run)current.Target(id,new(did,title,entity.HitPoints_Max!.Value));
        }catch{ /* A despawned target can no longer supply a reliable scale. */ }
        finally{lock(gate)if(current==run)lookingUp.Remove(id);}
    }
    async Task RefreshCharacter(IDdoGameDataProvider provider,ulong owner,QuestTimer session,int generation)
    {
        try{
            var actor=await provider.GetEntityAsync(owner);
            if(actor==null || actor.InstanceId!=owner)return;
            var quest=await provider.GetInstanceQuestDidAsync()??0;
            var town=await provider.InTownAsync();
            if(town==true)quest=0;
            var map=await provider.GetMapInfoAsync();
            var mapId=map?.AreaDid??liveArea;
            var peaceful=town==true;
            if(quest==0 && !peaceful && mapId!=0){
                try{peaceful=Id(provider.PropertyMaster.GetPropertyCollection(mapId),P.Area_IsPublicSpace)>0;}catch{}
            }
            var props=actor.InstanceProperties;
            int Value(P p)=>(int)Id(props,p);
            Dictionary<string,int> levels=new();
            foreach(var cls in new[]{"Fighter","Barbarian","Paladin","Ranger","Rogue","Cleric","Wizard","Sorcerer","Bard","FavoredSoul","Monk","Druid","Artificer","Warlock","Alchemist"}){
                if(Enum.TryParse<P>("Character_"+cls+"Level",out var key) && Value(key) is >0 and <=20)
                    levels[cls=="Fighter" && Value(P.Character_Fighter_Subclass)==1879289395?"Dragon Lord":cls]=Value(key);
            }
            string? world=null;
            try{
                var name=provider.GetServerName()?.Trim();
                if(name!=null && System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[\p{L}][\p{L}\p{M}0-9 '’-]{0,47}\z"))world=name;
            }catch{}
            var level=Value(P.Character_TotalLevel);
            var skulls=Value(P.Dungeon_ReaperLevel);
            if(skulls is <1 or >10)skulls=Value(P.Dungeon_CachedReaperLevel);
            var title=reader?.Name(quest,P.Quest_Name);
            var region=reader?.Name(mapId,P.Area_Name);
            var info=QuestInfo(provider,quest);
            int? mode=props?.GetProperty((uint)P.Dungeon_DifficultyLevel)==null?null:Value(P.Dungeon_DifficultyLevel);
            lock(gate){
                if(self!=owner || timer!=session || generation!=timer.Generation || timer.Loading)return;
                me=actor;
                if(quest==0 && !peaceful && timer.Waiting)return;
                bool change=zone.QuestId!=quest || zone.QuestId==0 && zone.AreaId!=0 && zone.AreaId!=mapId;
                if(change && !timer.Waiting)timer.Area();
                bool repeat=timer.Waiting && timer.End!=null;
                if(timer.Waiting)timer.Resolve(quest);
                if(change || repeat){
                    if(zone!=Zone.Empty)ResetRun();
                    activeReport=null;
                }
                if(quest!=0 && pendingReport is {} pending && pending.Matches(title)){
                    activeReport=pending;
                    pendingReport=null;
                }
                (epicBase,heroicBase,explorer,selectable)=info;cachedSkulls=skulls;dungeonMode=mode;
                var diff=quest==0?"Unknown":QuestReport.Label(activeReport,mode,skulls,epicBase,explorer,heroicBase,level,selectable);
                zone=new(mapId,region,quest,title,diff,levels,level){CharacterName=actor.Name,World=world??zone.World,IsExplorer=explorer,Peaceful=peaceful};
                if(run.Focus==0 && quest!=0 && timer.Start!=null && run.Events.Count==0){
                    run.Start=timer.Start;run.Partial=timer.Partial;
                }
            }
        }catch { /* Character and map services can be temporarily unavailable while zoning. */ }
        finally {lock(gate)busy=false;}
    }
    void MeterTick()
    {
        if(game==null || Now<frameAt)return;
        frameAt=Now+50;
        StartFeed();
        try {
            var owner=game.GetCurrentCharacterId()??0;
            if(owner==0)return;
            lock(gate){
                if(owner!=self){
                    if(self!=0)Logout();
                    self=owner;reader=new(game);gameBuild=game.ClientVersion?.Split(' ')[0];refreshAt=0;
                }
                selected=game.GetSelectedObjectId()??0;
                if(!busy && !timer.Loading && Now>=refreshAt){
                    busy=true;refreshAt=Now+(timer.Waiting?800:4000);
                    _=RefreshCharacter(game,owner,timer,timer.Generation);
                }
                if(!capturing)return;
                CheckParty();
                TrackPosition();
                if(me?.Position is {} position && (timer.Waiting || timer.Quest!=0 && timer.Start==null)){
                    timer.Move(Now,position);
                    if(run.Focus==0 && timer.Start!=null && run.Start==null){run.Start=timer.Start;run.Partial=timer.Partial;}
                }
                if(me?.HitPoints_Current is int hp && me.HitPoints_Max is int max){
                    if(previousHp is >0 && hp>previousHp && previousMax==max && hp<=max && run.Start!=null && run.End==null)
                        run.Gains.Add((Now,previousHp.Value,hp));
                    previousHp=hp;previousMax=max;
                }
                SyncTarget();
                MergeDamage();
                FinishTarget();
                bool finish=run.End is long end && Now-end>850 && lookingUp.Count==0;
                run.Flush(Now,finish);
                if(zone.IsExplorer || zone.Peaceful)run.PruneLive(Now,single?.Focus??0);
                else if(finish && !run.Saved && run.Events.Count>0)SaveRun(run);
            }
        }catch {note="Waiting for game data.";}
    }
    async Task<RunBuild?> CaptureBuild(ulong owner,string source){
        try{
            var provider=game;
            if(owner==0 || provider==null || provider.GetCurrentCharacterId()!=owner)return null;
            var at=DateTime.UtcNow;
            var snapshot=await CharacterSnapshot.ReadAsync(provider,examinations);
            if(provider.GetCurrentCharacterId()!=owner || string.IsNullOrWhiteSpace(snapshot.ActiveName))return null;
            return await Task.Run(()=>{
                var xml=BuildExport.Create(snapshot).ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
                var details=snapshot.Inserts.SelectMany(pair=>pair.Value.Select(x=>
                    new GearDetail(pair.Key,snapshot.GearDefinitions.GetValueOrDefault(pair.Key),x.Position,x.Did,x.SlotId,x.Name))).ToArray();
                return new RunBuild(snapshot.ActiveName.Trim(),source,at,xml,details);
            });
        }catch{return null;}
    }
    void SaveRun(PersonalRun current)
    {
        current.Saved=true;
        var location=current.FirstDamageZone??zone;
        bool persist=autoSave;
        var build=gameBuild;
        var at=DateTime.UtcNow;var now=Now;
        var snapshot=current.Build;
        byte[]? path=null;
        try{if(current.Focus==0)path=current.Path.Save(location.QuestId,location.Quest,current.Start!.Value,current.End!.Value,current.Hurt.ContainsKey);}
        catch{ /* The path is optional. */ }
        _=Task.Run(async ()=>{
            try {
                var data=current.Snapshot(location,Version,build,now);
                try{if(snapshot!=null)data=data with {Build=await snapshot.WaitAsync(TimeSpan.FromSeconds(20))};}
                catch{ /* An unavailable character must never prevent saving the combat trace. */ }
                var target=current.Focus!=0;
                var label=(target?current.Targets[current.Focus].Name:location.Place)+(location.Difficulty=="Unknown"?"":" · "+location.Difficulty);
                var info=new Completion(data.Id,at,target?"Target":"Instance",label,current.End!.Value-current.Start!.Value,current.Events.Sum(x=>(long)x.Loss));
                info=info with {World=location.World,CharacterName=data.Build?.CharacterName??location.CharacterName,Path=path};
                if(!target)info=info with {Participation=current.Group.Value};
                history.Remember(info,data,persist);
                note="Completed "+label+(data.Build==null?" · Build unavailable":"");
            }catch(Exception ex){note="Cannot save run: "+ex.Message;}
        });
    }
}
