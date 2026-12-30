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
ILocation Place(float x,float y,float z,uint raw=0x00010182)=>Proxy.Mock<ILocation>(("get_Position",(System.Numerics.Vector3?)new System.Numerics.Vector3(x,y,z)),
    ("get_LandblockRaw",raw),("get_LandblockX",(byte)0x82),("get_LandblockY",(byte)1),("get_Region",(byte)2),("get_CellId",(ushort)181));
var walked=new RunPath();
if(RunPath.Read(Place(1,2,3),90) is not {Block:0x80228201,Room:181,Heading:90f} || RunPath.Read(Place(1,2,3,uint.MaxValue))!=null ||
    RunPath.Read(Place(float.NaN,2,3))!=null || RunPath.Read(null)!=null)throw new Exception("Path location");
walked.Move(100,RunPath.Read(Place(0,0,0),0));
var arrived=walked.Since(1000);
arrived.Move(1000,RunPath.Read(Place(1,0,0),0));
for(int t=1200;t<2000;t+=200)arrived.Move(t,RunPath.Read(Place(1,0,0),359));
arrived.Move(2000,RunPath.Read(Place(2,0,0),359));
arrived.Move(5000,RunPath.Read(Place(9,0,0),0));
arrived.Death(new(1500,7,55,"Kobold",RunPath.Read(Place(4,5,6))!.Value));
arrived.Death(new(1600,7,55,"Kobold",RunPath.Read(Place(8,8,8))!.Value));
arrived.Death(new(9000,8,55,"Too late",RunPath.Read(Place(8,8,8))!.Value));
var pathJson=arrived.Save(123,"Quest",1200,4000,id=>id==7)!;
using(var track=JsonDocument.Parse(pathJson)){
    var steps=track.RootElement.GetProperty("steps").EnumerateArray().Select(x=>(x[0].GetInt64(),x[3].GetDouble())).ToArray();
    var fallen=track.RootElement.GetProperty("deaths").EnumerateArray().ToArray();
    if(!steps.SequenceEqual([(0L,1d),(600L,1d),(800L,2d)]) || fallen.Length!=1 || fallen[0].GetProperty("ms").GetInt32()!=300 ||
        fallen[0].GetProperty("x").GetDouble()!=4 || !fallen[0].GetProperty("damagedByYou").GetBoolean())
        throw new Exception("Path timing: "+System.Text.Encoding.UTF8.GetString(pathJson));
}
if(new RunPath().Save(1,"Quest",0,1,_=>false)!=null)throw new Exception("Empty path saved");
var pathFolder=Path.Combine(AppContext.BaseDirectory,"archive",Guid.NewGuid().ToString("N"));
var pathStore=new DdoMeter.CompletionStore(pathFolder);
pathStore.Write(entry with {Id=enriched.Id,Path=pathJson},enriched);
using(var zip=System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(pathFolder,"*.zip").Single())){
    string Entry(string name){using var r=new StreamReader(zip.GetEntry(name)!.Open());return r.ReadToEnd();}
    if(Entry("path.json")!=System.Text.Encoding.UTF8.GetString(pathJson) || Entry("run.json").Contains("path.v1") || Entry("info.json").Contains("Path"))
        throw new Exception("Path archive");
}
var pathLoaded=pathStore.Load(enriched.Id);
if((pathLoaded.Manifest()+string.Concat(pathLoaded.Parts.Select(System.Text.Encoding.UTF8.GetString))).Contains("path.v1"))throw new Exception("Named local path entered upload");
var routed=new PersonalRun{Start=1200,End=4000,Path=arrived};
routed.Targets[7]=new(55,"Kobold",50);
routed.Damage(new(1400,7,(uint)FX.OnDamage,1,.5f,0));routed.Flush(9000,true);
var routedZone=new DdoMeter.Zone(10,"Area",123,"Quest","Heroic R1",new(){{"Fighter",8}},8);
var routedSnap=routed.Snapshot(routedZone,"0.19.0","8200.0054.7019.4009",4900);
var routedText=string.Concat(routedSnap.Parts.Select(System.Text.Encoding.UTF8.GetString));
using(var trace=JsonDocument.Parse(routedText)){
    var routedRows=trace.RootElement.EnumerateArray().ToArray();
    var kinds=string.Join(",",routedRows.Select(x=>x.GetProperty("kind").GetString()));
    var death=routedRows.Single(x=>x.GetProperty("kind").GetString()=="death");
    if(!kinds.EndsWith("component,death,move,move") || !kinds.StartsWith("move,") || death.GetProperty("ms").GetInt32()!=300 || death.GetProperty("target").GetInt32()!=1 ||
        !routedRows.Select((x,i)=>x.GetProperty("seq").GetInt32()==i+1).All(x=>x) || routedText.Contains("Kobold") || routedRows[0].GetProperty("block").GetUInt32()!=0x80228201)
        throw new Exception("Path events: "+routedText);
}
if(new LocalReplay(routedSnap).Duration!=2800)throw new Exception("Replay with a path");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"path-run.json"),routedText);
Console.WriteLine("PASS player path, standing still, monster deaths, local archive and upload events without names");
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
foreach(var type in Enum.GetValues<DamageType>().Where(t=>t!=0))
    if(DamageKinds.Describe(1UL<<((int)type-1))!=type.ToString())throw new Exception("Damage type "+type);
