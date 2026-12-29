using System.Reflection;
using System.Text.Json;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Events;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;
using Unbalanced;

for(int bit=0;bit<32;bit++)
    if(DamageKinds.Names[bit]!=((DamageType)(bit+1)).ToString())throw new Exception($"Damage flag {bit} changed");
var druidTest=new DdoMeter.CharacterSnapshot();
foreach(var (field,value) in new Dictionary<string,int>{
    ["Character_DruidLevel"]=20,["Character_TotalLevel"]=34,["Feat_Race_Shifter_Traits"]=1,
    ["feat_epicpastlife_arcane_alpha_visible"]=3,["feat_epicpastlife_primal_charlie_visible"]=2,
    ["feat_epicpastlife_primal_bravo_visible_toggle"]=1,["Benefit_Druid_Shared_Spirit_3"]=1,
    ["enh_destiny2_magusoftheeclipse_moonlance_1"]=1,["enh_reaper_prr_a_3"]=1
})druidTest.Values[field]=value;
var druidXml=DdoMeter.BuildExport.Create(druidTest);
if(!druidXml.Descendants("Race").Any(x=>x.Value=="Shifter") ||
   druidXml.Descendants("FeatName").Count(x=>x.Value.Contains("Energy Criticals"))!=3 ||
   druidXml.Descendants("FeatName").Count(x=>x.Value.Contains("Colors of the Queen"))!=2 ||
   druidXml.Descendants("FeatName").Any(x=>x.Value.Contains("Fast Healing")) ||
   !druidXml.Descendants("DestinySpendInTree").Any(x=>x.Value.Contains("Moon Lance")) ||
   !druidXml.Descendants("ReaperSpendInTree").Any(x=>x.Value.Contains("PRR")) ||
   !druidXml.Descendants("EnhancementSpendInTree").SelectMany(x=>x.Descendants("Ranks")).Any(x=>x.Value=="3"))
    throw new Exception("Druid ranks, race or past lives");
Console.WriteLine("PASS Shifter, epic past life ranks, enhancement, destiny and Reaper trees");
var fight=new PersonalRun{Start=2000};
foreach(var (id,hp) in new[]{(18UL,158),(16UL,167),(17UL,166)})
    fight.Targets[id]=new(1879296729,"Lamordia Sea Lion",hp);
var fixture=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"sea-lions.json")));
foreach(var e in fixture.RootElement.EnumerateArray()){
    int ms=e.GetProperty("time").GetInt32();
    if(ms is 2282 or 3581 or 5182 or 6175)fight.Action(ms-300,"Two-handed melee",1879070391);
    var cur=e.GetProperty("current");
    fight.Damage(new(ms,e.GetProperty("id").GetUInt64(),e.GetProperty("fx").GetUInt32(),
        e.GetProperty("flags").GetUInt32(),e.GetProperty("fraction").GetSingle(),cur.ValueKind==JsonValueKind.Null?0:cur.GetSingle()));
}
fight.Death(16,3582);fight.Death(18,3588);fight.Death(17,6176);
fight.End=6176;
fight.Flush(7500,true);
if(fight.Events.Count!=12 || fight.Events.Sum(e=>e.Raw)!=747 || fight.Events.Sum(e=>e.Loss)!=491 ||
    fight.Events.Where(e=>e.Flags==32).Sum(e=>e.Raw)!=81 || fight.Events.Select(e=>e.Cast).Distinct().Count()!=4)
    throw new Exception("Multi-target reconstruction failed");
var entry=new DdoMeter.Completion(Guid.NewGuid(),DateTime.UtcNow,"Instance","Cold Snap Heroic R1",621453,40221);
var caption=Plugin.TraceLabel(entry with {CharacterName="Testhero"});
var targetCaption=Plugin.TraceLabel(entry with {Type="Target",Place="Lamordia Sea Lion",Duration=1750});
if(caption.Title!="Testhero · Cold Snap · Heroic R1" || !targetCaption.Title.StartsWith("Character not recorded") || !caption.Stats.Contains("10:21") || !caption.Stats.Contains("damage") ||
   !caption.Stats.Contains("DPS") || !targetCaption.Stats.StartsWith("Single target") || !targetCaption.Stats.Contains("00:01.750"))
    throw new Exception("Completion labels");
var focused=new PersonalRun{Focus=18};
var whole=new PersonalRun();
foreach(var segment in new[]{focused,whole}){
    segment.Targets[18]=fight.Targets[18];segment.Targets[16]=fight.Targets[16];
    segment.Action(1000,"Melee",1879070391);
    segment.Damage(new(1300,18,1,2,.5f,0));
    segment.Damage(new(1320,16,1,2,.5f,0));
    segment.Death(16,1400);if(segment.End!=null)throw new Exception("Other target stopped recording");
    segment.Death(18,2750);segment.Flush(4000,true);
}
if(focused.End-focused.Start!=1750 || focused.Events.Single().Id!=18 || whole.End!=null || whole.Events.Count!=2)
    throw new Exception("Target isolation");
var targetSnap=focused.Snapshot(new DdoMeter.Zone(10,"Area",123,"Quest","Heroic R1",new(){{"Fighter",8}},8),"0.16.3","8200.0054.7019.4009",4000);
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"target-run.json"),targetSnap.Json);
File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory,"target-part.json"),targetSnap.Parts.Single());
Console.WriteLine("PASS completion labels and one target ending while instance continues");
var darklake=new DdoMeter.Zone(1879305549,"Lake",1879305547,"The Darklake",
    QuestReport.Label(null,null,1,37,true,11,34,true),new(){{"Fighter",20}},34){IsExplorer=true};
