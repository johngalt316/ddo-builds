using DdoMeter;
using System.Xml.Linq;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Properties;
using VoK.Sdk.Enums;
using System.Reflection;
using System.Text.Json;

void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
var capture=new UploadSegment(true){MaxHp=5000};
capture.FirstAction();
capture.Signal(999999,"Self",123,0,456,"Whirlwind Attack");
capture.Add(new Drop(100,350,new Attack("Self","Whirlwind Attack"),0,123,456,5000),999999);
capture.Gain(20,50);
capture.TargetDied();
var upload=capture.Snapshot(new Zone(1,"PrivateZone",0,null,"Unknown",new(){{"Dragon Lord",8}},8){CharacterName="PrivateCharacter"},"0.12.1",GameVersion.Normalize("8200.0054.7019.4009 dnd_live"));
var uploadHeader=JsonDocument.Parse(upload.Json).RootElement;
Check(uploadHeader.GetProperty("header").GetProperty("gameBuild").GetString()=="8200.0054.7019.4009"
    && GameVersion.Normalize("unknown")==null && GameVersion.Normalize("1.2.3.4.5")==null,"preserve DDO client build and omit malformed versions");
var uploadReplay=JsonDocument.Parse(upload.Parts.Single()).RootElement;
Check(uploadHeader.GetProperty("summary").GetProperty("self").GetInt32()==350 && uploadReplay.GetArrayLength()==4
    && uploadReplay[2].GetProperty("target").GetInt32()==1 && uploadReplay[2].GetProperty("after").GetInt32()==4650
    && !upload.Json.Contains("Private") && !uploadReplay.ToString().Contains("999999"),"summary and replay share one anonymized capture");
Check(!RunUpload.ValidSite("https://ddo-builds-staging.test.workers.dev.example.org"),"reject invalid staging URL");
var capTrace=new Trace(Stub.Of<IDdoGameDataProvider>(),1,2,0);
capTrace.ObserveCap(1,1,1631,1823);
capTrace.ObserveCap(2,1,1900,1823);
capTrace.ObserveCap(3,1,1900,1823);
capTrace.ObserveCap(4,1,1823,1823);
Check(capTrace.Events.Count==1,"above-cap readings preserved once as diagnostics");
var healing=new Instance(0);
healing.SampleGain(0,true,1,300,500);
healing.SampleGain(0,false,2,50,500);
healing.SampleGain(100,true,1,450,500);
healing.SampleGain(200,false,2,90,500);
healing.SampleGain(300,false,3,400,500);
healing.SampleGain(400,true,1,-10,500);
healing.SampleGain(500,true,1,500,500);
Check(healing.Gains(500,true)==(150,40) && healing.Gains(10100,true)==(0,40) &&
    healing.Gains(11000,false)==(150,40) && healing.Total.Loss==0,"HP gains exclude target changes and resurrection");
var m = new Meter();
m.Sample(0, 500, 500);
m.Sample(10, 400, 500);
m.Sample(200, 400, 500);
m.Sample(900, 450, 500);
m.Sample(2000, 350, 500);
Check(m.Current is {Dps:100, Loss:200, Drops:2}, "heals and duplicate notifications");
for (int i = 3; i <= 10; i++) m.Sample(i*1000,350,500);
Check(m.Current == null && m.History.Single().Seconds == 2, "idle excludes timeout");
m.Sample(10100, 200, 500);
m.Sample(10200, -50, 500);
Check(m.History[0] is {Dps:350, Drops:2}, "overkill and one-second minimum");
m.Sample(11000,500,500);
m.Sample(14000,200,500);
m.Sample(14001,150,300);
m.Sample(14002,null,300);
m.Sample(14003,100,300);
Check(m.Current == null, "gaps, scale changes and missing HP");
for (int i=0;i<24;i++) { m.Sample(15000+i*2,100,100); m.Sample(15001+i*2,0,100); }
Check(m.History.Count == 20, "bounded history");

var t = new Trace(Stub.Of<IDdoGameDataProvider>(), 1234567, 7654321, 100);
IProperty Field(DdoProperty id, object value) => Stub.Of<IProperty>(
    ("PropertyId",(uint)id), ("Value", value));
var attackProps=new[]{Field(DdoProperty.Combat_Player_m_nAttackID,43),
    Field(DdoProperty.Action_Agent_m_didCurrentAction,12345u),
    Field(DdoProperty.Feat_Barbarian_Hate_Agent_m_ttCooldownTimer,22L)};
var attackEntity=Stub.Of<IEntity>(("InstanceId",1UL),("InstanceProperties",Stub.Of<IPropertyCollection>(
    ("Properties",attackProps.ToDictionary(p=>p.PropertyId)))));
var attackProbe=new Trace(Stub.Of<IDdoGameDataProvider>(("GetEntity",attackEntity)),1,2,0);
attackProbe.AttackSample(10,"melee",2);
var sampleJson=JsonSerializer.Serialize(attackProbe.Events);
Check(sampleJson.Contains("AttackID") && sampleJson.Contains("CooldownTimer") && attackProbe.Names().ContainsKey(12345u),
    "probe exposes player attack state and follows action definitions");
Check(MeleeModifier.Matches(1879289238,268439419) && !MeleeModifier.Matches(1879070391,268439419) &&
    !MeleeModifier.Matches(1879289238,268447503),"Hate requires both the parent action and a normal swing");
var values = new[]{ Field(DdoProperty.DamageValue,55), Field(DdoProperty.Name,"private"),
    Field(DdoProperty.ScriptParam_SpellDID,345u), Field(DdoProperty.DamageFlags,3u) };
var props = Stub.Of<IPropertyCollection>(("Properties",values.ToDictionary(p=>p.PropertyId)));
var probeTrace=new Trace(Stub.Of<IDdoGameDataProvider>(),1,2,0);
var directOnly=Stub.Of<IPropertyCollection>();
((Stub)directOnly).Call=(method,args)=>method.Name switch {
    "get_Properties"=>new Dictionary<uint,IProperty>(),
    "GetProperty" when (uint)args![0]! ==(uint)DdoProperty.DamageValue=>values[0],
    "GetUInt32PropertyValue" when (uint)args![0]! ==(uint)DdoProperty.DamageValue=>55u,
    "GetFloatPropertyValue" when (uint)args![0]! ==(uint)DdoProperty.DamageFlags=>throw new InvalidOperationException(),
    _=>null
};
foreach(var payload in new IPropertyCollection?[]{null,Stub.Of<IPropertyCollection>(),directOnly,props})
    probeTrace.Script(22,new ScriptEventArgs(268438957,268439419,1,2,payload!));