if(DamageKinds.Element(1UL<<39)!="Rust" || DamageKinds.Element(1u|1u<<18)!="Slash" ||
   Plugin.AttackStyle("Weapon",CombatStyle.DualCrossbow)!="Ranged" || Plugin.AttackStyle("Ranged",CombatStyle.Thrown)!="Thrown" ||
   Plugin.AttackStyle("Melee",CombatStyle.Unarmed)!="Unarmed" || Plugin.AttackStyle("Melee",CombatStyle.Axe)!="Melee")throw new Exception("Damage type or attack style");
var swing=new PersonalRun{Strict=true};swing.Targets[1]=new(1,"Enemy",100000);
swing.Action(1000,"Dire Charge",9,true,false,1,DamageKinds.Physical,0,"Melee");
swing.Damage(new(2290,1,1,1|1u<<18,0,0,500));swing.Damage(new(2290,1,1,32,0,0,90));swing.Damage(new(2292,1,1,2,0,0,400));
swing.Flush(9000,true);
var claims=new PersonalRun{Strict=true};claims.Targets[1]=new(1,"Enemy",100000);
void Weapon(long at,long group){claims.Damage(new(at,1,0,1|1u<<18,0,0,100,0,group){Weapon=true});claims.Damage(new(at,1,0,32,0,0,10,0,group));}
void Melee(long at,uint variant=71)=>claims.Action(at,"Melee",70,false,false,1,DamageKinds.Physical,variant,"Melee");
Melee(1000);claims.Confirm(1405,1,71,"Melee",70,"Melee");Weapon(1400,1);        // confirmed, both elements
Melee(2000);Weapon(2400,2);                                                   // queue claim
claims.NextHit(3000,"Adrenaline",80);
claims.Action(3100,"Trip",90,true,false,1,DamageKinds.Physical,91,"Melee");claims.Confirm(3400,1,91,"Trip",90,"Melee");Weapon(3401,3);
Melee(4000);claims.Confirm(4400,1,71,"Melee",70,"Melee");Weapon(4400,4);        // Adrenaline takes the swing
Melee(5000);claims.Confirm(5400,1,71,"Melee",70,"Melee");Weapon(5400,5);        // and only one
claims.Action(6000,"Trip",90,true,false,1,DamageKinds.Physical,91,"Melee");claims.Confirm(6300,1,91,"Trip",90,"Melee");claims.NoDamage(6301,1,Outcome.Miss);
Melee(6400);Weapon(6800,6);                                                   // a miss does not take this hit
claims.NextHit(10000,"Adrenaline",80);Weapon(20000,7);                        // expired
claims.Flush(30000,true);
var got=string.Join(";",claims.Events.Select(e=>Breakdown.Key(e,0)));
if(Breakdown.MissRates(claims.Rolls)!="Melee miss 12.5% of 8" || claims.Rolls.Single(r=>r.Outcome==Outcome.Miss).Ability!="Trip" || got!="Melee;Melee;Melee (inferred);Melee (inferred);Trip;Trip;Adrenaline (inferred);Adrenaline (inferred);Melee;Melee;Melee (inferred);Melee (inferred);DoT / Additional Hits (Slash);DoT / Additional Hits (Fire)")throw new Exception("Claims: "+got);
Component Landed(long cast,ulong id,int amount)=>new(0,id,new(1,"Enemy",1000),1,amount,amount,"Whirlwind Attack",1,cast,0);
// First activation hits two targets twice, the second hits one. Unclaimed damage is left out.
var lives=new CombatRun{Strict=true};
foreach(var (id,name) in new[]{(1ul,"Kobold"),(2ul,"Kobold"),(3ul,"Kobold"),(4ul,"Ogre"),(5ul,"Rat")})lives.Target(id,new(1,name,1000));
lives.Death(5,19995);                                            // arrives before its first damage
foreach(var (at,id) in new[]{(10000L,1ul),(12000L,2ul),(12500L,1ul),(18000L,3ul),(15000L,4ul),(20000L,5ul)})lives.Damage(new(at,id,16,4,0,0,100));
lives.Death(1,14000);lives.Death(2,15000);lives.Death(3,20000);  // 4 + 3 + 2 seconds
lives.Flush(30000);
var full=lives.Alive(long.MinValue,30000);var recentLives=lives.Alive(19000,30000);
if(full["Kobold"]!=9 || full["Ogre"]!=15 || full["Rat"]!=1 || recentLives["Kobold"]!=1 || recentLives["Ogre"]!=11 || recentLives["Rat"]!=1 || lives.Alive(25000,30000).ContainsKey("Kobold") || lives.Events.Count!=6)
    throw new Exception("Time alive after first damage");
