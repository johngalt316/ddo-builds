using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P = VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

#if !DH5 || DEV
internal sealed partial class ProbeJournal
{
    string? zoneKey;
    public void Zone(Zone zone,string? gameBuild,bool focused)
    {
        var key=$"{zone.AreaId}/{zone.QuestId}/{zone.Difficulty}/{zone.Level}/{gameBuild}/{focused}";
        if(key==zoneKey)return;
        zoneKey=key;
        Write("zone",new {areaDid=zone.AreaId,questDid=zone.QuestId,difficulty=zone.Difficulty,level=zone.Level,gameBuild,focused});
    }
}

#endif
internal record Zone(uint AreaId, string? Area, uint QuestId, string? Quest,
    string Difficulty, Dictionary<string,int> Classes, int? Level)
{
    public string? World {get;init;}
    public bool IsExplorer {get;init;}
    public bool Peaceful {get;init;}
    public Zone ForTarget()=>Peaceful && QuestId==0?this with {Difficulty="Normal"}:this;
    public static Zone Empty => new(0,null,0,null,"Unknown",new(),null);
    public string Place => Quest ?? (QuestId>0 ? $"Quest {QuestId}" : Area ?? (AreaId>0 ? $"Area {AreaId}" : "Zone unknown"));
    [System.Text.Json.Serialization.JsonIgnore]
    public string? CharacterName { get; init; }
    public string ClassText => Classes.Count==0 ? "Class unknown" : string.Join(" / ",Classes
        .OrderByDescending(c=>c.Value).ThenBy(c=>c.Key,StringComparer.Ordinal)
        .Select(c=>$"{(c.Key=="FavoredSoul"?"Favored Soul":c.Key)} {c.Value}"));
    public bool Different(Zone other) => QuestId!=other.QuestId || (QuestId==0 && AreaId!=other.AreaId);
}

internal sealed class ZoneReader(IDdoGameDataProvider game)
{
    readonly Dictionary<uint,string> names = new();
    static readonly string[] classes = ["Fighter","Barbarian","Paladin","Ranger","Rogue","Cleric","Wizard",
        "Sorcerer","Bard","FavoredSoul","Monk","Druid","Artificer","Warlock","Alchemist"];
    static T? Read<T>(Func<T> get) { try { return get(); } catch { return default; } }
    internal string? Name(uint did,P preferred)
    {
        if (did==0) return null;
        if (names.TryGetValue(did,out var cached)) return cached;
        var def=Read(()=>game.GetWeenieProperties(did)) ?? Read(()=>game.PropertyMaster.GetPropertyCollection(did));
        if(def==null) return null;
        foreach(var key in new[]{preferred,P.Name})
        {
            var property=Read(()=>def.GetProperty((uint)key));
            var text=property switch {
                IStringInfoProperty s => Read(()=>s.GetText(game.PropertyMaster,null,def)) ?? Read(()=>s.Text),
                IStringProperty s => Read(()=>s.StringValue),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(text)) return names[did]=text;
        }
        return null;
    }