var probes=JsonSerializer.SerializeToElement(probeTrace.Events).EnumerateArray()
    .Select(x=>x.GetProperty("data").GetProperty("damageProbe")).ToArray();
Check(probes.Select(p=>p.GetProperty("state").GetString()).SequenceEqual(new[]{"no_collection","no_dictionary","empty","populated"}),
    "Damage probe separates absent collections, maps and populated callbacks");
var directCheck=probes[2].GetProperty("checks").GetProperty("DamageValue");
Check(directCheck.GetProperty("direct").GetProperty("number").GetInt32()==55 &&
    directCheck.GetProperty("unsigned").GetInt32()==55 && probes[2].GetProperty("errors").GetArrayLength()==1 &&
    !probes[3].ToString().Contains("private"),"Damage probe sees direct-only fields without exposing names or losing getter errors");
var e = new ScriptEventArgs(1,2,1234567,7654321,props);
for(int i=0;i<500;i++) t.Script(110,e);
var json = JsonSerializer.Serialize(t.Events);
Check(t.Events.Count==500 && json.Contains("self") && json.Contains("target") &&
    json.Contains("DamageValue") && json.Contains("55") && t.Names().ContainsKey(345), "script bursts and spell ID");
Check(!json.Contains("private") && !json.Contains("1234567") && !json.Contains("7654321"),"omit raw names and ids");
t.Script(120,new ScriptEventArgs(1,2,3,4,props));
Check(t.Events.Count==500,"unrelated scripts");
for(int i=0;i<11000;i++) t.Add(120,"hp",new { hp=1 });
Check(t.Events.Count==10000 && t.Truncated,"trace limit");
var probe = new Trace(Stub.Of<IDdoGameDataProvider>(),1234567,7654321,0);
var magic=Stub.Of<IEnumProperty>(("PropertyId",(uint)DdoProperty.Magic_Damage_Type),
    ("UInt32Value",1u),("EnumString","Fire"),("Value","formatted"));
var decodedTrace=new Trace(Stub.Of<IDdoGameDataProvider>(),1,2,0);
decodedTrace.Snapshot(0,1,new Dictionary<uint,IProperty>{{magic.PropertyId,magic}});
var decodedJson=JsonSerializer.Serialize(decodedTrace.Events);
Check(decodedJson.Contains("\"decoded\":\"Fire\"") && decodedJson.Contains("\"value\":1") &&
    !decodedJson.Contains("formatted"),"prefer typed SDK enum values to generic display strings");
probe.Snapshot(0,7654321,null);
probe.Snapshot(1,7654321,props.Properties);
probe.Snapshot(2,7654321,props.Properties);
probe.Snapshot(3,1234567,props.Properties);
probe.Snapshot(4,999,props.Properties);
probe.Script(5,e,true);
var diagnostic = JsonSerializer.Serialize(probe.Events);
Check(probe.Events.Count==4 && diagnostic.Contains("scriptEnd") && diagnostic.Contains("entityState")
    && diagnostic.Contains("DamageValue") && !diagnostic.Contains("private") && !diagnostic.Contains("7654321"),
    "bounded actor diagnostics, duplicate suppression and separate stop events");

const string melee = "Combat_OnHit_Agent__Melee";
var test = new Meter();
test.Sample(0,500,500);
test.Script(10,"Self",melee,268439419);
test.Script(40,"Other",melee,0);
test.Sample(200,400,500);
test.Script(240,"Self",melee,0);
test.Sample(800,300,500);
test.Script(850,"Self",melee,0);
test.Sample(900,350,500);
test.Sample(1000,300,500);
Check(test.Current!.Rows.Keys.All(x=>x.Source=="Unknown") && test.Current.Loss==250,
    "overlapping signals, expired hits and heals never credited to self");
test.Script(1100,"Other","Combat_OnHit_Agent__Ranged",0);
test.Sample(1350,200,500);
Check(test.Current.Rows[new("Other","Ranged")].Loss==100, "distinct source and action");
Check(test.Current.Rows.Values.Sum(x=>x.Loss)==test.Current.Loss, "breakdown conserves observed loss");

var run = new Instance(0);
run.Add(new Drop(500,251,new Attack("Self","Melee")));
run.Add(new Drop(700,27,new Attack("Self","Melee")));
Check(run.Rolling(10499).Dps==27.8 && run.Rolling(10500).Loss==27 && run.Rolling(10700).Loss==0,
    "live window expires each observation at ten seconds");
Check(run.Total.Loss==278 && run.Total.Drops==2,"instance retains expired live samples");
Check(ZoneReader.Difficulty(11,1)=="Heroic R1" && ZoneReader.Difficulty(12,1)=="Epic R1"
    && ZoneReader.Difficulty(null,null)=="Unknown" && ZoneReader.Difficulty(11,0).Contains("unknown"),
    "separate tiers and unknown difficulty");
var quest=Zone.Empty with { QuestId=5, AreaId=10 };
Check(!quest.Different(quest with { AreaId=11 }) && quest.Different(quest with { QuestId=6 }),
    "retain same quest through area changes");

var linked=Stub.Of<IPropertyCollection>(("Properties",new []{Field(DdoProperty.Effect_ActionDID,123u)}
    .ToDictionary(x=>x.PropertyId)),("GetProperty",Stub.Of<IStringProperty>(("StringValue","Test effect"))));
var lookup=new Trace(Stub.Of<IDdoGameDataProvider>(("GetWeenieProperties",linked)),1,2,0);
lookup.Express(1,Stub.Of<IEffectExpress>(("EffectDid",1879289531)));
var definitions=lookup.Names();
Check(definitions.Count==2 && definitions[123]=="Test effect" && definitions.ContainsKey(1879289531) &&
    lookup.DefinitionFields.Count==2 && lookup.Errors==0, "resolve linked effect definitions once, even through cycles");
using(var fallback=new SkillArt(id=>throw new InvalidOperationException("SDK not loaded")))
{
    foreach(var skill in Skills.Catalog.Where(s=>s.Asset!=null))
        Check(fallback.Get(skill) is {Width:>0},$"site icon available offline for {skill.Name}");
    Check(Skills.Find(1879289238,"")?.ImageId==1090767013 && Skills.Find(0,"Hate")==Skills.Find(1879289238,"") &&
        Skills.Find(0,"Unmatched")==null,"Hate icon alias and no invented art for unknown actions");
}
var imageDefinition=Stub.Of<IPropertyCollection>(("Properties",new[]{Field(DdoProperty.Action_Action_m_didIcon,1090767013u)}
    .ToDictionary(p=>p.PropertyId)));