var peace=new DdoMeter.Zone(11,"Town",0,null,"Unknown",new(){{"Fighter",8}},8){Peaceful=true};
JsonElement TargetQuest(DdoMeter.Zone where)=>JsonDocument.Parse(focused.Snapshot(where,"0.16.7","8200.0054.7019.4009",4000).Json)
    .RootElement.GetProperty("header").GetProperty("quest");
if(TargetQuest(peace).GetProperty("difficulty").GetString()!="normal" ||
   TargetQuest(peace).GetProperty("tier").ValueKind!=JsonValueKind.Null)throw new Exception("Peace zone difficulty");
focused.FirstDamageZone=darklake;
var savedQuest=TargetQuest(peace);
if(savedQuest.GetProperty("did").GetUInt32()!=1879305547 || savedQuest.GetProperty("skulls").GetInt32()!=1 ||
   savedQuest.GetProperty("tier").GetString()!="legendary" || savedQuest.GetProperty("difficulty").GetString()!="reaper")
    throw new Exception("Target difficulty changed after first damage");
focused.FirstDamageZone=null;
try{fight.Snapshot(darklake,"0.16.7","8200.0054.7019.4009",8000);throw new Exception("Explorer exported as instance");}
catch(InvalidOperationException ex)when(ex.Message.StartsWith("Explorer zones")){}
whole.PruneLive(310000,0);
if(whole.Events.Count!=0 || focused.Events.Count!=1)throw new Exception("Live retention");
Console.WriteLine("PASS Darklake R1 target, peace zone Normal, no explorer instance and bounded Live");
var groupCheck=new Participation();
var partyMember=Proxy.Mock<IPartyMember>(("get_Id",654321UL),("get_Location",Proxy.Mock<ILocation>(("get_InstanceId",27u))));
groupCheck.Observe(123,9,[]);
if(groupCheck.Value!="solo")throw new Exception("Solo roster");
groupCheck.Observe(123,9,[partyMember]);
if(groupCheck.Value!="solo")throw new Exception("Unrelated instance counted");
groupCheck.Observe(123,27,[partyMember]);groupCheck.Observe(123,27,[]);
if(groupCheck.Value!="party")throw new Exception("Party label lost on departure");
var contributor=new Participation();
contributor.Observe(123,0,[partyMember]);
if(contributor.Value!="unknown")throw new Exception("Unknown location marked solo");
contributor.Observe(123,0,[partyMember],654321);
if(contributor.Value!="party")throw new Exception("Party contribution missed");
fight.Group.Observe(123,27,[partyMember]);
var groupHeader=fight.Snapshot(peace with {QuestId=123,World="Thrane",Peaceful=false},"0.16.8","8200.0054.7019.4009",8000).Json;
if(groupHeader.Contains("654321") || !groupHeader.Contains("\"participation\":\"party\"") ||
   !groupHeader.Contains("\"world\":\"Thrane\"") || targetSnap.Json.Contains("participation"))throw new Exception("Participation metadata");
Console.WriteLine("PASS Solo, Party, departed member, different instance and world metadata");
var receives=0;
Task<DdoMeter.RunBuild?> FakeBuild(){
    receives++;
    var character=new DdoMeter.CharacterSnapshot();
    character.Values["Character_FighterLevel"]=8;
    character.Values["Character_TotalLevel"]=8;
    var xml=DdoMeter.BuildExport.Create(character).ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
    return Task.FromResult<DdoMeter.RunBuild?>(new("Testhero","first_damage",DateTime.UtcNow,xml));
}
var armed=new PersonalRun{Focus=18};
armed.Action(1,"Melee",42);
armed.StartBuild(16,FakeBuild);
if(receives!=0)throw new Exception("Captured build for the wrong target");
armed.StartBuild(18,FakeBuild);armed.StartBuild(18,FakeBuild);
var enriched=targetSnap with {Build=await armed.Build!};
var stored=new DdoMeter.CompletionStore(Path.Combine(AppContext.BaseDirectory,"archive",Guid.NewGuid().ToString("N")));
stored.Write(entry with {Id=enriched.Id},enriched);
var reopened=stored.Load(enriched.Id);
if(receives!=1 || reopened.Build!=enriched.Build || !reopened.Manifest().Contains("Testhero") ||
    targetSnap.Manifest().Contains("Testhero"))throw new Exception("Snapshot retention failed");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"build-run.json"),reopened.Manifest());
Console.WriteLine("PASS first damage only, separate DDOBuild file, archive and upload manifest");
var tempArchive=Path.Combine(AppContext.BaseDirectory,"retention",Guid.NewGuid().ToString("N"));
var archives=new DdoMeter.CompletionStore(tempArchive);
archives.LoadRetention();
var moment=DateTime.UtcNow;
if(archives.Days!=30)throw new Exception("Retention default");
archives.Write(entry with {Id=enriched.Id,At=moment.AddDays(-31)},enriched);
var extraFile=Path.Combine(tempArchive,"custom.zip");
File.WriteAllText(extraFile,"unrelated file");
archives.SetRetention(0);
var restarted=new DdoMeter.CompletionStore(tempArchive);
restarted.LoadRetention();restarted.Prune(moment);
if(restarted.Days!=0 || restarted.List().Length!=1)throw new Exception("Permanent archive lost");
restarted.SetRetention(60);restarted.Prune(moment);
if(restarted.List().Length!=1)throw new Exception("Premature expiry");
restarted.SetRetention(30);restarted.Prune(moment);
if(restarted.List().Length!=0 || !File.Exists(extraFile))throw new Exception("Archive cleanup scope");
Console.WriteLine("PASS default retention, permanent after restart, 60 and 30 day cleanup and unrelated files");
var colors=new BarColors();
var ability=Breakdown.Rows(fight.Events.ToArray(),0,false,colors).Single();
var extra=fight.Events.First() with {Action="Trip",Cast=0,Loss=1000,Enemy=new(10,"Kobold",1200)};
var mixed=Breakdown.Rows([..fight.Events,extra],0,false,colors);
var enemies=Breakdown.Rows([extra,..fight.Events],2,false,colors);
if(ability.PerCast!=491d/4 || Breakdown.Rows(fight.Events.ToArray(),0,true,colors).Single().PerCast!=747d/4 ||
    mixed[0].PerCast!=null || mixed[1].Tint!=ability.Tint || mixed[0].Tint==mixed[1].Tint ||
    enemies[0].Tint==enemies[1].Tint || colors.For(0,"Trip")!=mixed[0].Tint)
    throw new Exception("Breakdown colors or damage per cast changed");
