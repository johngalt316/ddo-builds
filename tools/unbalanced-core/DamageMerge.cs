namespace Unbalanced;

// Combat results have exact amounts but no attacker. Script callbacks identify
// the attacker but skip some hits and ignore damage reduction. Pair them, keep results only for targets the
// player is confirmed to have hit, and keep any script that has no result.
internal sealed class DamageMerge
{
    internal const int PairMs=150,ResultMs=400,ScriptMs=700;
    sealed record Result(long Time,ulong Id,ulong Type,int Amount,long Group,bool Weapon,Outcome Outcome);
    readonly List<Pending> scripts=[];
    readonly List<Result> results=[];
    readonly HashSet<ulong> engaged=[];
    readonly Dictionary<ulong,uint> kinds=new();
    internal void Clear(){scripts.Clear();results.Clear();engaged.Clear();}
    // Some hits have no damage script at all, so an attack also confirms its target.
    internal void Engage(ulong id)=>engaged.Add(id);
    internal void Script(Pending hit)
    {
        engaged.Add(hit.Id);
        // Physical damage is reported by two callbacks.
        if(scripts.Any(s=>s.Id==hit.Id && s.Fx!=hit.Fx && hit.Time-s.Time<=20 && s.Flags==hit.Flags &&
            s.Fraction==hit.Fraction && s.Current==hit.Current))return;
        scripts.Add(hit);
    }
    internal void Exact(long time,ulong id,ulong type,int amount,long group=0,bool weapon=false,Outcome outcome=Outcome.Hit)
    {
        if(id!=0 && amount>=0 && (type&DamageKinds.Resources)==0)results.Add(new(time,id,type,amount,group,weapon,outcome));
    }
    internal List<Pending> Take(long now,Func<ulong,int> maximum,bool finish=false)
    {
        var ready=new List<Pending>();
        foreach(var script in scripts.ToArray()){
            int max=maximum(script.Id);
            // Prefer an equal amount. Otherwise use the nearest result of that type:
            // the script amount is before reduction and the result is what was lost.
            var near=results.Where(r=>r.Id==script.Id && Math.Abs(r.Time-script.Time)<=PairMs).ToArray();
            var match=(max<=0?null:near.Where(r=>r.Amount>0 && Math.Abs(Math.Round((double)script.Fraction*max)-r.Amount)<=1).MinBy(r=>Math.Abs(r.Time-script.Time)))
                ??(now-script.Time<ResultMs && !finish?null:near.Where(r=>(uint)r.Type==script.Flags).MinBy(r=>Math.Abs(r.Time-script.Time)));
            if(match!=null){
                results.Remove(match);scripts.Remove(script);
                kinds[match.Type]=script.Flags;
                if(match.Amount==0)continue;
                ready.Add(script with {Amount=match.Amount,Current=0,Type=match.Type,Group=match.Group,Weapon=match.Weapon,Outcome=match.Outcome});
            } else if(finish || now-script.Time>=ScriptMs){scripts.Remove(script);ready.Add(script);}
        }
        const uint healing=1u<<22|1u<<24;
        foreach(var result in results.Where(r=>finish || now-r.Time>=ResultMs+PairMs).ToArray()){
            results.Remove(result);
            if(result.Amount==0)continue;
            var flags=kinds.TryGetValue(result.Type,out var known)?known:(uint)result.Type;
            // Healing on an ally has the same form. Only a script can confirm it as damage.
            if(!engaged.Contains(result.Id) || (flags&healing)!=0)continue;
            ready.Add(new(result.Time,result.Id,0,flags,0,0,result.Amount,result.Type,result.Group){Weapon=result.Weapon,Outcome=result.Outcome});
        }
        return ready.OrderBy(h=>h.Time).ToList();
    }
}
