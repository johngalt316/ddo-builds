using VoK.Sdk.Ddo.Enums;

namespace DdoMeter;

// Resolve only the chains observed on the dummy. Secondary FX identify the
// parent script, not an ability definition. Do not classify by timing alone.
internal sealed class AttackContext
{
    static long sequence;
    long whirlwindCast,tripCast,swingCast,swingTime;
    uint swingFx;
    public long MatchedCast(long now,uint secondary,string? inferred)
    {
        if(inferred=="Whirlwind Attack")return whirlwindCast;
        if(inferred=="Trip")return tripCast;
        return swingFx==secondary && now-swingTime is >=0 and <=100 ? swingCast : 0;
    }
    long whirlwind=-10000, detection=-10000, tactical=-10000, trip=-10000;
    public void Observe(long now,string fx,uint secondary)
    {
        if(fx.StartsWith("Combat_Callbacks_Player__TwoHanded",StringComparison.Ordinal)
            && Enum.TryParse<FX>(fx,out var callback))
        {
            swingFx=(uint)callback;
            swingTime=now;
            swingCast=Interlocked.Increment(ref sequence);
        }
        switch(fx)
        {
            case "Action_Monitor_Agent__Feat_WhirlwindAttack": whirlwind=now; whirlwindCast=Interlocked.Increment(ref sequence); break;
            case "Action_Detection_Agent__MeleeAttackBothHands_Doublestrike"
                when secondary==(uint)FX.Action_Monitor_Agent__Feat_WhirlwindAttack:
                detection=now; break;
            case "Action_Monitor_Agent__TacticalFeat": tactical=now; break;
            case "Combat_Anim_Player___attk_trip": trip=now; tripCast=Interlocked.Increment(ref sequence); break;
        }
    }
    public string? Resolve(long now,uint secondary)
    {
        if(secondary==(uint)FX.Action_Detection_Agent__MeleeAttackBothHands_Doublestrike &&
           now-detection is >=0 and <=100 && detection-whirlwind is >=0 and <=1200)
            return "Whirlwind Attack";
        if(secondary==(uint)FX.Action_Detection_Agent__MeleeAttackBothHands &&
           now-trip is >=0 and <=300 && Math.Abs(trip-tactical)<=100) return "Trip";
        return null;
    }
}

// Fighter Ravager parent action observed during ordinary two-handed callbacks.
// The whole HP drop is associated with the swing. No extra damage is created.
internal static class MeleeModifier
{
    public const uint Hate=1879289238;
    public const string Label="Melee + Hate";
    public static bool Matches(uint? parent,uint secondary) =>
        parent==Hate && ((FX)secondary).ToString().StartsWith("Combat_Callbacks_Player__TwoHanded",StringComparison.Ordinal);
}

internal record Attack(string Source, string Action);
internal record Bucket(long Loss, int Drops, int Largest,uint Definition=0,int? Casts=0,long Overkill=0,long RawPeak=0);
internal sealed class Fight(long start)
{
    public long Start { get; } = start;
    public long End { get; private set; }
    public long Loss { get; private set; }
    public long RawHpDecrease { get; private set; }
    public int Drops { get; private set; }
    readonly HashSet<(Attack,long)> uses=new();
    public Dictionary<Attack,Bucket> Rows { get; } = new();
    public double Seconds => Math.Max(1, (End - Start) / 1000d);
    public double Dps => Loss / Seconds;
    public void Add(long now, int amount, Attack key, long belowZero=0,uint definition=0,long cast=0)
    {
        End = now;
        Loss += amount;
        RawHpDecrease += amount+belowZero;
        Drops++;
        var old = Rows.GetValueOrDefault(key) ?? new Bucket(0,0,0);
        int? casts=cast==0 ? null : old.Casts+(uses.Add((key,cast)) ? 1 : 0);
        Rows[key] = new(old.Loss + amount, old.Drops + 1, Math.Max(amount,old.Largest),definition==0?old.Definition:definition,casts,old.Overkill+belowZero,Math.Max(old.RawPeak,amount+belowZero));
    }
    public object Summary => new {
        seconds = Seconds, hpLoss = Loss, rawHpDecrease=RawHpDecrease, decreases = Drops, dps = Dps,
        estimates = Rows.Select(pair => new {
            source = pair.Key.Source, action = pair.Key.Action, hpLoss = pair.Value.Loss,
            decreases = pair.Value.Drops, largestDrop = pair.Value.Largest, dps = pair.Value.Loss / Seconds
        }).ToArray()
    };
}

