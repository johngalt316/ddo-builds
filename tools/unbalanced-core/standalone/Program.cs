using System.IO.Compression;
using System.Text.Json;
using DdoMeter;
using Unbalanced;

// No game, SDK, credentials, network or player names are required.
if(args.Length==0){
    var run=new CombatRun {Start=2000};
    Simulate(run);
    var rows=run.Events.ToArray();
    if(rows.Length!=12 || rows.Sum(x=>x.Loss)!=491 || rows.Sum(x=>x.Raw)!=747 ||
       rows.Where(x=>x.Kind=="Fire").Sum(x=>x.Raw)!=81 || rows.Select(x=>x.Cast).Distinct().Count()!=4)
        throw new InvalidDataException("Unexpected three-target result.");
    Report(rows,4176,2000);
    return;
}
using var names=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"combat-names.en.json")));
var abilities=names.RootElement.GetProperty("abilities");
string? Ability(uint id)=>abilities.TryGetProperty(id.ToString(),out var name)?name.GetString():null;
foreach(var path in args){
    using var zip=ZipFile.OpenRead(path);
    if(zip.GetEntry("run.json") is not {Length: >0 and <=1048576} entry)
        throw new InvalidDataException("Invalid recording metadata.");
    using var stream=entry.Open();
    using var metadata=JsonDocument.Parse(stream);
    var root=metadata.RootElement;
    var json=root.GetProperty("Json").GetString()!;
    var parts=TraceParts.Read(zip,root.GetProperty("Id").GetGuid(),json);
    var recording=new CombatReplay(json,parts,null,Ability,null);
    var rows=recording.At(recording.Duration,0).Rows;
    using var manifest=JsonDocument.Parse(json);
    var expected=manifest.RootElement.GetProperty("summary").GetProperty("self").GetInt64();
    if(rows.Sum(x=>(long)x.Loss)!=expected)
        throw new InvalidDataException("Personal damage differs from the saved summary.");
    Report(rows,recording.Duration);
}

static void Simulate(ICombatSink sink){
    foreach(var (id,max) in new[]{(18UL,158),(16UL,167),(17UL,166)})
        sink.Target(id,new(1879296729,"Sea lion",max));
    using var fixture=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"sea-lions.json")));
    foreach(var e in fixture.RootElement.EnumerateArray()){
        int ms=e.GetProperty("time").GetInt32();
        if(ms is 2282 or 3581 or 5182 or 6175)sink.Action(ms-300,"Two-handed melee",1879070391);
        var current=e.GetProperty("current");
        sink.Damage(new(ms,e.GetProperty("id").GetUInt64(),e.GetProperty("fx").GetUInt32(),
            e.GetProperty("flags").GetUInt32(),e.GetProperty("fraction").GetSingle(),
            current.ValueKind==JsonValueKind.Number?current.GetSingle():0));
    }
    sink.Death(16,3582);sink.Death(18,3588);sink.Death(17,6176);
    sink.Flush(7500,true);
}

static void Report(Component[] rows,int duration,long start=0){
    var seconds=Math.Max(.001,duration/1000d);
    var history=new DamageHistory();
    foreach(var row in rows)history.Add(row.Time-start,"Self",row.Action,row.Loss);
    var chart=history.Snapshot(seconds,true);
    var total=rows.Sum(x=>(long)x.Loss);
    if(chart.Series.Sum(x=>x.Amounts.Sum())!=total)throw new InvalidDataException("Timeline mismatch.");
    Console.WriteLine($"{rows.Length} components, {total} effective, {rows.Sum(x=>(long)x.Raw)} raw, {total/seconds:F1} DPS");
    foreach(var row in Breakdown.Rows(rows,0,false,new BarColors()))
        Console.WriteLine($"  {row.Name}: {row.Amount} ({row.Casts} casts)");
}