Console.WriteLine("PASS target DPS time: summed per monster, live window, survivors, early death and one second minimum");
if(Breakdown.Spread([Landed(1,1,100),Landed(1,2,100),Landed(1,1,100),Landed(1,2,100),Landed(2,1,200),Landed(0,3,999)],false) is not (1.5,200d) ||
   Breakdown.Spread([Landed(0,1,50)],false)!=null)throw new Exception("Target spread");
var graze=new PersonalRun{Strict=true};graze.Targets[1]=new(1,"Enemy",100000);graze.Targets[2]=new(2,"Second",100000);
graze.Action(1000,"Melee",70,false,false,1,DamageKinds.Physical,71,"Melee");
graze.Confirm(1400,1,71,"Melee",70,"Melee");graze.Confirm(1410,0,71,"Melee",70,"Melee");  // one swing, two scripts
graze.Damage(new(1401,1,0,1,0,0,5,1,1){Weapon=true,Outcome=Outcome.Graze});
graze.Damage(new(1402,2,0,1,0,0,50,1,2){Weapon=true});graze.Damage(new(1403,1,0,1,0,0,60,1,3){Weapon=true});
graze.Confirm(3000,0,71,"Melee",70,"Melee");graze.NoDamage(3010,1,Outcome.Dodge);graze.NoDamage(3010,99,Outcome.Dodge);  // unknown or player target
graze.Flush(9000,true);
if(string.Join(";",graze.Events.Select(e=>e.Label))!="Melee;Melee;DoT / Additional Hits (Slash)" || Breakdown.MissRates(graze.Rolls)!="Melee miss 0.0%, graze 25.0%, dodge 25.0% of 4" ||
   Plugin.Result(0x110080,1)!=Outcome.Graze || Plugin.Result(0x20000000,0)!=Outcome.Dodge || Plugin.Result(0x20,0)!=Outcome.Miss || Plugin.Result(0x18200,300)!=Outcome.Hit)
    throw new Exception("Outcomes: "+string.Join(";",graze.Events.Select(e=>e.Label))+" "+Breakdown.MissRates(graze.Rolls));
