namespace Unbalanced;

// A damage callback reports a fraction of target maximum, not a sampled HP difference.
internal record Enemy(uint Did,string Name,int Max);
internal record Component(long Time,ulong Id,Enemy Enemy,uint Flags,int Raw,int Loss,string Action,uint Ability,long Cast,uint Fx)
{
    public string Kind=>Flags switch {
        0=>"Unknown",_=>string.Join(" + ",Enumerable.Range(0,32).Where(i=>(Flags&(1u<<i))!=0)
            .Select(i=>DamageKinds.Names[i]))
    };
}
internal record Pending(long Time,ulong Id,uint Fx,uint Flags,float Fraction,float Current);
internal class CombatRun : ICombatSink
{
    public ulong Focus {get;set;}
    long lastPrune,castNumber;
    protected void Prune(long now,ulong keep,long retentionMs){
        if(now-lastPrune<1000)return;
        lastPrune=now;
        long cutoff=now-retentionMs;
        Events.RemoveAll(e=>e.Time<=cutoff);
        Gains.RemoveAll(e=>e.Time<=cutoff);
        actions.RemoveAll(a=>a.Time<now-5000);
        var recent=Events.Select(e=>e.Id).Concat(queue.Select(e=>e.Id)).Append(keep).ToHashSet();
        foreach(var id in Targets.Keys.Where(id=>!recent.Contains(id)).ToArray()){
            Targets.Remove(id);remaining.Remove(id);Deaths.Remove(id);last.Remove(id);
        }
    }
    public long? Start,End;
    public bool Saved {get;set;}
    public bool Partial {get;set;}
    public int Missed;
    public readonly List<Component> Events=[];
    public readonly List<(long Time,int Before,int After)> Gains=[];
    readonly List<Pending> queue=[];
    readonly Dictionary<ulong,int> remaining=new();
    readonly List<(long Time,string Name,uint Did,long Cast,bool Spell,bool Healing,ulong Intended)> actions=[];
    readonly Dictionary<ulong,(long At,uint Flags,float Fraction,float Current,uint Fx)> last=new();
    public readonly Dictionary<ulong,Enemy> Targets=new();
    public readonly Dictionary<ulong,long> Deaths=new();
    public void Target(ulong id,Enemy enemy)=>Targets[id]=enemy;
    public bool Accept(ulong target)=>target!=0 && (Focus==0 || target==Focus);
    public void Action(long time,string name,uint did,bool spell=false,bool healing=false,ulong intended=0)
    {
        if(End!=null)return;
        if(actions.Count>0 && actions[^1].Name==name && time-actions[^1].Time<65)return;
        if(actions.Count>0 && actions[^1].Name=="Melee + Hate" && name is ("Two-handed melee" or "Melee" or "Unarmed") && time-actions[^1].Time<500)return;
        actions.Add((time,name,did,++castNumber,spell,healing,intended));
        if(Focus!=0)Start??=time;
    }
    public void ConfirmPunch(long time,ulong target){
        // Punch may arrive just after damage. Relabel the pending swing before
        // Flush resolves it, retaining the original timestamp and cast number.
        if(actions.Count==0 || (target!=0 && !Accept(target)))return;
        var swing=actions[^1];
        if(swing.Spell || swing.Name is not ("Melee" or "Two-handed melee") ||
           time-swing.Time>650 || (target!=0 && swing.Intended!=0 && swing.Intended!=target))return;
        swing.Name="Unarmed";
        actions[^1]=swing;
    }
    public void Damage(Pending hit)
    {
        if(!Accept(hit.Id)||hit.Fraction<=0 || !float.IsFinite(hit.Fraction) || Saved ||
           End is long end && hit.Time>end+150)return;
        if(last.TryGetValue(hit.Id,out var prev) && prev.Fx!=hit.Fx && hit.Time-prev.At<=20 && prev.Flags==hit.Flags &&
            prev.Fraction==hit.Fraction && prev.Current==hit.Current)return;
        last[hit.Id]=(hit.Time,hit.Flags,hit.Fraction,hit.Current,hit.Fx);
        Start??=hit.Time;
        queue.Add(hit);
    }
    public void Death(ulong id,long now)
    {
        if(!Accept(id))return;
        Deaths.TryAdd(id,now);
        if(Focus==id && Start!=null)End??=now;
    }
    public void Flush(long now,bool finish=false)
    {
        for(int i=0;i<queue.Count;){
            var p=queue[i];
            if(!finish && now-p.Time<160)break;
            if(!Targets.TryGetValue(p.Id,out var target) || target.Max<=0){
                if(!finish && now-p.Time<2000){i++;continue;}
                Missed++;queue.RemoveAt(i);continue;
            }
            queue.RemoveAt(i);
            var points=Math.Round((double)p.Fraction*target.Max);
            if(points is <1 or >int.MaxValue){Missed++;continue;}
            int raw=(int)points;
            var before=remaining.GetValueOrDefault(p.Id,target.Max);
            int loss=Math.Min(raw,before);
            if(p.Current>0 && float.IsFinite(p.Current)){
                // Current fraction refers to HP remaining AFTER this component.
                var after=Math.Round(raw/(double)p.Current);
                if(after>=0 && after<=int.MaxValue)remaining[p.Id]=(int)after;
                loss=raw;
            } else {
                remaining[p.Id]=Math.Max(0,before-raw);
                if(!Deaths.ContainsKey(p.Id))loss=raw;
            }
            if(loss<=0)continue;
            // A heal can hurt undead. Require a positive damage component on the
            // explicit target, otherwise keep looking for the preceding attack.
            const uint positive=1u<<22;
            var action=actions.FindLast(x=>x.Time<=p.Time+25 && p.Time-x.Time<=(x.Spell?1800:1150)
                && (!x.Healing || (x.Intended==p.Id && (p.Flags&positive)!=0)));
            Events.Add(new(p.Time,p.Id,target,p.Flags,raw,loss,action.Name??"Unassigned",action.Did,action.Cast,p.Fx));
        }
    }
}