    public static string Difficulty(int? raw,int? skulls)
    {
        if (raw is null or <0) return "Unknown";
        var value=(DifficultyType)raw.Value;
        if (value is DifficultyType.Reaper or DifficultyType.Epic_Reaper)
        {
            var tier=value==DifficultyType.Reaper ? "Heroic" : "Epic";
            return tier + (skulls is >=1 and <=10 ? $" R{skulls}" : " Reaper (skulls unknown)");
        }
        return value switch {
            DifficultyType.Solo or DifficultyType.Casual or DifficultyType.Normal or DifficultyType.Hard
                or DifficultyType.Elite => "Heroic "+value,
            DifficultyType.Epic => "Epic Normal",
            DifficultyType.Epic_Casual or DifficultyType.Epic_Hard or DifficultyType.Epic_Elite =>
                value.ToString().Replace('_',' '),
            _ => "Unknown"
        };
    }

#if !DH5
    public Zone? Sample()
    {
        var player=Read(game.GetCurrentCharacter);
        if(player==null) return null;
        var map=Read(game.GetMapInfo);
        var area=map is { IsValid:true } ? map.AreaDid : 0;
        uint quest=Read(game.GetInstanceQuestDid) ?? 0;
        if (quest==0 && Read(game.InTown)!=true)
            quest=map?.CurrentQuestDid is >0 ? map.CurrentQuestDid.Value : Read(game.GetCurrentQuestDid) ?? 0;
        if (area==0 && quest==0) return null;
        var local=Read(()=>player.InstanceProperties);
        var combined=Read(()=>player.PropertyCollection);
        int? Value(P key) => Read<int?>(() => {
            var value=Trace.Number(local?.GetProperty((uint)key)) ?? Trace.Number(combined?.GetProperty((uint)key));
            return value==null ? null : Convert.ToInt32(value);
        });
        var levels=new Dictionary<string,int>();
        foreach(var name in classes)
            if(Enum.TryParse<P>($"Character_{name}Level",out var key) && Value(key) is int n && n is >0 and <=20)
                levels[name=="Fighter" && Value(P.Character_Fighter_Subclass)==1879289395 ? "Dragon Lord" : name]=n;
        string? characterName=Read(()=>(local?.GetProperty((uint)P.Name_Qualified) as IStringInfoProperty)?.Text);
        if(string.IsNullOrWhiteSpace(characterName))
            characterName=Read(()=>game.GetEntity(game.GetCurrentCharacterId()!.Value)?.Name);
        var skulls=Value(P.Dungeon_ReaperLevel) ?? Value(P.Dungeon_CachedReaperLevel);
        var difficulty=quest==0 ? "Unknown" : Difficulty(Value(P.Dungeon_DifficultyLevel) ?? Value(P.CachedDungeonDifficulty),skulls);
        if(quest!=0 && difficulty=="Unknown" && skulls is >=1 and <=10)
            difficulty=$"R{skulls} (tier unknown)";
        return new Zone(area,Name(area,P.Area_Name),quest,Name(quest,P.Quest_Name),difficulty,levels,Value(P.Character_TotalLevel)) { CharacterName=characterName?.Trim() };
    }
#endif
}