Console.WriteLine("PASS confirmed hits, whole-message claims, Adrenaline, misses and expiry");
if(!swing.Events.Select(e=>Breakdown.Key(e,0)).SequenceEqual(new[]{"Dire Charge (inferred)","DoT / Additional Hits (Fire)","DoT / Additional Hits (Pierce)"}))throw new Exception("Multi-element attack");
Console.WriteLine("PASS all SDK damage types, weapon styles and a multi-element attack");
Plugin.TestFolder=Path.Combine(AppContext.BaseDirectory,"home",Guid.NewGuid().ToString("N"));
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
var strict=new PersonalRun{Strict=true};
strict.Targets[1]=new(123,"Enemy",100000);
strict.Targets[2]=new(124,"Second",100000);
strict.Action(900,"Haste Boost",1879063848);
strict.Action(1000,"Moonlance",1,true,false,1,128);
strict.Action(1100,"Resurrection",2,true,false,0,0);
strict.Damage(new(1500,1,1,8,0,0,400));      // wrong element
strict.Damage(new(1700,1,1,128,0,0,38475));  // next Cold hit
strict.Damage(new(1703,1,1,128,0,0,16151));  // additional
strict.Damage(new(1702,1,1,65536,0,0,339));  // arrives late
strict.Damage(new(3700,1,1,128,0,0,5000));   // DoT
strict.Action(5000,"Ice Flowers",3,true,false,1,130);
strict.Damage(new(5300,1,1,128,0,0,900));
strict.Damage(new(5300,1,1,2,0,0,800));
strict.Damage(new(5301,2,1,128,0,0,700));
strict.Damage(new(5302,2,1,128,0,0,600));
strict.Action(8000,"Melee",4,false,false,1,7,0,"Melee");
strict.Damage(new(8100,1,1,1,0,0,50));
strict.Damage(new(8101,1,1,32,0,0,60));
strict.Flush(20000,true);
if(!strict.Events.Select(e=>Breakdown.Key(e,0)).SequenceEqual(new[]{"DoT / Additional Hits (Acid)","Moonlance (inferred)","DoT / Additional Hits (Poison)",
    "DoT / Additional Hits (Cold)","DoT / Additional Hits (Cold)","Ice Flowers (inferred)","Ice Flowers (inferred)","Ice Flowers (inferred)",
    "DoT / Additional Hits (Cold)","Melee (inferred)","DoT / Additional Hits (Fire)"}) || strict.Events.Sum(e=>e.Raw)!=63475)
    throw new Exception("Strict attribution: "+string.Join(", ",strict.Events.Select(e=>Breakdown.Key(e,0))));
Console.WriteLine("PASS next matching hit is inferred, other hits stay by element, buffs never claim");
var merged=new DamageMerge();
int Scale(ulong id)=>1000;
merged.Script(new(1000,1,16,4,.1f,.2f));
merged.Script(new(1002,1,18,4,.1f,.2f));     // same hit, second callback
merged.Exact(998,1,4,100);
merged.Exact(1001,1,4,250);                  // skipped by the scripts
merged.Engage(8);merged.Exact(1001,8,1,40,5);merged.Exact(1001,8,32,9,5);  // no scripts, one attack
merged.Exact(1001,7,4,999);                  // never confirmed as the player's target
merged.Exact(1001,1,1UL<<36,80);               // Ki is not hit points
merged.Exact(1001,1,1u<<22,70);              // healing form
merged.Script(new(1200,1,16,32,.101f,.9f));merged.Exact(1212,1,32,22,6);       // reduced: 101 before, 22 lost
merged.Script(new(1200,1,16,64,.004f,.9f));merged.Exact(1212,1,64,0,6);        // fully absorbed
merged.Script(new(1500,1,18,8,.05f,0));      // no combat result
var early=merged.Take(1010,Scale);
var rest=merged.Take(5000,Scale);
if(early.Count!=1 || early[0].Amount!=100 || !rest.Select(h=>(h.Amount,h.Flags)).OrderBy(h=>h.Item2).SequenceEqual(new[]{(40,1u),(250,4u),(0,8u),(9,32u),(22,32u)}) || merged.Take(9000,Scale).Count!=0)
    throw new Exception("Damage merge mismatch");