Console.WriteLine("PASS grouped casts, missing cast, overkill, target colors and ability ranking changes");
var snap=fight.Snapshot(new DdoMeter.Zone(10,"Area",123,"Quest","Heroic R1",new(){{"Fighter",8}},8),"0.16.0","8200.0054.7019.4009",8000);
var recorded=new LocalReplay(snap,did=>did==1879296729?"Lamordia Sea Lion":null);
var complete=recorded.At(recorded.Duration,0);
if(complete.Rows.Sum(h=>h.Loss)!=491 || complete.Rows.Sum(h=>h.Raw)!=747 ||
    complete.Rows.Select(h=>h.Cast).Distinct().Count()!=4 || complete.Rows.Any(h=>h.Enemy.Name!="Lamordia Sea Lion") ||
    recorded.At(0,0).Rows.Length!=0 || recorded.At(recorded.Duration,1).Rows.Length>=complete.Rows.Length ||
    complete.Rows.Where(x=>x.Kind=="Fire").Sum(x=>x.Raw)!=81)
    throw new Exception("Local Replay grouping or time window failed");
Console.WriteLine("PASS Replay rows, scrub, window, casts, target names and damage types");
var replay=new DdoMeter.TracePlayback(snap);
if(replay.Hits[^1].Raw!=747 || replay.Hits[^1].Total!=491)throw new Exception("Replay accounting");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"fixture-run.json"),snap.Json);
File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory,"fixture-part.json"),snap.Parts.Single());
Console.WriteLine("PASS three sea lions, 4 swings, 12 components, 491 effective, 747 raw and replay");
var heroic=new QuestReport("Cold Snap",11,10,1,ExperienceType.Reaper);
if(QuestReport.Label(heroic with {Level=39},null,1,37,false,11)!="Legendary R1")throw new Exception("High level R1");
var high=heroic with {Mode=12,Level=38,Skulls=3};
if(QuestReport.Label(null,null,1,37,true,11,34,true)!="Legendary R1 · Explorer (tier inferred)" ||
   QuestReport.Label(heroic,null,0,37,true,11,11,true)!="Heroic R1 · Explorer" ||
   QuestReport.Label(null,10,1,37,true,11,34,true)!="Legendary Elite · Explorer")
    throw new Exception("Darklake selector or report was ignored");
if(QuestReport.Label(null,null,1,36,true,8,8)!="Heroic Explorer" ||
   QuestReport.Label(null,null,1,36,true,8,34)!="Explorer" ||
   QuestReport.Label(null,5,1,36,true,8,34)!="Legendary Explorer")
    throw new Exception("Explorer inherited a cached difficulty");
if(!heroic.Matches("Cold Snap") || heroic.Matches("Body and Mind") ||
    QuestReport.Label(heroic,null,4,36)!="Heroic R1" ||
    QuestReport.Label(high,null,1,36)!="Legendary R3" ||
    QuestReport.Label(high with {Level=31},null,1,29)!="Epic R3" ||
    QuestReport.Label(null,null,1,36)!="R1 (tier unknown)" ||
    QuestReport.Label(high with {Mode=10},null,1,36)!="Legendary Elite")
    throw new Exception("Quest difficulty mismatch");
Console.WriteLine("PASS Heroic, Epic, Legendary, stale skull count and delayed report");
var clock=new QuestTimer();
clock.Portal();
clock.Action(100,"loading");
clock.Area();
clock.Move(1200,new(0,0,0));
clock.Move(1300,new(200,300,1));
clock.Move(1400,new(200,300,1));
clock.Move(1500,new(200.3f,300,1));
clock.Move(1600,new(200.6f,300,1));
clock.Action(2000,"attack");
clock.Resolve(123);
if(clock.Start!=1500 || clock.Partial || clock.Reason!="movement")throw new Exception("Loading time or metadata delay counted");
clock.Portal();clock.Area();clock.Resolve(123);
clock.Complete(6800);clock.Complete(7200);
if(clock.Elapsed(9000)!=5300)throw new Exception("Timer did not preserve internal transition or completion");
clock.Portal();clock.Area();clock.Resolve(123);
if(clock.Start!=null)throw new Exception("Repeated quest reused previous timer");
clock.Action(11000,"hotbar");clock.Complete(15000);
if(clock.Elapsed(18000)!=4000)throw new Exception("Action timer mismatch");
var partialClock=new QuestTimer();partialClock.Resolve(123);
if(!partialClock.Partial || partialClock.Start!=null)throw new Exception("Mid-run capture not flagged");
Console.WriteLine("PASS loading, first movement, delayed quest ID, transition, completion, repeat and partial run");
var path=Path.Combine(AppContext.BaseDirectory,"tests",Guid.NewGuid().ToString("N"));
var script=Proxy.Mock<IEventRegistrar<ScriptEventArgs>>();
var logout=Proxy.Mock<IEventRegistrar>();
var portal=Proxy.Mock<IEventRegistrar>();
var map=Proxy.Mock<IEventRegistrar<uint>>();
var stop=Proxy.Mock<IEventRegistrar<ScriptEventArgs>>();
var effects=Proxy.Mock<IEventRegistrar<IEffectAblativeUse>>();
var actor=Proxy.Mock<IEntity>(("get_InstanceId",9UL),("get_HitPoints_Max",132),("get_HitPoints_Current",-23),
    ("get_InstanceProperties",Proxy.Mock<IPropertyCollection>(("get_Properties",new[]{Value(11)}))));
