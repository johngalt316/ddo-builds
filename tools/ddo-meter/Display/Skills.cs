using System.Reflection;

namespace DdoMeter;

// Keys are DDO definition IDs. Image IDs are from the All fields export.
// FX IDs are a separate namespace and must not be used as action IDs.
internal record Skill(string Name,uint ImageId,string? Asset,params uint[] Definitions);
internal static class Skills
{
    public static readonly Skill[] Catalog=[
        new("Two-handed melee",1090549805,"Attack",1879070391,1879070393,1879070395,1879070401,1879070404,1879070415,1879070419),
        new("Whirlwind Attack",1090519418,"WhirlwindAttack",1879048376,1879089062),
        new("Melee + Hate",1090767013,"RavHate",1879289238),
        new("Trip",1090550073,"Trip",1879063010,1879109803),
        new("Sunder",1090545143,"Sunder",1879061772),
        new("Intimidate",1090524870,"Intimidate",1879048426),
        new("Haste Boost",1090772762,"KenseiHasteBoost",1879063848),
        new("Thraxata's Instinct",1090884324,"ThraxatasInstinct",1879289531),
        new("Velah's Fury",1090884322,"VelahsFury",1879289491),
        new("Might in Order",1090884325,null,1879289502),
        new("Fury",1090771435,null,1879173142),
        new("Moonlance",0,"MoonLance"), new("Ice Flowers",0,"IceFlowers"),
        new("Heal",0,"Heal")
    ];
    static readonly Dictionary<uint,Skill> byId=Catalog.SelectMany(s=>s.Definitions.Select(id=>(id,s))).ToDictionary(x=>x.id,x=>x.s);
    static readonly Dictionary<string,Skill> byName=Catalog.ToDictionary(x=>x.Name,StringComparer.OrdinalIgnoreCase);
    public static Skill? Find(uint id,string name)
    {
        if(id!=0 && byId.TryGetValue(id,out var skill)) return skill;
        return byName.GetValueOrDefault(name switch {
            "Attack" or "Melee"=>"Two-handed melee","Hate"=>"Melee + Hate",_=>name });
    }
}

#if !DH5
internal sealed class SkillArt(Func<uint,byte[]?>? load=null) : IDisposable
{
    readonly Dictionary<string,Bitmap?> cache=new();
    public static Bitmap? Asset(string name)
    {
        using var data=typeof(SkillArt).Assembly.GetManifestResourceStream("Art."+name+".png");
        if(data==null) return null;
        using var image=Image.FromStream(data);
        return new Bitmap(image);
    }
    public Bitmap? Get(Skill? skill)
    {
        if(skill==null) return null;
        if(cache.TryGetValue(skill.Name,out var hit)) return hit;
        Bitmap? art=null;
        try
        {
            if(skill.ImageId!=0 && load?.Invoke(skill.ImageId) is { Length:>0 } bytes)
            {
                using var stream=new MemoryStream(bytes);
                using var image=Image.FromStream(stream);
                art=new Bitmap(image);
            }
        }
        catch { /* Some hosts do not provide DAT images. Use the site icon. */ }
        return cache[skill.Name]=art ?? (skill.Asset==null ? null : Asset(skill.Asset));
    }
    public void Dispose() { foreach(var item in cache.Values) item?.Dispose(); cache.Clear(); }
}

#endif
internal record DamageLine(string Action,string Source,long Amount,int Drops,long Peak,uint Definition=0,int? Casts=null)
{
    public Skill? Skill=>Skills.Find(Definition,Action);
    public double? Dpc=>Casts is >0 ? Amount/(double)Casts.Value : null;
}

internal record Activity(long ElapsedMs,string Description,string Context="",string Icon="")
{
    public string Time
    {
        get
        {
            var t=TimeSpan.FromMilliseconds(ElapsedMs);
            return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds/100}";
        }
    }
}

internal static class LiveWindow
{
    internal static readonly int[] Presets=[5,10,15,30,60,120,300];
    internal static long MaxMs=>Presets[^1]*1000L;
    internal static string Label(int s)=>s<60?$"{s} sec":$"{s/60} min";
}

internal record MeterFrame(string Place,string Context,string ClassText,double Seconds,long Raw,long SelfGain,long TargetGain,
    DamageLine[] Rows,Activity[] Recent,string? CharacterName=null,Timeline? Chart=null)
{
    public long Total { get; }=Rows.Sum(x=>x.Amount);
    public double Dps=>Total/Math.Max(.001,Seconds);
}