Console.WriteLine("PASS paired damage counts once, skipped hits are added, unconfirmed targets and healing are ignored");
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
    foreach(var (did,expected) in new[]{(1879274457u,128u),(1879274448u,128u),(1879149827u,130u),(1879274875u,132u),(1879269742u,65544u),(1879142568u,8u),
        (1879144121u,64u),(1879102455u,0u),(1879289635u,0u),(1879267670u,0u),(1879063848u,0u),(1879099437u,0u)})
        if(plugin.Elements(did)!=expected)throw new Exception($"Elements {did}: {plugin.Elements(did)}");
    foreach(var (did,name,style) in new[]{
        (1879274720u,"The Sword Sings","Melee"),(1879274721u,"The Pluck of a String","Ranged"),(1879274718u,"Blade of Discord","Melee"),(1879274719u,"Arrow of Discord","Ranged"),
        (1879269236u,"Quick Cutter","Melee"),(1879255185u,"Boulder's Might","Melee"),(1879263926u,"Fast and Furious","Melee"),(1879263918u,"","Melee"),
        (1879268323u,"Drifting Lotus","Melee"),(1879268208u,"Dire Charge","Melee"),(1879268148u,"Dire Shot","Ranged"),(1879268168u,"Legendary Rally","Melee"),
        (1879263738u,"","Melee"),(1879263767u,"","Ranged"),(1879269077u,"Pin","Ranged"),(1879269081u,"Hunt's End","Ranged"),(1879273089u,"Celestial Mandate","Melee"),
        (1879109803u,"Trip","Melee"),(1879061772u,"Sunder","Melee"),(1879109772u,"","Melee"),(1879089062u,"Whirlwind Attack","Melee"),(1879252102u,"Take 'em Down","Ranged"),
        (1879158058u,"Boulder Toss","Thrown"),(1879206508u,"Shield Rush","Weapon"),(1879310388u,"Engine Strike","Weapon"),(1879093981u,"Falling Star Strike","Weapon")})
        if(plugin.Attack(did) is not {Basic:false} a || a.Style!=style || name!="" && a.Name!=name)throw new Exception($"Attack {did}: {plugin.Attack(did)}");
    foreach(var did in new[]{1879283682u,1879048426u,1879146613u,1879263646u,1879268157u,1879274457u,1879260646u,1879212035u,1879159497u,1879093985u,1879268311u,1879063848u,1879156471u})
        if(plugin.Attack(did)!=null)throw new Exception($"Not an attack {did}: {plugin.Attack(did)}");
    if(plugin.Attack(1879070401u) is not {Basic:true} || plugin.Attack(1879070421u) is not {Basic:true,Style:"Ranged"})throw new Exception("Basic attacks");
    if(plugin.NamedOr(1879070421,1879274721)?.Name!="The Pluck of a String" || plugin.NamedOr(1879070393,1879274720)?.Name!="The Sword Sings" ||
        plugin.NamedOr(1879070421,1879070391) is not {Basic:true} || plugin.NamedOr(1879070393,1879070391) is not {Basic:true} ||
        plugin.NamedOr(1879070393,1879289238) is {Basic:false} || plugin.NamedOr(1879252102,1879070391)?.Name!="Take 'em Down")
        throw new Exception("Ordinary shots and swings must take a named parent");
    //SCAN
    Console.WriteLine("PASS destiny, class and basic attacks classified; boosts, shouts, spells and breath weapons are not");
    Console.WriteLine("PASS spell elements come from damage effects, with none for buffs, control or healing");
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
((Proxy)actor).Set("get_HitPoints_Current",87);
plugin.ClientFrameStep();
((Proxy)actor).Set("get_HitPoints_Current",-23);
await emit(new((uint)FX.OnDamage,0,0,9,null!));
await emit(new((uint)FX.OnDamage,0,123456789,9,null!));
IProperty Value(int n)=>Proxy.Mock<IProperty>(("get_PropertyId",(uint)P.DamageValue),("get_Value",n));
var attacker=Proxy.Mock<IInt64Property>(("get_PropertyId",(uint)P.Combat_AttackerIID),("get_Int64Value",123456789L));
var foreign=Proxy.Mock<IInt64Property>(("get_PropertyId",(uint)P.Damage_Originator),("get_Int64Value",987654321L));
await emit(new((uint)FX.OnDamage,0,123456789,9,Proxy.Mock<IPropertyCollection>(("get_Properties",new IProperty[]{foreign,attacker}))));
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
if(soloEvents.Any(x=>x.GetProperty("kind").GetString()!.StartsWith("otherScript")))throw new Exception("Unattributed scripts must be opt-in");
var everything=Path.Combine(path,"everything");
plugin.SoloHp=false;
plugin.AllScripts=true;
plugin.Start(everything);
await emit(new(123456,0,0,9,null!));
await emit(new((uint)FX.OnDamage,0,123456789,9,Proxy.Mock<IPropertyCollection>(("get_Properties",new IProperty[]{foreign,attacker,text}))));
await ((Func<ScriptEventArgs,Task>)((Proxy)stop).handler!)(new(123456,0,0,9,null!));
await emit(new((uint)FX.OnDamage,0,0,9,damageFields));
plugin.Stop("manual");
plugin.AllScripts=false;
var everythingText=File.ReadAllText(Directory.GetFiles(everything).Single());
var allRows=everythingText.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(x=>JsonDocument.Parse(x).RootElement).ToArray();
JsonElement[] Rows(string kind)=>allRows.Where(x=>x.GetProperty("kind").GetString()==kind).Select(x=>x.GetProperty("data")).ToArray();
var extras=Rows("otherScript");
if(extras.Length!=2 || extras[0].GetProperty("FxId").GetInt32()!=123456 || extras[0].GetProperty("source").GetString()!="unknown" ||
    !extras[1].GetProperty("attacker").GetString()!.StartsWith("other-") || Rows("otherScriptEnd").Length!=1 ||
    Rows("script").Single().GetProperty("attacker").GetString()!="self" ||
    Rows("delivery").Single().GetProperty("unattributed").GetInt32()!=3 || Rows("delivery").Single().GetProperty("damage").GetInt32()!=1 ||
    everythingText.Contains("987654321") || everythingText.Contains("123456789") || everythingText.Contains("private text"))
    throw new Exception("Unattributed capture mismatch");