var iconTrace=new Trace(Stub.Of<IDdoGameDataProvider>(("GetWeenieProperties",imageDefinition)),1,2,0);
iconTrace.Hotbar(0,Stub.Of<IHotbarSlot>(("ReferenceDid",1879289238u)));
iconTrace.Names();
Check(iconTrace.IconIds[1879289238]==1090767013,"export image ids from ability definitions");
var plugin=new Plugin();
Check(plugin.Name.StartsWith("Unbalanced") && plugin.Author=="Kemton" &&
    plugin.PluginId==Guid.Parse("268b61d9-e40d-43cb-b434-738bf7df2b58"),"Unbalanced by Kemton preserves the registered plugin identity");
Check(plugin.Version.ToString()==typeof(Plugin).Assembly.GetName().Version!.ToString(3),"UI, host and export share build version");
var captured = new Dictionary<string,Delegate>();
var registrars = typeof(IDdoEventProvider).GetProperties().Select(property=>{
    var registrar=DispatchProxy.Create(property.PropertyType,typeof(Stub));
    ((Stub)registrar).Call=(method,parameters)=>{
        if(method.Name!="AddHandler") throw new InvalidOperationException(method.Name);
        captured[property.Name]=(Delegate)parameters![0]!;
        return null;
    };
    return (property.Name,registrar);
}).ToArray();
var hostEvents=Stub.Of<IDdoEventProvider>(registrars);
var dummy=Stub.Of<IEntity>(("InstanceId",7654321UL),("Name","Test dummy"),("HitPoints_Current",4733),("HitPoints_Max",5000));
var host=Stub.Of<IDdoGameDataProvider>(("EventProvider",hostEvents),("GetCurrentCharacterId",1234567UL),
    ("GetSelectedObject",dummy),("GetSelectedObjectId",7654321UL),("GetEntity",dummy));
plugin.Initialize(host,"");
var toolbarIcon=(Bitmap)plugin.GetPluginUI().ToolbarImage;
Check(toolbarIcon.Size==new Size(36,36) && toolbarIcon.HorizontalResolution==96 &&
    toolbarIcon.VerticalResolution==96,"Dungeon Helper receives a 36 px toolbar icon at 96 DPI");
Check(toolbarIcon.GetPixel(0,0).A<32 && toolbarIcon.GetPixel(35,35).A<32 &&
    toolbarIcon.GetPixel(0,18).A>200 && toolbarIcon.GetPixel(35,18).A>200 &&
    toolbarIcon.GetPixel(18,0).A>200 && toolbarIcon.GetPixel(18,35).A>200,
    "toolbar icon preserves rounded corners and fills the slot on all sides");
using(var panel=(Form)plugin.GetPluginUI().UserInterfaceForm)
{
    var dashboard=(Dashboard)panel;
    Check(panel.FormBorderStyle==FormBorderStyle.None && !panel.ControlBox &&
        !panel.MinimizeBox && !panel.MaximizeBox && !panel.ShowInTaskbar && !panel.ShowIcon,
        "embedded meter has no Windows title bar or window controls");
    using var standalone=new Dashboard("preview",plugin.View,_=>"",()=>"",simulated:true);
    Check(standalone.ControlBox && standalone.MinimizeBox && standalone.MaximizeBox &&
        standalone.FormBorderStyle==FormBorderStyle.Sizable,"standalone simulator retains its window controls");
    foreach (var index in new[]{0,1,2,0,1})
    {
        dashboard.SelectPage(index);
        Check(dashboard.Page==index && dashboard.Board.Height>=300,$"initial layout for page {index}");
    }
}
plugin.Tick();
// Exercise the plugin's real registered callbacks with a simulated target.
var probeRoot=Path.Combine(AppContext.BaseDirectory,"probe-fixtures");
((Stub)dummy).Set("InstanceProperties",props);
var journalPath=plugin.StartProbe(probeRoot);
Check(plugin.Probing && !plugin.HasTrace,"local probe is isolated from diagnostics export");
bool conflict=false;
try {plugin.StartTrace(true);} catch(InvalidOperationException) { conflict=true; }
Check(conflict,"all-fields recording cannot be mixed into a probe");
plugin.MarkProbe();
((Func<IHotbarSlot,Task>)captured["OnHotbarUsage"])(Stub.Of<IHotbarSlot>(("ReferenceDid",1879289238u))).GetAwaiter().GetResult();
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(new ScriptEventArgs(268438957,268439419,1234567,7654321,props)).GetAwaiter().GetResult();
((Stub)dummy).Set("HitPoints_Current",4455);
((Stub)dummy).Set("InstanceProperties",Stub.Of<IPropertyCollection>(("Properties",
    new[]{Field(DdoProperty.DamageValue,278)}.ToDictionary(p=>p.PropertyId))));