if(Plugin.BasicMelee((CombatStyle)12,false)!="Unarmed" || Plugin.BasicMelee(CombatStyle.Axe,true)!="Two-handed melee" ||
   Plugin.BasicMelee(CombatStyle.Dual,false)!="Melee")throw new Exception("Melee style mismatch");
var punches=new PersonalRun{Start=1000};
punches.Targets[1]=new(1,"Enemy",10000);
punches.Action(1144,"Two-handed melee",1879070391,false,false,1);
punches.Damage(new(1322,1,1,4,.1f,0));
punches.Damage(new(1322,1,2,4,.1f,0));
punches.ConfirmPunch(1323,1);
punches.Action(1518,"Unarmed",1879070391,false,false,1);
punches.ConfirmPunch(1720,1);
punches.Damage(new(1722,1,1,4,.1f,0));
punches.End=2000;
punches.Flush(2100,true);
var punchReplay=new LocalReplay(punches.Snapshot(new DdoMeter.Zone(10,"Area",123,"Quest","Legendary R1",new(){{"Monk",20}},34),"0.17.6","8200.0054.7019.4009",2100));
var punchesBack=punchReplay.At(1000,0).Rows;
if(punchesBack.Length!=2 || punchesBack.Any(e=>e.Action!="Unarmed") || punchesBack.Select(e=>e.Cast).Distinct().Count()!=2)
    throw new Exception("Unarmed attribution");
Console.WriteLine("PASS weapon change, Punch before and after damage, paired callbacks and unarmed replay");
var caster=new PersonalRun{Start=0};
caster.Targets[1]=new(123,"Target",10000);
caster.Targets[2]=new(124,"Second",10000);
caster.Action(100,"Ice Flowers",1879149830,true);
caster.Action(1250,"Heal",1879049909,true,true,99);
caster.Damage(new(1478,1,1,128,.1f,0));
caster.Action(2000,"Tsunami",1879164176,true);
caster.Damage(new(2280,1,1,4,.1f,0));
caster.Damage(new(2281,2,1,4,.1f,0));
caster.Action(3000,"Burst of Glacial Wrath",1879221311,true);
caster.Damage(new(3370,1,1,128,.1f,0));
caster.End=4000;
caster.Flush(4000,true);
var spells=caster.Snapshot(new DdoMeter.Zone(10,"Area",123,"Quest","Legendary R1",new(){{"Druid",20}},34),"0.17.3","8200.0054.7019.4009",4000);
var spellReplay=new LocalReplay(spells,null,id=>caster.Events.First(e=>e.Ability==id).Action);
var restored=spellReplay.At(spellReplay.Duration,0).Rows;
if(!restored.Select(e=>e.Action).SequenceEqual(new[]{"Ice Flowers","Tsunami","Tsunami","Burst of Glacial Wrath"}) ||
   restored.Select(e=>e.Cast).Distinct().Count()!=3 || !spells.Json.Contains("ability_1879164176") || !spells.Json.Contains("ability_1879221311"))
    throw new Exception("Caster replay failed");
Console.WriteLine("PASS delayed Ice Flowers, multi-target spell casts, distinct summary and replay");
var plugin=new Plugin();
var healingTest=new PersonalRun();
healingTest.Targets[1]=new(123,"Enemy",10000);
healingTest.Action(100,"Heal",1879049909,true,true,99);
healingTest.Damage(new(300,1,1,128,.1f,0));
healingTest.Action(2000,"Heal",1879049909,true,true,1);
healingTest.Damage(new(2050,1,1,4,.1f,0));
healingTest.Damage(new(2100,1,1,1u<<22,.1f,0));
healingTest.Flush(3000,true);
if(!healingTest.Events.Select(e=>e.Action).SequenceEqual(new[]{"Unassigned","Unassigned","Heal"}))
    throw new Exception("Healing attribution");
Console.WriteLine("PASS self-heal during delayed Ice Flowers, unrelated damage and targeted positive damage");
IEntity EquippedTestItem(int slot,bool equipped,ulong owner=77){
    IProperty Prop(P field,int n)=>Proxy.Mock<IProperty>(("get_PropertyId",(uint)field),("get_Value",n));
    var props=new[]{Prop(slot%2==0?P.Inventory_Slot:P.Container_Slot,slot),Prop(P.Inventory_IsEquipped,equipped?1:0)};
    return Proxy.Mock<IEntity>(("get_OwnerId",owner),("get_InstanceId",(ulong)slot+owner*100+(equipped?0UL:50UL)),
        ("get_Name","Item "+slot),("get_DetailedProperties",Proxy.Mock<IPropertyCollection>(("get_Properties",props))));
}
druidTest.Gear["Armor"]="Legendary Bronze Dragonscale Plate";
druidTest.Gear["MainHand"]="Attuned Bone Sickle";
druidTest.GearDefinitions["Armor"]=123456;
druidTest.Inserts["Armor"]=[(0,"Diamond of Strength +1",123,2),(-1,"Reaper Enchantment: Physical Resistance Rating",1879235944,null)];
druidTest.Inserts["MainHand"]=[(1,"Frozen Wanderer:  Wisdom (Rare)",125,null),(0,"Iceclaw",1879281102,1),(-2,"Sentient Jewel of Blackrazor",1879174668,null)];
var insertTest=DdoMeter.BuildExport.Create(druidTest);
if(!insertTest.Descendants("Filigree").Any(x=>x.Element("Rare")!=null && x.Element("Name")?.Value=="Frozen Wanderer: +1 Wisdom") ||
    insertTest.Descendants().Any(x=>x.Name.LocalName is "GameInsert" or "GameId" or "SlotId") ||
    !insertTest.Descendants("SelectedAugment").Any(x=>x.Value=="Iceclaw: Wisdom") ||
    !insertTest.Descendants("SelectedAugment").Any(x=>x.Value=="+3 PRR") ||
    insertTest.Descendants("Personality").Single().Value!="Sentient Jewel of Blackrazor" ||
    insertTest.Descendants("NumFiligrees").Single().Value!="1")throw new Exception("DDOBuilderV2 equipment schema");