internal sealed record Drop(long Time, int Amount, Attack Key,long BelowZero=0,uint Definition=0,long Cast=0,int Before=0);
internal sealed class Instance(long start)
{
    readonly Dictionary<ulong,Fight> targets = new();
    public string TargetLabel(ulong id)
    {
        if (!targets.TryGetValue(id,out var fight))
            targets[id]=fight=new Fight(start);
        if (!numbers.TryGetValue(id,out int n)) numbers[id]=n=numbers.Count+1;
        return $"T{n}";
    }
    readonly Dictionary<ulong,int> numbers=new();
    readonly Queue<(Drop Drop,ulong Id)> recent=new();
    readonly Queue<Activity> signals=new();
    readonly Queue<(long Time,bool Self,int Amount)> gains=new();
    readonly Dictionary<bool,(ulong Id,long Time,int Hp,int Max)> samples=new();
    public void ClearSamples()=>samples.Clear();
    public void ForgetTarget()=>samples.Remove(false);
    long selfGain,targetGain;
    public int HealSignals { get; private set; }
    public void HealSignal(long now,string from,string to)
    {
        HealSignals++;
        Signal(now,"Healing signal",$"{from} → {to}");
    }
    public int SampleGain(long now,bool self,ulong id,int? hp,int? max)
    {
        if(hp is not >0 || max is not >0 || hp>max) { samples.Remove(self); return 0; }
        var old=samples.GetValueOrDefault(self);
        samples[self]=(id,now,hp.Value,max.Value);
        if(old.Id!=id || old.Max!=max || now-old.Time is <0 or >1500 || hp<=old.Hp) return 0;
        int amount=hp.Value-old.Hp;
        if(self) selfGain+=amount; else targetGain+=amount;
        gains.Enqueue((now,self,amount));
        Trim(now);
        Signal(now,$"{(self?"Self":"Target")} +{amount:N0} HP");
        return amount;
    }
    public (long Self,long Target) Gains(long now,bool live,int seconds=10)
    {
        Trim(now);
        if(!live)return (selfGain,targetGain);
        long self=0,target=0;
        foreach(var g in gains) if(now-g.Time<seconds*1000L) { if(g.Self)self+=g.Amount;else target+=g.Amount; }
        return (self,target);
    }
    public bool HasActivity=>Total.Loss>0 || selfGain>0 || targetGain>0 || HealSignals>0;
    public int SignalCount { get; private set; }
    public void Signal(long now,string description,string context="",string icon="")
    {
        SignalCount++;
        signals.Enqueue(new Activity(now-start,description,context,icon));
        if(signals.Count>6) signals.Dequeue();
    }
    public Activity[] Recent(long now,bool live,int seconds=10)=>signals.Reverse()
        .Where(x=>!live || now-start-x.ElapsedMs<seconds*1000L).ToArray();
    readonly DamageHistory timeline=new(),rawTimeline=new();
    readonly Dictionary<ulong,DamageHistory> targetHistory=new();
    public Timeline Chart(double seconds,ulong? only,bool abilities,bool countOverkill=false)=>
        (only is ulong id ? targetHistory.GetValueOrDefault(id) ?? new DamageHistory() : countOverkill?rawTimeline:timeline).Snapshot(seconds,abilities);
    public Fight Total { get; }=new(start);
    public long Start => start;
    public void Add(Drop d,ulong id=0)
    {
        TargetLabel(id);
        targets[id].Add(d.Time,d.Amount,d.Key,d.BelowZero,d.Definition,d.Cast);
        Total.Add(d.Time,d.Amount,d.Key,d.BelowZero,d.Definition,d.Cast);
        timeline.Add(d.Time-start,d.Key.Source,d.Key.Action,d.Amount);
        rawTimeline.Add(d.Time-start,d.Key.Source,d.Key.Action,d.Amount+d.BelowZero);
        if(!targetHistory.TryGetValue(id,out var targetLine))targetHistory[id]=targetLine=new();
        targetLine.Add(d.Time-start,d.Key.Source,d.Key.Action,d.Amount);
        recent.Enqueue((d,id));
        Trim(d.Time);
    }
    void Trim(long now)
    {
        while(gains.TryPeek(out var g) && now-g.Time>=LiveWindow.MaxMs) gains.Dequeue();
        while(recent.TryPeek(out var d) && now-d.Drop.Time>=LiveWindow.MaxMs) recent.Dequeue();
    }
    public Fight ForTarget(ulong id)=>targets.GetValueOrDefault(id) ?? new Fight(start);
    public Fight Rolling(long now,ulong? only=null,int seconds=10)
    {
        Trim(now);
        var f=new Fight(now-seconds*1000L);
        foreach(var (d,id) in recent) if(d.Time>f.Start && (only==null || only==id)) f.Add(now,d.Amount,d.Key,d.BelowZero,d.Definition,d.Cast);
        return f;
    }
    public object Export(Zone zone,long now) => new {
        zone, hpGains=new { self=selfGain, target=targetGain, healSpellSignals=HealSignals }, elapsedSeconds=Math.Max(1,(now-start)/1000d), totals=Total.Summary, signalCount=SignalCount,
        targets=targets.Select(t=>new { target=TargetLabel(t.Key), hpLoss=t.Value.Loss, rawHpDecrease=t.Value.RawHpDecrease,
            decreases=t.Value.Drops }).ToArray(),
        elapsedDps=Total.Loss/Math.Max(1,(now-start)/1000d)
    };
}
