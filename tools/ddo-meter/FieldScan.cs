using System.Globalization;
using VoK.Sdk;
using VoK.Sdk.Properties;
using P = VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

// Local discovery only. Each property path has a baseline and timestamped
// changes. Callbacks are independent observations even when values repeat.
internal sealed class FieldScan(long start)
{
    readonly Dictionary<string,Dictionary<string,string?>> previous=new();
    readonly Dictionary<uint,string> names=new();
    readonly List<object> rows=new();
    int errors, clipped, samples;
    long characters;
    public bool Limited { get; private set; }
    public int Count => rows.Count;
    public object Report()=>new { samples,errors,clipped,limited=Limited,rows };

    string? Read(IProperty p,string field)
    {
        if(field.Contains("IID",StringComparison.OrdinalIgnoreCase) ||
            field.Contains("Account",StringComparison.OrdinalIgnoreCase) ||
            field.Contains("Originator",StringComparison.OrdinalIgnoreCase) ||
            field.Contains("SourceEntity",StringComparison.OrdinalIgnoreCase) ||
            field.Contains("OwnerId",StringComparison.OrdinalIgnoreCase) ||
            p.Type?.Contains("InstanceID",StringComparison.OrdinalIgnoreCase)==true)
            return "[identifier]";
        object? v=p switch {
            IArrayProperty a=>a.Properties?.Count,
            IStringInfoProperty s=>$"{s.Table}/{s.Key} ({s.NumInsertions}) {s.Text}",
            IStringProperty s=>s.StringValue,
            IFloatProperty f=>f.FloatValue,
            IDoubleProperty d=>d.DoubleValue,
            IEnumProperty e=>$"{p.Value} ({e.EnumString})",
            IBitFieldProperty b=>$"{b.RawValue} ({string.Join(",",b.Values ?? [])})",
            IColorProperty c=>$"{c.Red},{c.Green},{c.Blue},{c.Alpha}",
            IVectorProperty vector=>vector.VectorValue,
            _=>Trace.Number(p) ?? p.Value
        };
        if(v is byte[] bytes) return $"[binary {bytes.Length} bytes]";
        var text=Convert.ToString(v,CultureInfo.InvariantCulture);
        if(text?.Length>2048) { clipped++; return text[..2048]; }
        return v==null ? null : text;
    }

    public void Capture(long now,string scope,IEnumerable<IProperty>? props,int? eventIndex=null)
    {
        if(Limited || props==null) return;
        samples++;
        var state=eventIndex==null ? new Dictionary<string,string?>() : null;
        var old=state==null ? null : previous.GetValueOrDefault(scope);
        void Emit(string path,string field,string? type,string? value,string change)
        {
            if(rows.Count>=100000 || characters>8000000) { Limited=true; return; }
            characters+=path.Length+field.Length+(value?.Length ?? 0);
            rows.Add(new { ms=now-start,scope,eventIndex,path,field,type,value,change });
        }
        void Visit(IEnumerable<IProperty> list,string prefix,int depth)
        {
            int index=0;
            foreach(var p in list)
            {
                if(Limited) break;
                if(p==null) continue;
                try
                {
                    var id=p.PropertyId;
                    if(!names.TryGetValue(id,out var name))
                        names[id]=name=Enum.GetName((P)id) ?? p.PropertyName ?? id.ToString();
                    var path=depth==0 && state!=null ? id.ToString() : $"{prefix}{index++}:{id}";
                    string? value;
                    try { value=Read(p,name); }
                    catch { errors++; value="[unreadable]"; }
                    if(state!=null) state[path]=value;
                    if(old==null || !old.TryGetValue(path,out var before) || before!=value)
                        Emit(path,name,p.Type,value,state==null?"event":old==null?"baseline":"changed");
                    if(p is IArrayProperty a && a.Properties!=null)
                    {
                        if(depth>=10) { clipped++; continue; }
                        Visit(a.Properties,path+"/",depth+1);
                    }
                }
                catch { errors++; }
            }
        }
        try
        {
            Visit(props,"",0);
            if(state==null || Limited) return;
            if(old!=null) foreach(var path in old.Keys)
                if(!state.ContainsKey(path))
                    Emit(path,names[uint.Parse(path.Split(':')[^1])],null,null,"removed");
            previous[scope]=state;
        }
        catch { errors++; }
    }

    public void Entity(long now,string actor,IEntity entity,bool instanceOnly=false)
    {
        if(Limited) return;
        var seen=new List<IPropertyCollection>();
        void ReadSet(string kind,Func<IPropertyCollection?> get)
        {
            try
            {
                var set=get();
                if(set==null || seen.Any(x=>ReferenceEquals(x,set))) return;
                seen.Add(set);
                Capture(now,actor+"."+kind,set.Properties?.Values);
            }
            catch { errors++; }
        }
        ReadSet("instance",()=>entity.InstanceProperties);
        if(instanceOnly) return;
        ReadSet("detail",()=>entity.DetailedProperties);
        ReadSet("combined",()=>entity.PropertyCollection);
        if(!previous.ContainsKey(actor+".definition")) ReadSet("definition",()=>entity.WeeniePropertyCollection);
    }
}