Console.WriteLine("PASS standard DDOBuild sockets, rare filigree and personality without extension fields");
var fighterTest=new DdoMeter.CharacterSnapshot();
fighterTest.Values["Character_FighterLevel"]=8;
fighterTest.Values["Character_TotalLevel"]=8;
using(var resource=typeof(DdoMeter.BuildExport).Assembly.GetManifestResourceStream("BuildCatalog.json")!){
    using var selectionsDoc=JsonDocument.Parse(resource);
    foreach(var tree in selectionsDoc.RootElement.GetProperty("selections").EnumerateArray().GroupBy(x=>x.GetProperty("source").GetString()!))
        fighterTest.SelectedRanks[tree.Key]=tree.SelectMany(n=>n.GetProperty("ids").EnumerateArray().Select(i=>i.GetUInt32())).ToArray();
}
var fighterXml=DdoMeter.BuildExport.Create(fighterTest);
var fighterNotes=fighterXml.Descendants("Notes").Single().Value;
foreach(var expected in new[]{"Dragon Lord: 16","Falconry: 7","Duergar: 19","Ravager (Fighter): 11","Dire Thaumaturge: 9","Grim Barricade: 13","Dread Adversary: 11"})
    if(!fighterNotes.Contains(expected+" AP mapped"))throw new Exception("Missing AP: "+expected+" "+fighterNotes);
if(fighterXml.Descendants("TrainedEnhancement").Where(x=>x.Parent?.Name.LocalName!="DestinySpendInTree").Sum(x=>(int)x.Element("Ranks")!)!=75)
    throw new Exception("Incorrect rank count");
foreach(var expected in new[]{"Shadowdancer: 23","Fatesinger: 14","Shiradi Champion: 35","Primal Avatar: 21","Magus of the Eclipse: 37","Draconic Incarnation: 14"})
    if(!fighterNotes.Contains(expected+" AP mapped"))throw new Exception("Missing destiny AP: "+expected+" "+fighterNotes);
Console.WriteLine("PASS 72 destiny AP each for ranged and caster selections");
Console.WriteLine("PASS 75 purchased ranks, 53 enhancement AP and 33 Reaper AP");
var date=new DateTime(2026,12,28,2,9,56,654);
if(Plugin.ExportFileName("Zentek Ken",date)!="Unbalanced-Zentek Ken-20261228-020956-654.DDOBuild"
    ||Plugin.ExportFileName("A/B",date).Contains('/')||Plugin.ExportFileName(null,date).Contains("--"))
    throw new Exception("Character export filename");
IEntity PackedItem(uint packed,string name){
    var field=Proxy.Mock<IProperty>(("get_PropertyId",(uint)P.Container_Slot),("get_Value",unchecked((int)packed)));
    return Proxy.Mock<IEntity>(("get_OwnerId",77UL),("get_InstanceId",(ulong)packed),("get_Name",name),
        ("get_InstanceProperties",Proxy.Mock<IPropertyCollection>(("get_Properties",new[]{field}))));
}
var packedItems=Enumerable.Range(2,16).Select(i=>PackedItem(ContainerSlotValue.FromEquipment((uint)i),"Gear "+i))
    .Append(PackedItem(ContainerSlotValue.FromBackpackIndex(2),"Backpack")).ToArray();
if(!DdoMeter.Equipment.InBackpack(packedItems.Last()) || packedItems.Take(16).Any(DdoMeter.Equipment.InBackpack))
    throw new Exception("Backpack and worn channel separation");
var packedGear=new DdoMeter.CharacterSnapshot();
await DdoMeter.Equipment.ReadAsync(Proxy.Mock<IDdoGameDataProvider>(("GetEntitiesAsync",Task.FromResult<IReadOnlyList<IEntity>>(packedItems))),
    Proxy.Mock<IEntity>(("get_InstanceId",77UL)),packedGear);
if(packedGear.Gear.Count!=16 || packedGear.Gear["Helmet"]!="Gear 2" || packedGear.Gear["Goggles"]!="Gear 3")
    throw new Exception("Packed equipment lookup: "+packedGear.Gear.Count);
Console.WriteLine("PASS packed equipment slots, backpack exclusion and character filenames");
var gearEntities=Enumerable.Range(2,16).Select(n=>EquippedTestItem(n,true))
    .Append(EquippedTestItem(2,false)).Append(EquippedTestItem(3,true,78)).ToArray();