Console.WriteLine("PASS opt-in unattributed scripts stay separate and anonymous");
if(Rows("combatFeed").Length!=0)throw new Exception("Combat results must be opt-in");
FakeFeed.Add(1304,16,FakeFeed.Result(111,123456789,9,9));
var results=Path.Combine(path,"results");
plugin.CombatResults=true;
plugin.FeedTypes=()=>[typeof(FakeFeed),typeof(FakeRow),typeof(Proxy)];
plugin.Start(results);
await Task.Delay(300);
FakeFeed.Add(1304,16,FakeFeed.Result(4242,123456789,9,9));
FakeFeed.Add(1455,103,System.Text.Encoding.ASCII.GetBytes("private chat"));
FakeFeed.Add(1304,16,[1,2,3]);
await Task.Delay(300);
FakeFeed.Add(1304,16,FakeFeed.Result(777,123456789,9,9,2));
plugin.Stop("manual");
var resultText=File.ReadAllText(Directory.GetFiles(results).Single());
allRows=resultText.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(x=>JsonDocument.Parse(x).RootElement).ToArray();
var combat=Rows("combatResult");
JsonElement Part(int row,int part)=>combat[row].GetProperty("results")[part];
if(combat.Length!=2 || Part(0,0).GetProperty("values")[1].GetInt32()!=4242 || Part(0,0).GetProperty("defender").GetString()!="self" || Part(0,0).GetProperty("type").GetInt32()!=128 ||
    Rows("combatUnread").Length!=1 || Part(1,0).GetProperty("values")[1].GetInt32()!=777 || Part(1,1).GetProperty("values")[1].GetInt32()!=778 ||
    !Rows("combatFeed").Single().GetProperty("available").GetBoolean() || Rows("delivery").Single().GetProperty("combatResults").GetInt32()!=3 ||
    Rows("delivery").Single().GetProperty("errors").GetInt32()!=0 || resultText.Contains("private") || resultText.Contains("123456789"))
    throw new Exception("Combat result capture mismatch");