((Func<ulong,Task>)captured["OnObjectUpdate"])(7654321).GetAwaiter().GetResult();
plugin.Tick();
Check(SpinWait.SpinUntil(()=>{
    using var liveReader=new StreamReader(new FileStream(journalPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));
    return liveReader.ReadToEnd().Contains("4455");
},3000),"probe is readable before it is stopped");
plugin.EndProbe();
var probeText=File.ReadAllText(journalPath);
var probeRows=File.ReadLines(journalPath).Select(line=>JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
Check(!plugin.Probing && probeRows[0].GetProperty("kind").GetString()=="start" &&
    probeRows[^1].GetProperty("kind").GetString()=="end" &&
    probeRows.Select((row,i)=>row.GetProperty("seq").GetInt32()==i+1).All(x=>x) &&
    probeRows.Zip(probeRows.Skip(1),(a,b)=>a.GetProperty("us").GetInt64()<=b.GetProperty("us").GetInt64()).All(x=>x),
    "ordered, finalized probe journal");
Check(probeText.Contains("damageProbe") && probeText.Contains("\"before\":55,\"after\":278") &&
    probeText.Contains("\"kind\":\"mark\"") && probeText.Contains("\"kind\":\"hotbar\"") &&
    probeText.Contains("\"after\":null") && !probeText.Contains("Test dummy") && !probeText.Contains("private") &&
    !probeText.Contains("7654321") && !probeText.Contains("1234567"),"probe captures deltas and excludes names, free text and raw actor IDs");
Check(plugin.View(false).Total==278,"probe does not double-count measured damage");
using(var timed=new ProbeJournal(probeRoot,"0.14.0",null,false,durationMs:120)) {
    Check(SpinWait.SpinUntil(()=>{
        using var reader=new StreamReader(new FileStream(timed.FilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));
        return reader.ReadToEnd().Contains("timeout");
    },2500),"probe automatically closes without UI ticks");
}
using(var tiny=new ProbeJournal(probeRoot,"0.14.0",null,false,2048)) {
    tiny.Write("test",new {value=new string('x',3000)});
    tiny.Stop("manual");
    Check(tiny.Full && File.ReadAllText(tiny.FilePath).Contains("size_limit"),"probe marks a size-limited journal incomplete");
}
((Stub)dummy).Set("InstanceProperties",null!);
((Stub)dummy).Set("HitPoints_Current",4733);
plugin.ClearAllData();
plugin.Tick();
plugin.StartTrace();
var overheadId=(uint)VoK.Sdk.Ddo.Enums.FX.Action_Text_Agent__DisplayOverheadCombatText;
foreach(var (handler,first,secondId) in new[]{("OnRunScript",overheadId,0u),("OnStopScript",1u,overheadId),("OnRunScript",1u,2u)})
    ((Func<ScriptEventArgs,Task>)captured[handler])(new ScriptEventArgs(first,secondId,333,444,null!)).GetAwaiter().GetResult();
var meleeSignal=new ScriptEventArgs((uint)VoK.Sdk.Ddo.Enums.FX.Combat_OnHit_Agent__Melee,268439419,1234567,7654321,null!);
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(meleeSignal).GetAwaiter().GetResult();
((Stub)dummy).Set("HitPoints_Current",4455);
((Func<ulong,Task>)captured["OnObjectUpdate"])(7654321).GetAwaiter().GetResult();
plugin.Tick();
Check(plugin.View(true).Rows.Single().Action.Contains("Two-handed melee") &&
    plugin.View(false).Total==278,"plugin SDK callback through live and instance totals");
var pathForExport=Path.Combine(AppContext.BaseDirectory,"mock-export.json");
var healedEntity=Stub.Of<IEntity>(("InstanceId",1234567UL),("HitPoints_Current",100),("HitPoints_Max",500));
((Stub)host).Set("GetEntity",healedEntity);
plugin.Poll(1234567);
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(new ScriptEventArgs(268441930,0,0,1234567,null!)).GetAwaiter().GetResult();
((Stub)healedEntity).Set("HitPoints_Current",320);
plugin.Poll(1234567);
((Stub)host).Set("GetEntity",dummy);
plugin.Save(pathForExport);
using(var exported=JsonDocument.Parse(File.ReadAllText(pathForExport))){
    var root=exported.RootElement;
    var delivery=root.GetProperty("scriptDelivery");
    Check(delivery.GetProperty("starts").GetInt32()==4 && delivery.GetProperty("stops").GetInt32()==1 &&
        delivery.GetProperty("overheadPrimary").GetInt32()==1 && delivery.GetProperty("overheadSecondary").GetInt32()==1 &&
        delivery.GetProperty("overheadSaved").GetInt32()==2 && delivery.GetProperty("filtered").GetInt32()==1,
        "SDK dispatch preserves both overhead ID positions for unrelated actors and counts filtered scripts");
    var gain=root.GetProperty("events").EnumerateArray().Single(x=>x.GetProperty("kind").GetString()=="hpGain").GetProperty("data");
    Check(gain.GetProperty("before").GetInt32()==100 && gain.GetProperty("max").GetInt32()==500 &&
        !gain.GetProperty("reachedCap").GetBoolean(),"record pre-heal HP and maximum");
    var restored=root.GetProperty("instances")[0].GetProperty("hpGains");
    Check(restored.GetProperty("self").GetInt32()==220 && restored.GetProperty("healSpellSignals").GetInt32()==1 &&
        plugin.View(true).SelfGain==220,"self healing signal and HP gain exported separately");
    Check(root.GetProperty("meterVersion").GetString()==plugin.Version.ToString() &&
        root.GetProperty("traceOnly").GetProperty("observedLoss").GetInt32()==278 &&
        root.GetProperty("events").EnumerateArray().Count(x=>x.GetProperty("kind").GetString()=="hp")==1,
        "export records the running version and a single observed drop");
}
var wideProps=Enumerable.Range(1,60).Select(x=>Field((DdoProperty)(9000000+x),x)).ToList();
wideProps.Add(Stub.Of<IArrayProperty>(("PropertyId",9000100u),("Properties",new IProperty[]{
    Field(DdoProperty.DamageValue,6789),Field(DdoProperty.DamageValue,111)})));
wideProps.Add(Stub.Of<IStringProperty>(("PropertyId",9000101u),("StringValue","combat sample")));
var wideSet=Stub.Of<IPropertyCollection>(("Properties",wideProps.ToDictionary(p=>p.PropertyId)));
plugin.StartTrace(true);
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(new ScriptEventArgs(1,2,3,4,wideSet)).GetAwaiter().GetResult();
var fieldsPath=Path.Combine(AppContext.BaseDirectory,"mock-fields.json");
plugin.Save(fieldsPath);
using(var scanReport=JsonDocument.Parse(File.ReadAllText(fieldsPath))){
    var scan=scanReport.RootElement.GetProperty("fieldScan");
    var rows=scan.GetProperty("rows").EnumerateArray().ToArray();
    Check(rows.Length==64 && rows[^1].GetProperty("value").GetString()=="combat sample" &&
        rows[59].GetProperty("value").GetString()=="60" && rows[61].GetProperty("value").GetString()=="6789" &&
        rows[62].GetProperty("value").GetString()=="111" && !scan.GetProperty("limited").GetBoolean(),
        "wide scan handles unrelated callbacks, unknown IDs, nested repeats and text past 48 fields");
}
var changes=new FieldScan(0);
changes.Capture(1,"self",wideProps);
changes.Capture(2,"self",wideProps);
wideProps[0]=Field((DdoProperty)9000001,777);
wideProps.RemoveAt(60);
changes.Capture(3,"self",wideProps);
Check(changes.Count==68 && JsonSerializer.Serialize(changes.Report()).Contains("removed"),
    "field baseline suppresses duplicates and records nested removals and value changes");
((Func<Task>)captured["OnLogout"])().GetAwaiter().GetResult();
Check(plugin.View(true).Rows.Length==0 && plugin.View(false).Rows.Length==0,"logout resets the captured run");
plugin.Terminate();
var automatic=new Plugin();
((Stub)host).Set("GetSelectedObjectId",0UL);
automatic.Initialize(host,"");
automatic.Tick();
automatic.StartTrace();
Check(automatic.HasTrace,"start recording immediately without a target");
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(meleeSignal).GetAwaiter().GetResult();
Check(automatic.View(true).Recent.Any(x=>x.Description=="Melee signal") && automatic.View(true).Rows.Length==0,
    "unselected attack is visible even before HP loss");
((Stub)dummy).Set("HitPoints_Current",4300);
((Func<ulong,Task>)captured["OnObjectUpdate"])(7654321).GetAwaiter().GetResult();
Check(automatic.View(true).Rows.Single().Action.Contains("Two-handed melee") &&
    automatic.View(false).Total==155,"track attack target without manual selection");
automatic.Save(pathForExport);
using(var autoExport=JsonDocument.Parse(File.ReadAllText(pathForExport)))
    Check(autoExport.RootElement.GetProperty("traceOnly").GetProperty("observedLoss").GetInt32()==155 &&
        autoExport.RootElement.GetProperty("events").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="script"),
        "untargeted trace contains the triggering attack and its HP change");