var gearProvider=Proxy.Mock<IDdoGameDataProvider>(("GetEntitiesAsync",Task.FromResult<IReadOnlyList<IEntity>>(gearEntities)));
var allGear=new DdoMeter.CharacterSnapshot();
await DdoMeter.Equipment.ReadAsync(gearProvider,Proxy.Mock<IEntity>(("get_InstanceId",77UL)),allGear);
if(allGear.Gear.Count!=16 || allGear.Gear["Helmet"]!="Item 2" || allGear.Gear["Goggles"]!="Item 3")
    throw new Exception("Incomplete equipment lookup: "+allGear.Gear.Count);
Console.WriteLine("PASS all 16 gear slots, detailed property fallback, unequipped and foreign items");
var gameFolder=Environment.GetEnvironmentVariable("UNBALANCED_TEST_DAT");
var master=gameFolder==null?null:PropertyMasterFactory.GetPropertyMaster(VoK.Sdk.GameId.DDO,gameFolder);
plugin.Initialize(Proxy.Mock<IDdoGameDataProvider>(("get_PropertyMaster",master!),("GetCurrentCharacterId",123456789UL),("get_ClientVersion","test"),("GetSelectedObjectId",9UL),("GetInstanceQuestDidAsync",Task.FromResult<uint?>(123)),("InTownAsync",Task.FromResult<bool?>(false)),("GetEntityAsync",(Func<ulong,Task<IEntity>>)(id=>Task.FromResult(id==9?actor:Proxy.Mock<IEntity>(("get_InstanceId",id),("get_HitPoints_Max",471)))))),
    Proxy.Mock<IDdoEventProvider>(("get_OnRunScript",script),("get_OnStopScript",stop),("get_OnEffectAblativeUse",effects),("get_OnLogout",logout),("get_OnExitPortalSpace",portal),("get_OnMapAreaChange",map)),"");