// Called under the plugin lock. Keep observed loss separate from inferred attribution.
internal sealed class Meter
{
    public event Action<Drop>? Observed;
    public const int IdleMs = 8000;
    const int MatchMs = 450;
    public Fight? Current { get; private set; }
    public List<Fight> History { get; } = new();
    public int? Hp { get; private set; }
    int? maximum;
    long last;
    readonly Queue<(long Time,Attack Key,uint Definition,long Cast)> pending = new();
    static readonly Attack Unknown = new("Unknown","Unmatched");
    static readonly Attack Mixed = new("Unknown","Multiple signals");

    public bool Pending(long now)
    {
        Expire(now);
        return pending.Count>0;
    }

    public void Script(long now, string source, string fx, uint secondary, string? inferred=null,uint? parent=null,long cast=0)
    {
        const string prefix = "Combat_OnHit_Agent__";
        if (!fx.StartsWith(prefix,StringComparison.Ordinal)) return;
        var action = fx[prefix.Length..];
        if(action=="HealSpell") return;
        if (action=="Melee" && inferred!=null) action=inferred;
        if (action == "Melee" && ((FX)secondary).ToString().StartsWith("Combat_Callbacks_Player__TwoHanded",StringComparison.Ordinal))
            action = "Two-handed melee";
        // Other on-hit effects include heals and buffs. They can confound a match.
        var signal = action is MeleeModifier.Label or "Melee" or "Two-handed melee" or "Ranged" or "Whirlwind Attack" or "Trip"
            ? new Attack(source, action) : Unknown;
        Expire(now);
        // A sampled parent can be stale. Never replace an inferred action with it.
        uint did=parent.GetValueOrDefault();
        if(did!=0 && (Skills.Find(did,"") is not {} skill || skill!=Skills.Find(0,signal.Action))) did=0;
        pending.Enqueue((now,signal,did,signal==Unknown?0:cast));
    }

    void Expire(long now)
    {
        while (pending.TryPeek(out var p) && now - p.Time > MatchMs) pending.Dequeue();
    }

    void Archive()
    {
        if (Current == null) return;
        History.Insert(0,Current);
        if (History.Count > 20) History.RemoveAt(20);
        Current = null;
    }

    public void Finish()
    {
        Archive();
        Hp = maximum = null;
        pending.Clear();
    }

    public void Sample(long now, int? hp, int? max)
    {
        if (Current != null && now - Current.End >= IdleMs) Archive();
        if (hp is null || max is null or <= 0 || hp > max)
        {
            Finish();
            return;
        }
        int value = Math.Max(0,hp.Value);
        if (max != maximum || now - last > 1500) Finish();
        if (Hp is int before && before != value)
        {
            if (before > value)
            {
                Expire(now);
                var first=pending.FirstOrDefault();
                bool matched=pending.Count==1 || (first.Cast!=0 && pending.All(p=>p.Cast==first.Cast && p.Key==first.Key));
                var key=matched ? first.Key : pending.Count==0 ? Unknown : Mixed;
                Current ??= new Fight(last);
                long belowZero=value-(long)hp.Value;
                var did=matched ? first.Definition : 0u;
                var cast=matched ? first.Cast : 0;
                Current.Add(now,before - value,key,belowZero,did,cast);
                Observed?.Invoke(new(now,before-value,key,belowZero,did,cast,before));
            }
            pending.Clear();
        }
        Hp = value;
        maximum = max;
        last = now;
        if (value == 0) Finish();
    }
}