automatic.Terminate();
var caster=new Plugin();
caster.Initialize(host,"");
caster.Tick();
caster.StartTrace();
((Func<IHotbarSlot,Task>)captured["OnHotbarUsage"])(Stub.Of<IHotbarSlot>(("ReferenceDid",789u))).GetAwaiter().GetResult();
var spell=new ScriptEventArgs((uint)VoK.Sdk.Ddo.Enums.FX.Combat_OnHit_Agent__FireSpell,0,1234567,7654321,props);
((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(spell).GetAwaiter().GetResult();
((Stub)dummy).Set("HitPoints_Current",4200);
caster.Tick();
var replacement=Stub.Of<IEntity>(("InstanceId",100UL),("Name","Second"),("HitPoints_Current",800),("HitPoints_Max",1000));
((Stub)host).Set("GetSelectedObjectId",100UL);
((Stub)host).Set("GetSelectedObject",replacement);
((Stub)host).Set("GetEntity",replacement);
caster.Tick();
((Stub)replacement).Set("HitPoints_Current",750);
caster.Tick();
caster.Save(pathForExport);
using(var cast=JsonDocument.Parse(File.ReadAllText(pathForExport)))
{
    var root=cast.RootElement;
    var stream=root.GetProperty("events").EnumerateArray().ToArray();
    Check(stream.Any(x=>x.GetProperty("kind").GetString()=="hotbar") &&
        stream.Any(x=>x.GetProperty("kind").GetString()=="script" && x.GetProperty("data").GetProperty("fx").GetString()!.EndsWith("FireSpell")) &&
        root.GetProperty("abilities").TryGetProperty("789",out _),"capture hotbar and spell before manual selection");
    Check(root.GetProperty("traceOnly").GetProperty("observedLoss").GetInt32()==150,
        "switching spell targets does not invent a cross-target HP decrease");
}
caster.Terminate();
((Stub)dummy).Set("HitPoints_Current",4300);
var windows=new Instance(0);
var abilityKey=new Attack("Self","Whirlwind Attack");
windows.Add(new Drop(10,100,abilityKey,Cast:1),1);
windows.Add(new Drop(20,200,abilityKey,Cast:1),2);
windows.Add(new Drop(20000,400,abilityKey,Cast:2),1);
Check(windows.Rolling(21000).Loss==400 && windows.Rolling(21000,seconds:30).Loss==700 &&
    windows.Rolling(21000,seconds:30).Rows[abilityKey].Casts==2 && windows.Rolling(21000,2,60).Rows[abilityKey].Casts==1 &&
    windows.Rolling(300020,seconds:300).Loss==400 && windows.Total.Loss==700,"Live window boundaries, cast grouping and retained instance");
var targetPlot=windows.Chart(21,2,false);
Check(targetPlot.Series.Single().Amounts.Sum()==200 && windows.Chart(21,null,true).Series.Single().Amounts.Sum()==700,
    "Timeline follows target focus and keeps overall damage");
var plotRun=new Instance(900);
for(int i=0;i<7;i++)
    plotRun.Add(new Drop(1900+i*1000,100+i,new Attack($"Source {i}","Trip")),1);
var earlyPlot=plotRun.Chart(7,null,false);
Check(earlyPlot.Count==7 && earlyPlot.Series.Length==4 && earlyPlot.Series[^1].Name=="Remaining" &&
    earlyPlot.Series.Sum(x=>x.Amounts.Sum())==plotRun.Total.Loss,"Timeline groups sources without losing damage");
plotRun.Add(new Drop(301900,300,new Attack("Self","Trip")),2);
var latePlot=plotRun.Chart(301,null,true);
var tripLine=latePlot.Series.Single();
Check(latePlot.Count<=96 && latePlot.Step==4 && tripLine.Amounts.Sum()==plotRun.Total.Loss &&
    latePlot.Rate(tripLine,latePlot.Count-1)==300 && tripLine.Amounts[10]==0,
    "Timeline retains early damage, downtime and partial final interval");
var testFolder=Path.Combine(probeRoot,Guid.NewGuid().ToString("N"));
var multi=new Plugin{Completions=new CompletionStore(testFolder)};
var parentField=Field(DdoProperty.Action_Agent_m_didCurrentParentAction,MeleeModifier.Hate);
var fighter=Stub.Of<IEntity>(("InstanceId",1234567UL),("InstanceProperties",Stub.Of<IPropertyCollection>(
    ("Properties",new[]{parentField}.ToDictionary(x=>x.PropertyId)))));
var second=Stub.Of<IEntity>(("InstanceId",56UL),("HitPoints_Current",1000),("HitPoints_Max",1000),("Name","Other dummy"));
((Stub)host).Call=(method,parameters)=>method.Name switch {
    "get_EventProvider"=>hostEvents,
    "GetCurrentCharacterId"=>1234567UL,
    "GetSelectedObjectId"=>7654321UL,
    "GetSelectedObject"=>dummy,
    "GetEntity"=>(ulong)parameters![0]! ==56 ? second : (ulong)parameters![0]! ==1234567 ? fighter : dummy,
    _=>null
};
multi.Initialize(host,"");
multi.Tick();
multi.StartTrace();
void Emit(uint fx,uint link,ulong id) =>
    ((Func<ScriptEventArgs,Task>)captured["OnRunScript"])(new ScriptEventArgs(fx,link,1234567,id,null!)).GetAwaiter().GetResult();
Emit(268441517,0,1234567);
Emit(268447503,268441517,1234567);
Emit(268438957,268447503,7654321);
Emit(268438957,268447503,56);
((Stub)dummy).Set("HitPoints_Current",4150);
((Stub)second).Set("HitPoints_Current",800);
multi.Tick();
multi.Tick();
Check(multi.View(true).Total==350 && multi.View(false).Rows.Single().Action.Contains("Whirlwind Attack"),
    "Whirlwind on two targets counts each independent decrease once");
Check(multi.View(true).Rows.Single().Dpc==350 && multi.View(false).Rows.Single().Casts==1,
    "Whirlwind counts one cast across two targets");
multi.Save(pathForExport);
using(var multiple=JsonDocument.Parse(File.ReadAllText(pathForExport))){
    var targets=multiple.RootElement.GetProperty("instances")[0].GetProperty("targets");
    Check(targets.GetArrayLength()==2 && targets[0].GetProperty("hpLoss").GetInt32()==150 &&
        targets[1].GetProperty("hpLoss").GetInt32()==200, "separate per-target exports");
}
multi.ClearAllData();
Check(multi.View(true).Total==0 && multi.View(false).Total==0,"Clear both meter views");
multi.Save(pathForExport);
using(var cleared=JsonDocument.Parse(File.ReadAllText(pathForExport)))
    Check(cleared.RootElement.GetProperty("instances").GetArrayLength()==1 &&
        cleared.RootElement.GetProperty("fights").GetArrayLength()==0,"Clear previous instances and fights");
var splitZone=Zone.Empty with { CharacterName="Sample Name",Classes=new(){{"Rogue",2},{"Fighter",12},{"Monk",6}} };
Check(splitZone.ClassText=="Fighter 12 / Monk 6 / Rogue 2" && !JsonSerializer.Serialize(splitZone).Contains("Sample Name"),
    "Ordered class splits and display-only name");
multi.Tick();
Emit(268439419,268441756,1234567);
Emit(268438957,268439419,7654321);
Emit(268438957,268439419,56);
((Stub)dummy).Set("HitPoints_Current",3800);
((Stub)second).Set("HitPoints_Current",472);
multi.Tick();
Check(multi.View(true).Rows.Single().Definition==1879289238 &&
    multi.View(false).Rows.Single().Skill?.ImageId==1090767013,"observed Hate definition carried to both breakdowns");
Check(multi.View(false).Rows.Single().Action.Contains("Melee + Hate") && multi.View(true).Total==678,
    "live Hate attribution without tracing counts both targets once");
Check(multi.View(true).Rows.Single().Casts==1 && multi.View(false).Rows.Single().Dpc==678,
    "Hate counts one cast for a single enhanced swing across targets");
((Stub)parentField).Set("Value",1879070391u);
Emit(268438957,268439419,7654321);
((Stub)dummy).Set("HitPoints_Current",3647);
multi.Tick();
Check(multi.View(false).Rows.Length==2 && multi.View(false).Rows.Any(x=>x.Action=="Two-handed melee"),
    "next ordinary attack has no stale Hate");
var beforePause=multi.View(false);
multi.SetCapture(false);
Emit(268438957,268439419,7654321);
((Stub)dummy).Set("HitPoints_Current",3300);
multi.Tick();
Check(!multi.Capturing && multi.View(false).Total==beforePause.Total,"pause ignores damage");
multi.SetCapture(true);
Check(multi.View(false).Total==beforePause.Total,"resume without counting the paused interval");
Emit(268438957,268439419,7654321);
((Stub)dummy).Set("HitPoints_Current",3200);
multi.Tick();
Check(multi.Capturing && multi.View(false).Total==beforePause.Total+100,"capture resumes with fresh baseline");
var totalBeforeFocus=multi.View(false).Total;
multi.LockTarget();
var focusedTotal=multi.View(false).Total;
Check(multi.FocusState().Active && focusedTotal<totalBeforeFocus && multi.View(true).Total==focusedTotal,
    "Focus hides prior damage on other targets");
Emit(268438957,268439419,56);
Emit(268438957,268439419,7654321);
((Stub)second).Set("HitPoints_Current",100);
((Stub)dummy).Set("HitPoints_Current",3100);
multi.Tick();
Check(multi.View(false).Total==focusedTotal+100 && multi.View(true).Total==focusedTotal+100,
    "Focus filters multi-target attacks");
multi.Follow();
Check(multi.View(false).Total==totalBeforeFocus+100,"Unfocus preserves history but excludes off-target hits");
multi.LockTarget();
Check(multi.View(false).Seconds==0 && multi.View(false).Total==0,"new focus excludes earlier actions and idle time");
Emit(268438957,268439419,56);
Check(multi.View(false).Seconds==0,"off-target signal does not start the timer");
Emit(268441517,0,1234567);
Check(multi.View(false).Seconds>0 && multi.View(false).Total==0,"Whirlwind starts the clock before the first hit");
Emit(268437085,0,7654321);
var deathSeconds=multi.View(false).Seconds;
Thread.Sleep(35);
((Stub)dummy).Set("HitPoints_Current",-100);
multi.Tick();
Check(multi.View(false).Seconds==deathSeconds && multi.View(false).Total==3100,"death freezes focus time but includes late fatal HP");
multi.CountOverkill=true;
Check(multi.View(false,true).Total==3200 && multi.View(true).Total==3200 &&
    multi.View(false,true).Chart!.Series.Sum(x=>x.Amounts.Sum())==3200,"local overkill toggle updates totals, rolling and chart");
multi.Follow();
var savedCall=((Stub)host).Call!;
((Stub)host).Call=(method,parameters)=>method.Name=="GetSelectedObjectId"?0UL:savedCall(method,parameters);
Check(!multi.FocusState().Available,"Focus disabled when selection clears");
bool refused=false;
try{multi.LockTarget();}catch(InvalidOperationException){refused=true;}
Check(refused && !multi.FocusState().Active,"Invalid focus request rejected");
multi.Terminate();
long fakeNow=1000;
var targetRun=new UploadSegment(true,()=>fakeNow);
var place=new Zone(1,"Area",2,"Quest","Heroic R1",new(){{"Fighter",8}},8);
var loss=new Drop(4500,500,new Attack("Self","Melee"),175,0,0,500);
targetRun.Add(loss,2);
targetRun.Gain(10,20);
fakeNow=4000;
targetRun.FirstAction();
fakeNow=4200;
targetRun.FirstAction();
fakeNow=4500;
targetRun.TargetDied();
fakeNow=4700;
targetRun.Add(loss,2);
targetRun.Add(loss,2);
fakeNow=9000;
var snap=targetRun.Snapshot(place,"0.14.2",null);
var playback=new TracePlayback(snap);
Check(playback.Duration==500 && playback.Hits.Single().Ms==500 && playback.CountAt(499)==0 && playback.CountAt(500)==1,
    "first action through death includes windup, excludes idle and post-death time");
Check(playback.Hits[0].Raw==675 && playback.Hits[0].Total==500 &&
    JsonDocument.Parse(snap.Json).RootElement.GetProperty("summary").GetProperty("total").GetInt32()==500,
    "replay preserves overkill while upload totals stay effective");
var dungeon=new UploadSegment(false,()=>fakeNow);
dungeon.Add(loss,2);
fakeNow+=3000;
Check(dungeon.QuestComplete() && !dungeon.QuestComplete(),"quest completion is idempotent");
dungeon.Add(loss,2);
var savedDungeon=dungeon.Snapshot(place,"0.14.2",null);
Check(new TracePlayback(savedDungeon).Hits.Count==1 && savedDungeon.Json.Contains("\"endReason\":\"completed\""),
    "completed dungeon stays immutable");
var store=new CompletionStore(testFolder);
var when=DateTime.UtcNow;
var older=new Completion(snap.Id,when,"Target","Dummy",500,500);
var newer=new Completion(savedDungeon.Id,when.AddMinutes(1),"Instance","Quest",3000,500);
store.Remember(older,snap,false);
Check(!store.Enabled && store.List().Length==1 && new CompletionStore(testFolder).List().Length==0,
    "unchecked autosave keeps session history only");
store.Enabled=true;
store.Write(newer,savedDungeon);
store.Write(older,snap);
var reopened=new CompletionStore(testFolder);
Check(reopened.Enabled && reopened.List().SequenceEqual(new[]{newer,older}) &&
    reopened.Load(snap.Id).Parts.Single().SequenceEqual(snap.Parts.Single()) &&
    reopened.Load(savedDungeon.Id).Json==savedDungeon.Json,"saved instances and targets reopen newest first with intact payloads");
reopened.Enabled=false;

IPropertyCollection GearFields(params IProperty[] fields)=>Stub.Of<IPropertyCollection>(
    ("Properties",fields.ToDictionary(x=>x.PropertyId)));
IEntity GearItem(ulong id,string name,int slot,ulong owner=99)=>Stub.Of<IEntity>(("InstanceId",id),
    ("Name",name),("OwnerId",owner),("InstanceProperties",GearFields(Field(DdoProperty.Inventory_Slot,slot))));
const ulong weaponId=223209744910357937UL;
var equipped=Stub.Of<IEntity>(("InstanceId",99UL),("InstanceProperties",GearFields(
    Field(DdoProperty.Inventory_CachedSlot_Weapon1,weaponId))));
var weapon=GearItem(weaponId,"+1 Ember Repeating Light Crossbow",0);
var gearHost=Stub.Of<IDdoGameDataProvider>();
((Stub)gearHost).Call=(method,args)=>method.Name switch{
    "GetEntity"=>(ulong)args![0]! ==weaponId?weapon:null,
    "GetEntities"=>new[]{GearItem(11,"+1 Starter Breastplate",4),GearItem(12,"Foreign",2,34),
        GearItem(13,"Ring A",6),GearItem(14,"Ring B",6),GearItem(15,"Cosmetic",23),GearItem(16,"Custom ring",7)},
    _=>null};
var gearSnapshot=new CharacterSnapshot();
Equipment.Read(gearHost,equipped,gearSnapshot);
Check(gearSnapshot.Gear.Count==3 && gearSnapshot.Gear["Ring2"]=="Custom ring" &&
    gearSnapshot.Gear["MainHand"]==weapon.Name,"Equipped items only, exact 64-bit reference and ambiguous slot handling");
gearSnapshot.Values["Character_FighterLevel"]=8;
var gearDraft=BuildExport.Create(gearSnapshot);
Check(gearDraft.Descendants("MainHand").Single().Element("BaseDice")?.Element("Sides")?.Value=="8" &&
    gearDraft.Descendants("ArmorBonus").Single().Value=="5" && gearDraft.Descendants("Buff").Any(),
    "Equipped catalog weapon dice, armor and buffs in DDOBuild XML");
foreach (var path in args)
{
    using var report = JsonDocument.Parse(File.ReadAllText(path));
    var events = report.RootElement.GetProperty("events").EnumerateArray().ToArray();
    var healthTrace=new Trace(Stub.Of<IDdoGameDataProvider>(),1,2,0);
    if(path.EndsWith("152031-739.json"))
    {
        var snapshot=new CharacterSnapshot();
        var baseline=report.RootElement.GetProperty("fieldScan").GetProperty("rows").EnumerateArray()
            .Where(r=>r.GetProperty("scope").GetString()=="self.instance" && r.GetProperty("change").GetString()=="baseline").ToArray();
        foreach(var entry in baseline)
        {
            if(entry.GetProperty("path").GetString()!.Contains('/'))continue;
            var slot=entry.GetProperty("field").GetString() switch {
                "Combat_WeaponType_InMainHand"=>"MainHand","Combat_ArmorType_Equipped"=>"Armor",_=>null };
            if(slot!=null && entry.GetProperty("value").GetString()?.Split('(')[0].Trim() is {Length:>0} kind)
                snapshot.Notes.Add($"{slot} type observed: {kind}. Check exact item.");
            if(double.TryParse(entry.GetProperty("value").GetString(),System.Globalization.CultureInfo.InvariantCulture,out var value))
                snapshot.Values[entry.GetProperty("field").GetString()!]=value;
        }
        foreach(var group in baseline.Where(x=>x.GetProperty("field").GetString() is "FeatRespec_CharacterLevel" or "FeatRespec_Feat")
            .GroupBy(x=>x.GetProperty("path").GetString()!.Split('/')[1]))
        {
            var lvl=int.Parse(group.Single(x=>x.GetProperty("field").GetString()=="FeatRespec_CharacterLevel").GetProperty("value").GetString()!);
            foreach(var choice in group.Where(x=>x.GetProperty("field").GetString()=="FeatRespec_Feat"))
                snapshot.Choices.Add((lvl,uint.Parse(choice.GetProperty("value").GetString()!),null));
        }
        var draft=BuildExport.Create(snapshot);
        Check(draft.Descendants("LevelTraining").Elements("Class").Count(x=>x.Value=="Dragon Lord")==8,
            "Dragon Lord class levels");
        Check(draft.Descendants("SpecialFeats").Elements("TrainedFeat").Count()==189 &&
            draft.Descendants("Notes").Single().Value.Contains("174 total past lives"),
            "Past-life ranks and conflicting game total retained");
        Check(draft.Descendants("FeatName").Any(x=>x.Value=="Whirlwind Attack"),"Known feat exported");
        Check(draft.Descendants("Notes").Single().Value.Contains("11 AP mapped across 11 ranks"),
            "Ravager AP includes multi-point Hate");
        draft.Save(Path.Combine(AppContext.BaseDirectory,"DragonLord.DDOBuild"));
        foreach(var kind in draft.Descendants("SpecialFeats").Elements("TrainedFeat").GroupBy(x=>x.Element("Type")!.Value))
            Console.WriteLine($"Exported {kind.Key} {kind.Count()}");
        var icons=report.RootElement.GetProperty("fieldScan").GetProperty("rows").EnumerateArray()
            .Where(r=>r.GetProperty("scope").GetString()!.StartsWith("definition.") &&
                r.GetProperty("field").GetString() is "Action_Action_m_didIcon" or "Effect_Icon" or "Skill_Icon").ToArray();
        Check(icons.Length==20 && icons.All(r=>Skills.Find(uint.Parse(r.GetProperty("scope").GetString()!.Split('.')[1]),"")?.ImageId==
            uint.Parse(r.GetProperty("value").GetString()!)),"all 19 recorded definitions match their traced icon IDs");
        var hateHits=new List<long>();
        var hitContext=new AttackContext();
        var whirlCasts=new List<long>();
        var hateCasts=new List<long>();
        uint link=0;
        foreach(var item in events)
        {
            var data=item.GetProperty("data");
            long ms=item.GetProperty("ms").GetInt64();
            if(item.GetProperty("kind").GetString()=="script")
            {
                string fxName=data.GetProperty("fx").GetString()!;
                uint secondaryId=data.GetProperty("SecondaryFxId").GetUInt32();
                if(data.GetProperty("source").GetString()=="self" && data.GetProperty("target").GetString()=="self")
                    hitContext.Observe(ms,fxName,secondaryId);
                if(fxName==melee)
                {
                    link=secondaryId;
                    var resolved=hitContext.Resolve(ms,link);
                    if(resolved=="Whirlwind Attack")whirlCasts.Add(hitContext.MatchedCast(ms,link,resolved));
                }
            }
            if(item.GetProperty("kind").GetString()!="attackSample" || data.GetProperty("reason").GetString()!=melee) continue;
            foreach(var prop in data.GetProperty("fields").EnumerateArray())
                if(prop.GetProperty("field").GetString()=="Action_Agent_m_didCurrentParentAction" &&
                    MeleeModifier.Matches(prop.GetProperty("value").GetUInt32(),link))
                {
                    hateHits.Add(ms);
                    hateCasts.Add(hitContext.MatchedCast(ms,link,MeleeModifier.Label));
                }
        }
        Check(!hateCasts.Contains(0) && hateCasts.Distinct().Count()==3,"Four Hate hit signals map to three casts");
        Check(whirlCasts.Count==17 && !whirlCasts.Contains(0) && whirlCasts.Distinct().Count()==4,
            "Seventeen Whirlwind hit signals map to four damaging casts");
        Check(hateHits.SequenceEqual(new long[]{4531,18672,25578,25578}),"Fighter trace isolates four Hate melee callbacks");
        continue;
    }
    var replay = new Meter();
    var context = new AttackContext();
    var actions = new List<string?>();
    var observed = new List<Drop>();
    replay.Observed+=observed.Add;
    var max = events.First(x=>x.GetProperty("kind").GetString()=="hp").GetProperty("data").GetProperty("max").GetInt32();
    int hp = 0;
    long tick = 0;
    foreach (var item in events)
    {
        var now = item.GetProperty("ms").GetInt64();
        while (tick + 100 < now) replay.Sample(tick+=100,hp,max);
        var data = item.GetProperty("data");
        switch (item.GetProperty("kind").GetString())
        {
            case "baseline": case "hp":
                if(item.GetProperty("kind").GetString()=="baseline") replay.Finish();
                if(data.GetProperty("hp").ValueKind==JsonValueKind.Null) { hp=0; break; }
                hp = data.GetProperty("hp").GetInt32();
                healthTrace.Health(now,hp,max,item.GetProperty("kind").GetString()=="baseline");
                replay.Sample(now,hp,max);
                break;
            case "script":
                var source=data.GetProperty("source").GetString()!;
                var dest=data.GetProperty("target").GetString()!;
                var fx=data.GetProperty("fx").GetString()!;
                var secondary=data.GetProperty("SecondaryFxId").GetUInt32();
                if(source=="self" && dest=="self") context.Observe(now,fx,secondary);
                var inferred=source=="self" && fx==melee ? context.Resolve(now,secondary) : null;
                if(source=="self" && fx==melee) actions.Add(inferred);
                if(dest=="target") replay.Script(now,source,fx,secondary,inferred);
                break;
        }
    }
    var fight = replay.Current ?? replay.History.First();
    Console.WriteLine(JsonSerializer.Serialize(fight.Summary));
    if(path.EndsWith("145431-231.json"))
    {
        Check(healthTrace.Events.Count==2 && fight.Loss==2574 && fight.RawHpDecrease==26836 &&
            observed.Single().BelowZero==24262 && JsonSerializer.SerializeToElement(healthTrace.Window()).GetProperty("rawHpDecrease").GetInt64()==26836,
            "Darklake caster replay preserves overkill and removes duplicate samples");
        continue;
    }
    if(path.EndsWith("150931-678.json"))
    {
        var window=JsonSerializer.SerializeToElement(healthTrace.Window());
        Check(actions.Count==75 && observed.Sum(o=>o.Amount)==7989 && window.GetProperty("drops").GetInt32()==43 &&
            !events.Any(x=>x.GetProperty("data").TryGetProperty("fx",out var f) && f.GetString()!.Contains("HateTrigger")),
            "Fighter 8 trace replays across selection changes without a Hate trigger");
        Console.WriteLine($"Whirlwind signals {actions.Count(a=>a=="Whirlwind Attack")}, Trip signals {actions.Count(a=>a=="Trip")}");
        continue;
    }
    var row = fight.Rows[new("self","Two-handed melee")];
    if (path.EndsWith("141517-182.json")) Check(row.Loss==945 && row.Drops==7,"seven real dummy swings");
    if (path.EndsWith("141623-165.json")) Check(row.Loss==251+27 && row.Drops==1,"one real swing, slash plus fire");
    if (path.EndsWith("144810-738.json"))
    {
        Check(actions.Count==70 && actions.Count(x=>x=="Whirlwind Attack")==17 &&
            actions.Count(x=>x=="Trip")==2,"four-target trace action chains");
        Check(observed.Count==25 && observed.Sum(d=>d.Amount)==4206,"tracked HP loss conserved across gaps");
        foreach(var group in observed.GroupBy(d=>d.Key.Action))
            Console.WriteLine($"{group.Key}: {group.Count()} drops, {group.Sum(d=>d.Amount)} HP");
    }
}

public class Stub : DispatchProxy
{
    public Func<MethodInfo,object?[]?,object?>? Call;
    public void Set(string key,object value)=>fields["get_"+key]=value;
    Dictionary<string,object> fields = new();
    public static T Of<T>(params (string key,object value)[] items) where T:class
    {
        var instance = Create<T,Stub>();
        ((Stub)(object)instance).fields = items.ToDictionary(x=>"get_"+x.key,x=>x.value);
        return instance;
    }
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        if(Call!=null) return Call(method!,args);
        if(fields.TryGetValue(method!.Name,out var value) || fields.TryGetValue("get_"+method.Name,out value)) return value;
        return method.ReturnType.IsValueType && method.ReturnType!=typeof(void)
            ? Activator.CreateInstance(method.ReturnType) : null;
    }
}