var absent=Path.Combine(path,"absent");
plugin.FeedTypes=()=>[typeof(Proxy)];
plugin.Start(absent);
await Task.Delay(100);
plugin.Stop("manual");
plugin.CombatResults=false;
if(!File.ReadAllText(Directory.GetFiles(absent).Single()).Contains("\"available\":false"))throw new Exception("Missing feed must be reported");
Console.WriteLine("PASS combat results are opt-in, filtered, anonymous and optional");
var vitals=File.ReadAllLines(Directory.GetFiles(solo).Single()).Select(x=>JsonDocument.Parse(x).RootElement)
    .Single(x=>x.GetProperty("kind").GetString()=="vitals").GetProperty("data");
if(vitals.GetProperty("hp").GetInt32()!=-23 || vitals.GetProperty("actor").GetString()=="self")throw new Exception("Solo HP mismatch");
plugin.Dispose();
var file=Directory.GetFiles(path).Single();
var rows=File.ReadAllLines(file).Select(x=>JsonDocument.Parse(x).RootElement).ToArray();
JsonElement[] Kind(string kind)=>rows.Where(x=>x.GetProperty("kind").GetString()==kind).Select(x=>x.GetProperty("data")).ToArray();
var scripts=Kind("script");
var audit=Kind("delivery").Single().GetProperty("ownership");
if(audit.GetProperty("OnDamage.unknown").GetInt32()!=1 || audit.GetProperty("OnDamage.other").GetInt32()!=1 ||
    audit.GetProperty("OnDamage.accepted").GetInt32()!=2 || File.ReadAllText(file).Contains("987654321") ||
    !Kind("damageFilter").Any(x=>x.GetProperty("attackerSelf").GetBoolean() && x.GetProperty("scriptSelf").GetBoolean()) ||
    !Kind("targetHp").Any(x=>x.GetProperty("hp").GetInt32()==87 && x.GetProperty("reason").GetString()=="poll"))
    throw new Exception("Independent health or anonymous ownership audit mismatch");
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

// Same shape as the host's recent-message list.
// Older runs move out of AppData once, with their settings, and nothing is replaced.
var moving=Directory.CreateTempSubdirectory("runs");
try{
    string was=Path.Combine(moving.FullName,"old"),goes=Path.Combine(moving.FullName,"new");
    Directory.CreateDirectory(was);Directory.CreateDirectory(goes);
    foreach(var (oldName,oldText) in new[]{("a.zip","1"),("b.zip","old"),("auto-save.txt","enabled"),("retention-days.txt","60"),("other.json","x")})File.WriteAllText(Path.Combine(was,oldName),oldText);
    File.WriteAllText(Path.Combine(goes,"b.zip"),"new");
    var moved=new DdoMeter.CompletionStore(goes);moved.MoveFrom(was);moved.MoveFrom(was);moved.MoveFrom(Path.Combine(moving.FullName,"none"));moved.LoadRetention();
    if(!moved.Enabled || moved.Days!=60 || File.ReadAllText(Path.Combine(goes,"a.zip"))!="1" || File.ReadAllText(Path.Combine(goes,"b.zip"))!="new" ||
       string.Join(",",Directory.GetFiles(was).Select(Path.GetFileName).Order())!="b.zip,other.json" || moved.Warning!=null)throw new Exception("Moving runs");
}finally{moving.Delete(true);}
if(Plugin.LibraryFor(@"C:\Users\A\Documents",@"C:\Users\A",@"C:\Users\A\OneDrive")!=@"C:\Users\A\Documents\Unbalanced" ||
   Plugin.LibraryFor(@"C:\Users\A\OneDrive\Documents",@"C:\Users\A",@"C:\Users\A\OneDrive")!=@"C:\Users\A\Unbalanced" ||
   Plugin.LibraryFor(@"D:\Docs",@"C:\Users\A",null)!=@"D:\Docs\Unbalanced")throw new Exception("Library folder");