if(master!=null){
    IProperty BonusProp(P key,uint number)=>Proxy.Mock<IProperty>(("get_PropertyId",(uint)key),("get_Value",number));
    var profile=Proxy.Mock<IArrayProperty>(("get_PropertyId",(uint)P.Examination_Profile_m_aEffect),
        ("get_Properties",new[]{BonusProp(P.Examination_Profile_m_didEffect,1879235943),BonusProp(P.Examination_Profile_m_didEffect,1879211647)}));
    IEntity Ring(bool examined,bool bag=false)=>Proxy.Mock<IEntity>(("get_OwnerId",77UL),("get_InstanceId",bag?1001UL:999UL),
        ("get_Name","Test ring"),("get_InstanceProperties",Proxy.Mock<IPropertyCollection>(("get_Properties",new[]{
            BonusProp(P.Container_Slot,bag?ContainerSlotValue.FromBackpackIndex(6):ContainerSlotValue.FromEquipment(6)),
            BonusProp(P.Effect_HasMythicBonus,1),BonusProp(P.Effect_HasReaperBonus,1)}))),
        ("get_DetailedProperties",Proxy.Mock<IPropertyCollection>(("get_Properties",examined?new IProperty[]{profile}:Array.Empty<IProperty>()))));
    foreach(var cached in new[]{false,true}){
        var requests=new List<ulong>();
        int reads=0;
        var source=Proxy.Mock<IDdoGameDataProvider>(("get_PropertyMaster",master),("GetCurrentCharacterId",77UL),
            ("GetEntitiesAsync",Task.FromResult<IReadOnlyList<IEntity>>(new[]{Ring(cached),Ring(false,true)})),
            ("ExamineObject",(Func<ulong,int>)(id=>{requests.Add(id);return 1;})),
            ("GetEntityAsync",(Func<ulong,Task<IEntity>>)(id=>Task.FromResult(Ring(++reads>=2)))));
        var state=new DdoMeter.CharacterSnapshot();
        await DdoMeter.Equipment.ReadAsync(source,Proxy.Mock<IEntity>(("get_InstanceId",77UL)),state);
        if(!requests.SequenceEqual(cached?Array.Empty<ulong>():new[]{999UL}) ||
            state.Inserts.GetValueOrDefault("Ring1")?.Count!=2 || state.Notes.Count>0 ||
            reads!=(cached?0:2))throw new Exception("Equipped examination queue: "+string.Join(",",requests)+" "+string.Join(",",state.Notes));
    }
    Console.WriteLine("PASS automatic bonus examination, delayed refresh, cache hit and backpack exclusion");
    var notify=new DdoMeter.Equipment.Examinations();
    var reported=new List<(int,int)>();
    var eventOnly=Proxy.Mock<IDdoGameDataProvider>(("get_PropertyMaster",master),("GetCurrentCharacterId",77UL),
        ("GetEntitiesAsync",Task.FromResult<IReadOnlyList<IEntity>>(new[]{Ring(false)})),
        ("ExamineObject",(Func<ulong,int>)(id=>{
            var data=Proxy.Mock<IPropertyCollection>(("get_Properties",new IProperty[]{profile}));
            _=notify.Notify(1001UL,data);
            _=notify.Notify(id,data);
            return 1;
        })),
        ("GetEntityAsync",(Func<ulong,Task<IEntity>>)(id=>Task.FromResult(Ring(false)))));
    var notifiedGear=new DdoMeter.CharacterSnapshot();
    await DdoMeter.Equipment.ReadAsync(eventOnly,Proxy.Mock<IEntity>(("get_InstanceId",77UL)),notifiedGear,
        notify,(done,total)=>reported.Add((done,total)));
    if(!reported.SequenceEqual(new[]{(0,1),(1,1)}) || notifiedGear.Inserts["Ring1"].Count!=2)
        throw new Exception("Matching item examination notification and progress");
    Console.WriteLine("PASS item completion event before cache refresh and export progress");
    var examinedIds=new List<ulong>();
    var emptyProfile=Proxy.Mock<IArrayProperty>(("get_PropertyId",(uint)P.Examination_Profile_m_aEffect),
        ("get_Properties",Array.Empty<IProperty>()));
    var gems=Proxy.Mock<IArrayProperty>(("get_PropertyId",(uint)P.Augment_Array),
        ("get_Properties",new[]{BonusProp(P.Augment_DataID,1879173162)}));
    var freshProps=Proxy.Mock<IPropertyCollection>(("get_Properties",new IProperty[]{emptyProfile,gems,
        BonusProp(P.Slotted_Filigree_1,1879243538),BonusProp(P.SentientJewelDID,1879174668)}));
    var timerCold=System.Diagnostics.Stopwatch.StartNew();
    var uncached=Proxy.Mock<IDdoGameDataProvider>(("get_PropertyMaster",master),("GetCurrentCharacterId",77UL),
        ("GetEntitiesAsync",Task.FromResult<IReadOnlyList<IEntity>>(packedItems)),
        ("ExamineObject",(Func<ulong,int>)(id=>{examinedIds.Add(id);return examinedIds.Count;})),
        ("GetEntityAsync",(Func<ulong,Task<IEntity>>)(id=>Task.FromResult(Proxy.Mock<IEntity>(
            ("get_OwnerId",77UL),("get_InstanceId",id),("get_DetailedProperties",
                id==packedItems[15].InstanceId && timerCold.ElapsedMilliseconds<5200 ? null! : freshProps))))));
    var fullGear=new DdoMeter.CharacterSnapshot();
    await DdoMeter.Equipment.ReadAsync(uncached,Proxy.Mock<IEntity>(("get_InstanceId",77UL)),fullGear);
    if(examinedIds.Count!=16 || !examinedIds.ToHashSet().SetEquals(packedItems.Take(16).Select(x=>x.InstanceId)) ||
        fullGear.Inserts.Count!=16 || fullGear.Inserts.Values.Any(v=>v.Count!=3) || fullGear.Notes.Count!=0)
        throw new Exception("Full equipment examination and socket refresh");
    Console.WriteLine("PASS 16 unflagged worn items, final gem, filigree and jewel arriving after five seconds");
    foreach(var (variant,name) in new[]{(1879149827u,"Ice Flowers"),(1879274875u,"Tsunami"),(1879221310u,"Burst of Glacial Wrath"),(1879274457u,"Moonlance"),(1879141124u,"Heal")}){
        var skill=plugin.Spell(variant);
        if(skill?.Name!=name || skill.ImageId==0 || plugin.IsHealing(skill.Definitions[0])!=(name=="Heal"))throw new Exception("Variant lookup failed: "+variant+" = "+skill);
    }
    var lake=Plugin.QuestInfo(Proxy.Mock<IDdoGameDataProvider>(("get_PropertyMaster",master)),1879305547);
    if(lake!=(37,11,true,true))throw new Exception("Darklake DAT mismatch "+lake);
    foreach(var (id,expected) in new[]{(1879070405u,"Bow Attack"),(1879070431u,"Thrown Attack"),(1879072134u,"Repeating Crossbow Attack"),(1879070421u,"Crossbow Attack"),(1879252102u,"Take 'em Down"),(1879263767u,"Shadowstrike (Ranged)"),(1879252125u,"Shoot First")})
        if(plugin.Spell(id)?.Name!=expected)throw new Exception("Ranged lookup failed "+id);
    Console.WriteLine("PASS Darklake, crossbow, special attacks and installed spell names and icons");
}
var emit=(Func<ScriptEventArgs,Task>)((Proxy)script).handler!;
await emit(new((uint)FX.OnDamage,0,0,9,null!));
if(Directory.Exists(path))throw new Exception("Probe started without request");
plugin.Start(path);
await emit(new((uint)FX.OnDamage,0,0,9,null!));
await emit(new((uint)FX.OnDamage,0,123456789,9,null!));
IProperty Value(int n)=>Proxy.Mock<IProperty>(("get_PropertyId",(uint)P.DamageValue),("get_Value",n));
var attacker=Proxy.Mock<IInt64Property>(("get_PropertyId",(uint)P.Combat_AttackerIID),("get_Int64Value",123456789L));
var other=Proxy.Mock<IProperty>(("get_PropertyId",(uint)P.Combat_DamageBonus),("get_Value",17));
var text=Proxy.Mock<IStringProperty>(("get_PropertyId",(uint)P.DamageValue),("get_StringValue","private text"));
var nested=Proxy.Mock<IArrayProperty>(("get_PropertyId",123u),("get_Properties",new IProperty[]{attacker,other,text}));
var props=Proxy.Mock<IPropertyCollection>(("get_Properties",new[]{Value(125),Value(19),nested}),
    ("get_OwnerId",9UL),("GetInt64PropertyValue",123456789L));
await emit(new((uint)FX.OnPhysicalDamage,0,123456789,9,props));
await emit(new((uint)FX.Combat_OnHit_Agent__Melee,1,123456789,9,null!));
var origin=Proxy.Mock<IInt64Property>(("get_PropertyId",(uint)P.Damage_Originator),("get_Int64Value",123456789L));
var fraction=Proxy.Mock<IFloatProperty>(("get_PropertyId",(uint)P.Damage_Percentage),("get_FloatValue",11f/132));
var damageFields=Proxy.Mock<IPropertyCollection>(("get_Properties",new IProperty[]{origin,fraction}));
if(Plugin.Mine(987654321,new((uint)FX.OnDamage,0,987654321,9,damageFields)) ||
   !Plugin.Mine(123456789,new((uint)FX.OnDamage,0,0,9,damageFields)) ||
   Plugin.Mine(0,new((uint)FX.OnDamage,0,0,9,null!)))
    throw new Exception("Damage origin must take precedence over script source");
