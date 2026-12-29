using DdoMeter;
using ImGuiNET;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

public sealed partial class Plugin
{
    readonly Dictionary<ulong,int> aliases=new();
    volatile ProbeJournal? journal;
    ulong player,soloTarget;
    internal bool SoloHp,AllScripts,CombatResults;
    int unattributed,combatResults,unreadResults;
    CombatFeed? feed;
    readonly Dictionary<string,int> ownership=new();
    int damage,source,collection,amount,melee,errors,trial;
    string status="Ready";
    internal void Start(string folder)
    {
        ProbeJournal active;
        ulong selected;
        lock(gate){
            if(journal!=null || game==null)return;
            var self=game.GetCurrentCharacterId();
            if(self is not >0) {status="Log in to a character first.";return;}
            player=self.Value;
            aliases.Clear();
            ownership.Clear();unattributed=combatResults=unreadResults=0;feed=null;
            damage=source=collection=amount=melee=errors=trial=0;
            ResetActors();
            ResetClock();
            clipped=entityErrors=0;
            selected=game.GetSelectedObjectId()??0;
            if(SoloHp && (selected==0 || selected==player)){status="Select another target first.";return;}
            soloTarget=SoloHp?selected:0;
            journal=active=new ProbeJournal(folder,Version,game.ClientVersion,false,256L*1024*1024);
            active.Write("mode",new {soloHp=SoloHp,allScripts=AllScripts,combatResults=CombatResults,target=soloTarget==0?null:Who(soloTarget)});
            status="Recording";
        }
        if(CombatResults)_=Task.Run(()=>FollowCombat(active));
        _=InventoryChannels(active,player);
        _=Observe(active,player,"start");
        _=Observe(active,selected,"start");
    }
    async Task FollowCombat(ProbeJournal active)
    {
        CombatFeed? opened=null;
        try{
            opened=CombatFeed.Open(FeedTypes?.Invoke()??CombatFeed.Types(game!.GetType().Assembly));
            opened?.Read();
        }catch{opened=null;}
        lock(gate){
            if(journal!=active || active.Done)return;
            feed=opened;
            active.Write("combatFeed",new {available=opened!=null});
            if(opened==null){status="Combat results are not available in this Dungeon Helper version.";return;}
        }
        while(journal==active && !active.Done){
            await Task.Delay(200);
            if(!ReadCombat(active,opened))return;
        }
    }
    // Never hold the plugin lock while calling into the host.
    bool ReadCombat(ProbeJournal active,CombatFeed source)
    {
        lock(source){
            List<CombatFeed.Hit> hits;
            try{hits=source.Read();}
            catch{
                lock(gate)if(journal==active){errors++;feed=null;active.Write("combatFeed",new {available=false});}
                return false;
            }
            lock(gate){
                if(journal!=active || active.Done)return false;
                foreach(var hit in hits){
                    var at=active.ElapsedMs-(long)(DateTime.UtcNow-hit.Time).TotalMilliseconds;
                    if(hit.Results==null){unreadResults++;active.Write("combatUnread",new {at,hit.Length,hit.Offsets});}
                    else {
                        combatResults+=hit.Results.Length;
                        active.Write("combatResult",new {at,list=hit.List,to=Who(hit.Id),
                            results=hit.Results.Select(r=>new {values=r.Values,type=r.Ids[0]<=uint.MaxValue?(object)r.Ids[0]:Who(r.Ids[0]),defender=Who(r.Ids[1])}).ToArray()});
                    }
                }
            }
            return true;
        }
    }
    async Task InventoryChannels(ProbeJournal active,ulong owner){
        try{
            var items=await game!.GetEntitiesAsync();
            try{
                foreach(var trees in new[]{game.Enhancements,game.DestinyTrees,game.ReaperTrees})
                    if(trees!=null)foreach(var t in trees.Where(t=>t.ActionPointSpend>0)){
                        var selection=new {t.Name,t.Did,t.ActionPointSpend,ids=t.SelectedEnhancements?.ToArray()};
                        lock(gate)if(journal==active && owner==player && !active.Done)active.Write("treeSelection",selection);
                    }
            }catch{ /* Selected trees may not be ready during login. */ }
            if(items==null)return;
            var channels=Equipment.Channels(items,owner);
            var bonusItems=new Dictionary<ulong,uint>();

            foreach(var item in items.Where(i=>!i.IsDeleted && i.OwnerId==owner)){
                try{
                    bool worn=Equipment.EquippedSlot(item,out var slot) && slot is >=2 and <=18;
                    if(!worn && !Equipment.InBackpack(item))continue;
                    var mythic=Equipment.BonusValue(item,P.Effect_HasMythicBonus);
                    var reaper=Equipment.BonusValue(item,P.Effect_HasReaperBonus);
                    var driver=Equipment.BonusValue(item,P.Effect_MythicBonusDriver);
                    var u32=Equipment.BonusValue(item,P.Effect_U32MythicBonusDriver);
                    if(!worn && mythic==0 && reaper==0 && driver==0 && u32==0)continue;
                    if(mythic!=0 || reaper!=0)bonusItems[item.InstanceId]=item.WeenieId??0;
                    // Resolve only the base item label, never user-supplied text.
                    string? baseName=null;
                    try{
                        if(item.WeenieId is uint definition){
                            var baseRow=game.PropertyMaster.GetPropertyCollection(definition);
                            var baseText=baseRow?.GetProperty((uint)P.Name) as IStringInfoProperty;
                            baseName=baseText?.GetText(game.PropertyMaster,null,baseRow)??baseText?.Text;
                        }
                    }catch{ /* Preserve flags even when a label is unavailable. */ }
                    int budget=800;
                    // Only game definition IDs, field names and types. Never log
                    // item instance references or unrelated backpack contents.
                    object Describe(IProperty prop,int depth){
                        budget--;
                        var key=((P)prop.PropertyId).ToString();
                        var children=new List<object>();
                        if(depth<8 && prop is IArrayProperty a && a.Properties!=null)
                            foreach(var child in a.Properties){
                                if(budget<=0)break;
                                children.Add(Describe(child,depth+1));
                            }
                        uint? did=null;
                        string? label=null;
                        try{
                            var number=Convert.ToUInt64(DamageProbe.Number(prop));
                            if(number is >=0x70000000 and <=0x70FFFFFF && prop is not IInt64Property){
                                did=(uint)number;
                                var pm=game.PropertyMaster;
                                var row=pm.GetPropertyCollection(did.Value);
                                foreach(var nameKey in new[]{P.Name,P.Effect_Name,P.Action_Action_m_siName,P.Feat_Name}){
                                    var text=row?.GetProperty((uint)nameKey);
                                    label=text is IStringInfoProperty info?info.GetText(pm,null,row): (text as IStringProperty)?.StringValue;
                                    if(!string.IsNullOrWhiteSpace(label))break;
                                }
                            }
                        }catch{}
                        var value=((P)prop.PropertyId) switch {
                            P.Item_TreasureDeck1_EffectNumber or P.Item_SetBonus_1 or P.Item_SetBonus_2 or
                            P.Effect_ReaperBonusDriverPower or P.Effect_ReaperBonusDriverStats or
                            P.Effect_ReaperBonusDriverMRR or P.Effect_ReaperBonusDriverPRR=>DamageProbe.Number(prop),
                            _=>null
                        };
                        return new {key,prop.Type,did,label,value,children=children.Count==0?null:children};
                    }
                    var fields=new List<object>();
                    foreach(var set in new[]{item.InstanceProperties,item.DetailedProperties})
                        if(set?.Properties!=null)foreach(var p in set.Properties){
                            if(budget<=0)break;
                            if(!worn && !((P)p.PropertyId).ToString().Contains("Effect",StringComparison.OrdinalIgnoreCase))continue;
                            fields.Add(Describe(p,0));
                        }
                    lock(gate)if(journal==active && owner==player && !active.Done)
                        active.Write(worn?"wornItem":"backpackBonus",new {slot=worn?(ContainerSlot?)slot:null,
                            definition=item.WeenieId,baseName,mythic,reaper,driver,u32,fields});
                }catch{ /* One unavailable item must not suppress other slots. */ }
            }
            lock(gate)if(journal==active && owner==player && !active.Done)active.Write("equipmentSlots",channels);
            if(bonusItems.Count>0)await ObserveExamine(active,owner,bonusItems);
        }catch{ /* Inventory may still be loading. */ }
    }
    // Only observe an existing window. No automatic examine requests or UI changes.
    async Task ObserveExamine(ProbeJournal active,ulong owner,Dictionary<ulong,uint> owned)
    {
        var provider=game;
        if(provider==null)return;
        foreach(var delay in new[]{0,3000,4000,5000}){
            await Task.Delay(delay);
            foreach(var window in new[]{UIElementID.Examine_ItemDefault,UIElementID.Examine_Default,UIElementID.ToolTip_01}){
                lock(gate)if(journal!=active || owner!=player || active.Done)return;
                try{
                    var ui=await provider.GetUiWindowPropertiesAsync((uint)window);
                    var effects=new HashSet<uint>();
                    uint definition=0;
                    int budget=2000;
                    void Visit(IProperty field,int depth){
                        if(--budget<0 || depth>12)return;
                        if(field is IArrayProperty a){
                            foreach(var child in a.Properties){
                                if(budget<=0)break;
                                Visit(child,depth+1);
                            }
                        }else if(field.PropertyId==(uint)P.Examination_Profile_m_iidTarget){
                            var raw=DamageProbe.Number(field);
                            var id=raw is long s?unchecked((ulong)s):Convert.ToUInt64(raw);
                            if(owned.TryGetValue(id,out var did))definition=did;
                        }else if(field.PropertyId==(uint)P.Examination_Profile_m_didEffect){
                            var did=Convert.ToUInt32(DamageProbe.Number(field));
                            if(did!=0)effects.Add(did);
                        }
                    }
                    if(ui?.Properties!=null)foreach(var field in ui.Properties)Visit(field,0);
                    lock(gate)if(journal==active && owner==player && !active.Done)
                        active.Write("inspectBonus",new {window,available=ui!=null,definition,
                            count=effects.Count,effectIds=definition!=0?effects.ToArray():Array.Empty<uint>()});
                }catch{
                    lock(gate)if(journal==active && owner==player && !active.Done)
                        active.Write("inspectBonus",new {window,unavailable=true});
                }
            }
        }
    }
    string Who(ulong id)
    {
        if(id==0)return "unknown";
        if(id==player)return "self";
        if(!aliases.TryGetValue(id,out int n))aliases[id]=n=aliases.Count+1;
        return $"other-{n}";
    }
    // Copy only numeric data and aliases. Never serialize live SDK objects, raw buffers or free text.
    object Field(IProperty item,int depth,ref int remaining)
    {
        remaining--;
        var key=(P)item.PropertyId;
        var field=key.ToString();
        object? value=null;
        try {
            if(item is IArrayProperty array){
                if(depth<12 && array.Properties is {} children){
                    List<object> nested=[];
                    foreach(var child in children){
                        if(remaining<=0)break;
                        nested.Add(Field(child,depth+1,ref remaining));
                    }
                    if(nested.Count<children.Count)clipped++;
                    value=nested;
                }
                else if(depth>=12)clipped++;
            } else if(item is IStringProperty text){
                if(long.TryParse(text.StringValue,out long n))value=n;
            } else if(item is IStringInfoProperty info){
                if(long.TryParse(info.Text,out long n))value=n;
            } else {
                value=item switch {
                    IFloatProperty f=>(object?)f.FloatValue, IDoubleProperty d=>d.DoubleValue,
                    IColorProperty c=>new {c.Red,c.Green,c.Blue,c.Alpha},
                    IVectorProperty v when v.VectorValue is {} vec=>new {vec.X,vec.Y,vec.Z},
                    IPositionProperty p=>new {p.Region,p.Cell,p.BlockX,p.BlockY,p.Heading,
                        offset=p.Offset is {} o?new {o.X,o.Y,o.Z}:null,
                        rotation=p.Rotation is {} r?new {r.X,r.Y,r.Z,r.W}:null},
                    IWaveFormProperty w=>new {w.WaveFormType,w.Amplitude,w.Base,w.Frequency,w.Phase,w.Roughness,w.KeyFrames},
                    _=>DamageProbe.Number(item)
                };
            }
            if(value!=null && (field.Contains("IID",StringComparison.OrdinalIgnoreCase) ||
                field.Contains("InstanceId",StringComparison.OrdinalIgnoreCase) || item is IInt64Property))
                value=Who(value is ulong raw?raw:unchecked((ulong)Convert.ToInt64(value)));
        } catch {errors++;value=null;}
        return new {field,id=item.PropertyId,type=item.Type,value,
            flags=(item as IBitFieldProperty)?.Values?.ToArray(),label=(item as IEnumProperty)?.EnumString,
            textKey=item is IStringInfoProperty s?new {s.Table,s.Key,s.NumInsertions}:null};
    }
    Task OnScript(ScriptEventArgs e,bool ended)
    {
        var active=journal;
        var fx=(FX)e.FxId;
        bool hit=!ended && fx is (FX.OnDamage or FX.OnPhysicalDamage or FX.OnDamageCritical);
        var name=fx.ToString();
        bool extra=false;
        lock(gate){
            var local=self!=0?self:active!=null?player:0;
            if(local==0 || game==null)return Task.CompletedTask;
            var mine=Mine(local,e);
            if(!ended)Combat(e,name,mine);
            // Another actor's scripts are retained only when unattributed capture was requested.
            if(active==null || active!=journal || local!=player)return Task.CompletedTask;
            if(hit){
                var reason=mine?"accepted":Id(e.Properties,P.Damage_Originator)!=0 || e.ScriptSourceIid!=0?"other":"unknown";
                var key=name+"."+reason;
                ownership[key]=ownership.GetValueOrDefault(key)+1;
                if(!mine && e.ScriptTargetIid!=local && entities.ContainsKey(e.ScriptTargetIid))
                    active.Write("damageFilter",new {target=Who(e.ScriptTargetIid),name,reason,
                        scriptSelf=e.ScriptSourceIid==local,attackerSelf=Id(e.Properties,P.Combat_AttackerIID)==local});
            }
            if(!mine && !(name=="SL_OnDeath" && entities.ContainsKey(e.ScriptTargetIid)) &&
               !(e.ScriptTargetIid==local && (name.StartsWith("Quest_Player__") || name=="Combat_OnHit_Agent__Enter_World"))){
                if(!AllScripts)return Task.CompletedTask;
                extra=true;
            }
        }
        // Extra records use their own kind and never affect timing, counters or target tracking.
        ulong watch=extra?0:hit || name.StartsWith("Combat_OnHit_Agent__",StringComparison.Ordinal)?e.ScriptTargetIid:0;
        lock(gate){
            if(journal!=active || active.Done)return Task.CompletedTask;
            try {
                if(!ended && !extra)ScriptClock(e,name);
                var properties=e.Properties;
                Dictionary<uint,IProperty>? map=null;
                List<object>? fields=null;
                string? owner=null,attacker=null;
                int remaining=16384;
                bool failed=false;
                try {
                    if(properties?.Properties is {} values){
                        if(properties.OwnerId is ulong ownerId) owner=Who(ownerId);
                        map=new();
                        foreach(var item in values){
                            map.TryAdd(item.PropertyId,item);
                            if(remaining<=0){clipped++;break;}
                            try {
                                (fields??=new()).Add(Field(item,0,ref remaining));
                                if((P)item.PropertyId==P.Damage_Originator && DamageProbe.Number(item) is long origin && origin!=0)
                                    attacker=Who(unchecked((ulong)origin));
                                if(!extra && watch==0 && e.ScriptSourceIid==player && (P)item.PropertyId==P.Action_ScriptParams_m_iidTarget &&
                                   DamageProbe.Number(item) is long selectedId)watch=unchecked((ulong)selectedId);
                            } catch {errors++;}
                        }
                    }
                } catch {failed=true;errors++;}
                if(hit && properties!=null){
                    try {
                        if(attacker==null && properties.GetInt64PropertyValue((uint)P.Combat_AttackerIID) is long id && id!=0)
                            attacker=Who(unchecked((ulong)id));
                    } catch {errors++;}
                }
                if(extra)unattributed++;
                else if(hit){
                    damage++;
                    if(attacker!=null || e.ScriptSourceIid!=0)source++;
                    if(properties!=null)collection++;
                    if(map?.ContainsKey((uint)P.Damage_Percentage)==true)amount++;
                }
                if(!extra && !ended && fx==FX.Combat_OnHit_Agent__Melee)melee++;
                active.Write(extra?(ended?"otherScriptEnd":"otherScript"):ended?"scriptEnd":"script",new {
                    source=Who(e.ScriptSourceIid),target=Who(e.ScriptTargetIid),
                    sourcePresent=e.ScriptSourceIid!=0,propertiesPresent=properties!=null,
                    fx=name,e.FxId,e.SecondaryFxId,secondaryFx=((FX)e.SecondaryFxId).ToString(),
                    owner,attacker,fieldLimit=remaining==0,fields=fields??[],damageProbe=DamageProbe.Inspect(properties,map,failed)
                });
            } catch {errors++;}
        }
        return Observe(active,watch,"script");
    }
    internal void Stop(string reason)
    {
        if(journal is {} ending && feed is {} last)ReadCombat(ending,last);
        lock(gate){
            if(journal is not {} active)return;
            journal=null;
            active.Write("delivery",new {errors,entityErrors,clipped,damage,source,collection,fractions=amount,melee,unattributed,combatResults,unreadResults,combatMissed=feed?.Missed,ownership=new Dictionary<string,int>(ownership)});
            active.Stop(reason);
            ResetActors();
            status=active.Failed?"Write failed":active.Full?"Saved at size limit":"Saved locally";
            aliases.Clear();
        }
    }
    void DrawProbe()
    {

            var wide=ImGui.GetContentRegionAvail().X>=ImGui.GetFontSize()*22;
            ImGui.TextUnformatted("Full SDK capture  /  Local only");
            ImGui.Separator();
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(journal?.Status??status);
            ImGui.PopTextWrapPos();
            void Pair(string left,string right){
                ImGui.TextUnformatted(left);
                if(wide)ImGui.SameLine(ImGui.GetContentRegionAvail().X*0.53f);
                ImGui.TextUnformatted(right);
            }
            Pair($"Damage FX {damage}",$"With source {source}");
            Pair($"With fraction {amount}",$"Melee FX {melee}");
            Pair($"Read errors {errors}",$"Clipped {clipped}");
            if(CombatResults)Pair($"Combat results {combatResults}",unreadResults>0?$"Unreadable {unreadResults}":journal==null?"":feed==null?"Not available":"Reading");
            if(journal is {} active){
                string? timing=null;
                lock(gate)if(clock.Quest!=0){
                    var ms=clock.Elapsed(active.ElapsedMs);
                    var label=clock.Partial?"Partial":clock.End!=null?"Finished":"Quest";
                    timing=ms==null?"Waiting for first action":$"{label}  {TimeSpan.FromMilliseconds(ms.Value):mm\\:ss\\.f}";
                }
                if(timing!=null)ImGui.TextUnformatted(timing);
            }
            if(journal==null){
                ImGui.Checkbox("Lock HP sampling to selection",ref SoloHp);
                ImGui.Checkbox("Include unattributed scripts",ref AllScripts);
                ImGui.Checkbox("Include combat results (experimental)",ref CombatResults);
                if(ImGui.Button("Start full dump (5 min)")){
                    try {Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DdoMeter","Probes"));}
                    catch {status="Could not start local probe.";}
                }
            } else {
                if(ImGui.Button("Stop and save"))Stop("manual");
                if(wide)ImGui.SameLine();
                if(ImGui.Button("Mark trial"))lock(gate)journal?.Write("mark",new {trial=++trial});
            }
            if(journal!=null && soloTarget!=0)ImGui.TextUnformatted("Solo HP tracking locked");
            ImGui.TextUnformatted(wide?@"%LOCALAPPDATA%\DdoMeter\Probes":@"DdoMeter\Probes");
    }
}