Console.WriteLine("PASS older runs move safely and maps stay out of OneDrive");
// The map builder is a separate program. Check what the page shows for each line it prints.
var mapJob=new MapJob();
if(mapJob.Read("map\t4\t673\tThe Pit") || mapJob.Status!="5 of 673 · The Pit" || mapJob.Progress is <=0 or >=.01f ||
   mapJob.Read("map\t0\t1\tThe Pit") || mapJob.Status!="Building The Pit…" || mapJob.Read("unknown") ||
   !mapJob.Read("done\t2\t3\t1\t0\t2500000000") || !mapJob.Status.StartsWith("2 maps built, 3 already up to date, 1 outdoor not supported. Folder size 2") ||
   !mapJob.Read("error\tDisk full") || mapJob.Status!="Disk full")throw new Exception("Map progress");
var gameRoot=Directory.CreateTempSubdirectory("maps");
try{
    var client=Path.Combine(gameRoot.FullName,"x64","dndclient64.exe");Directory.CreateDirectory(Path.GetDirectoryName(client)!);
    if(MapJob.GameFolder(client)==gameRoot.FullName)throw new Exception("Game folder without files");
    File.WriteAllText(Path.Combine(gameRoot.FullName,"client_gamelogic.dat"),"");
    if(MapJob.GameFolder(client)!=gameRoot.FullName)throw new Exception("Game folder");
    mapJob.Start(Path.Combine(gameRoot.FullName,"missing.exe"),"","x","y",0);
    if(mapJob.Running || !mapJob.Status.Contains("missing"))throw new Exception("Missing map builder");
    // A program that prints nothing useful and ends must not leave the page waiting.
    mapJob.Start(Path.Combine(Environment.SystemDirectory,"where.exe"),"nothing-here",gameRoot.FullName,"y",0);
    for(int i=0;i<100 && mapJob.Running;i++)await Task.Delay(50);
    if(mapJob.Running || !mapJob.Status.Contains("stopped early"))throw new Exception("Map builder exit");
    mapJob.Start(Path.Combine(Environment.SystemDirectory,"ping.exe"),"127.0.0.1","-n","20",0);
    mapJob.Stop();
    if(mapJob.Running || !mapJob.Status.StartsWith("Canceled"))throw new Exception("Map cancel");
    await Task.Delay(300);
    if(!mapJob.Status.StartsWith("Canceled"))throw new Exception("Canceled status replaced");
}finally{gameRoot.Delete(true);}
Console.WriteLine("PASS map builder progress, missing program, early exit and cancel");
public sealed class FakeRow{public long Sequence;public DateTime Time;public ushort System,Message;public bool Handled;public string? Reason;public byte[]? Data;}
public static class FakeFeed
{
    static readonly List<FakeRow> rows=new();
    public static void Add(ushort system,ushort message,byte[] data){lock(rows)rows.Add(new(){Sequence=rows.Count,Time=DateTime.UtcNow,System=system,Message=message,Data=data});}
    public static void Copy(List<FakeRow> output){output.Clear();lock(rows)output.AddRange(rows);}
    public static byte[] Result(uint damage,ulong first,ulong second,ulong third,int count=1){
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write((byte)(count+1));for(int i=0;i<=count;i++)w.Write(100u+(uint)i);
        w.Write(0x10000000u);w.Write((ushort)114);w.Write((uint)count);for(int i=1;i<=count;i++)w.Write(100u+(uint)i);
        for(int i=0;i<count;i++){w.Write(0x10000000u);w.Write((ushort)1743);foreach(var v in new uint[]{1,damage+(uint)i,2,3,4})w.Write(v);w.Write(128UL);w.Write(first);}
        w.Write(third);return stream.ToArray();
    }
}

public class Proxy:DispatchProxy
{
    internal object? handler;
    Dictionary<string,object> fields=new();
    internal void Set(string name,object value)=>fields[name]=value;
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