await emit(new((uint)FX.OnDamage,0,0,9,damageFields));
await emit(new(123456,0,123456789,9,null!));
await ((Func<ScriptEventArgs,Task>)((Proxy)stop).handler!)(new(123456,0,123456789,9,null!));
await ((Func<IEffectAblativeUse,Task>)((Proxy)effects).handler!)(Proxy.Mock<IEffectAblativeUse>(("get_EffectId",20),("get_DamageAmount",42)));
await ((Func<Task>)((Proxy)logout).handler!)();
var solo=Path.Combine(path,"solo");
plugin.SoloHp=true;
plugin.Start(solo);
await ((Func<Task>)((Proxy)portal).handler!)();
await ((Func<uint,Task>)((Proxy)map).handler!)(456);
await emit(new((uint)FX.Combat_OnHit_Agent__Enter_World,0,0,123456789,null!));
await emit(new((uint)FX.Skill_Anim_Player___LockPick_Start,0,123456789,123456789,null!));
await Task.Delay(380);
plugin.ClientFrameStep();
await emit(new((uint)FX.Quest_Player__QuestComplete,0,0,123456789,null!));
plugin.Stop("manual");
var soloEvents=File.ReadAllLines(Directory.GetFiles(solo).Single()).Select(x=>JsonDocument.Parse(x).RootElement).ToArray();
if(soloEvents.Single(x=>x.GetProperty("kind").GetString()=="questStart").GetProperty("data").GetProperty("reason").GetString()!="Skill_Anim_Player___LockPick_Start" ||
    soloEvents.Single(x=>x.GetProperty("kind").GetString()=="questEnd").GetProperty("data").GetProperty("durationMs").GetInt64()<350)
    throw new Exception("Quest callback timing mismatch");
var vitals=File.ReadAllLines(Directory.GetFiles(solo).Single()).Select(x=>JsonDocument.Parse(x).RootElement)
    .Single(x=>x.GetProperty("kind").GetString()=="vitals").GetProperty("data");
if(vitals.GetProperty("hp").GetInt32()!=-23 || vitals.GetProperty("actor").GetString()=="self")throw new Exception("Solo HP mismatch");
plugin.Dispose();
var file=Directory.GetFiles(path).Single();
var rows=File.ReadAllLines(file).Select(x=>JsonDocument.Parse(x).RootElement).ToArray();
JsonElement[] Kind(string kind)=>rows.Where(x=>x.GetProperty("kind").GetString()==kind).Select(x=>x.GetProperty("data")).ToArray();
var scripts=Kind("script");
if(scripts.Any(x=>x.GetProperty("source").GetString()=="unknown" && x.GetProperty("attacker").ValueKind==JsonValueKind.Null))
    throw new Exception("Unattributed script retained");
if(Kind("vitals").Length!=0 || !Kind("maxHp").Any(x=>x.GetProperty("max").GetInt32()==132) || Kind("entityFields").Length!=0 ||
    Kind("absorption").Single().GetProperty("DamageAmount").GetInt32()!=42 || Kind("scriptEnd").Length!=1 ||
    scripts[3].GetProperty("attacker").GetString()!="self" || scripts[4].GetProperty("FxId").GetInt32()!=123456)
    throw new Exception("Full dump mismatch");
var data=scripts[1];
var nestedFields=data.GetProperty("fields")[2].GetProperty("value");
if(nestedFields[0].GetProperty("value").GetString()!="self" || nestedFields[1].GetProperty("value").GetInt32()!=17 ||
   data.GetProperty("attacker").GetString()!="self" || data.GetProperty("owner").GetString()!=data.GetProperty("target").GetString() ||
   File.ReadAllText(file).Contains("private text"))throw new Exception("Nested fields or alias mismatch");
if(scripts.Length!=5 || rows[^1].GetProperty("data").GetProperty("reason").GetString()!="logout" ||
    scripts[0].GetProperty("damageProbe").GetProperty("state").GetString()!="no_collection" ||
    scripts[1].GetProperty("source").GetString()!="self" ||
    !scripts[1].GetProperty("fields").EnumerateArray().Take(2).Select(x=>x.GetProperty("value").GetInt32()).SequenceEqual(new[]{125,19}) ||
    Kind("delivery").Single().GetProperty("entityErrors").GetInt32()!=0 ||
    Kind("delivery").Single().GetProperty("errors").GetInt32()!=0 ||
    File.ReadAllText(file).Contains("123456789"))throw new Exception("Unexpected recording");
Console.WriteLine("PASS consent, missing properties, duplicate damage components, aliases and logout");
Console.WriteLine(file);

public class Proxy:DispatchProxy
{
    internal object? handler;
    Dictionary<string,object> fields=new();
    public static T Mock<T>(params (string name,object value)[] items) where T:class{
        var v=Create<T,Proxy>();
        ((Proxy)(object)v).fields=items.ToDictionary(x=>x.name,x=>x.value);
        return v;
    }
    protected override object? Invoke(MethodInfo? m,object?[]? args){
        if(m!.Name=="AddHandler")handler=args![0];
        if(fields.TryGetValue(m.Name,out var value))return value is Func<ulong,int> examine?examine((ulong)args![0]!):value is Func<ulong,Task<IEntity>> lookup?lookup((ulong)args![0]!):value;
        if(m.ReturnType.IsInterface && m.ReturnType.Name.StartsWith("IEventRegistrar"))
            return Create(m.ReturnType,typeof(Proxy));
        if(m.ReturnType.IsValueType && m.ReturnType!=typeof(void))return Activator.CreateInstance(m.ReturnType);
        return null;
    }
}
