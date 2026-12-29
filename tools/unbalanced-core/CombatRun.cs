namespace Unbalanced;

// A damage callback reports a fraction of target maximum, not a sampled HP difference.
internal record Enemy(uint Did,string Name,int Max);
internal record Component(long Time,ulong Id,Enemy Enemy,uint Flags,int Raw,int Loss,string Action,uint Ability,long Cast,uint Fx,string? Label=null,ulong Type=0)
{
    public string Kind=>Type>uint.MaxValue?DamageKinds.Describe(Type|Flags):Flags switch {
        0=>"Unknown",_=>string.Join(" + ",Enumerable.Range(0,32).Where(i=>(Flags&(1u<<i))!=0)
            .Select(i=>DamageKinds.Names[i]))
    };
}
internal record Pending(long Time,ulong Id,uint Fx,uint Flags,float Fraction,float Current,int Amount=0,ulong Type=0,long Group=0){public bool Weapon;public Outcome Outcome;}
internal enum Outcome {Hit,Miss,Dodge,Graze,NoDamage}
internal record AttackRoll(long Time,string Ability,string Style,Outcome Outcome);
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
        Rolls.RemoveAll(e=>e.Time<=cutoff);
        actions.RemoveAll(a=>a.Time<now-5000);
        if(actions.Count==0)claimed.Clear();
        else claimed.RemoveWhere(c=>c.Cast<actions[0].Cast);
        var recent=Events.Select(e=>e.Id).Concat(queue.Select(e=>e.Id)).Append(keep).ToHashSet();
        foreach(var id in Targets.Keys.Where(id=>!recent.Contains(id)).ToArray()){
            Targets.Remove(id);remaining.Remove(id);Deaths.Remove(id);last.Remove(id);
        }
        foreach(var id in Deaths.Where(d=>d.Value<=cutoff && !recent.Contains(d.Key)).Select(d=>d.Key).ToArray())Deaths.Remove(id);
        foreach(var id in Hurt.Keys.Where(id=>!recent.Contains(id)).ToArray())Hurt.Remove(id);
    }
    public long? Start,End;
    public bool Saved {get;set;}
    public bool Partial {get;set;}
    // Label confirmed hits, one inferred hit per claim and target, and list all
    // other damage by element without naming an ability.
    public bool Strict {get;set;}
    readonly HashSet<(long Cast,ulong Id,uint Bit)> claimed=[];
    public int Missed;
    public readonly List<Component> Events=[];
    public readonly List<(long Time,int Before,int After)> Gains=[];
    readonly List<Pending> queue=[];
    readonly Dictionary<ulong,int> remaining=new();
    readonly List<(long Time,string Name,uint Did,long Cast,bool Spell,bool Healing,ulong Intended,uint Elements,uint Variant,string? Style)> actions=[];
    readonly Dictionary<ulong,(long At,uint Flags,float Fraction,float Current,uint Fx)> last=new();
    public readonly Dictionary<ulong,Enemy> Targets=new();
    public readonly Dictionary<ulong,long> Deaths=new();
    // When each target first took damage.
    public readonly Dictionary<ulong,long> Hurt=new();
    // Total seconds that targets of each name were alive after first taking damage, within
    // the interval. Each target counts for at least one second, which covers instant kills.
    public Dictionary<string,double> Alive(long from,long to)
    {
        var result=new Dictionary<string,double>();
        foreach(var (id,first) in Hurt){
            var stop=Math.Min(Deaths.GetValueOrDefault(id,to),to);
            if(!Targets.TryGetValue(id,out var enemy) || first>to || (first<=from && stop<=from))continue;
            result[enemy.Name]=result.GetValueOrDefault(enemy.Name)+Math.Max(1,(stop-Math.Max(first,from))/1000d);
        }
        return result;
    }
    public void Target(ulong id,Enemy enemy)=>Targets[id]=enemy;
    public bool Accept(ulong target)=>target!=0 && (Focus==0 || target==Focus);
    public void Action(long time,string name,uint did,bool spell=false,bool healing=false,ulong intended=0,uint elements=0,uint variant=0,string? style=null)
    {
        if(End!=null)return;
        if(actions.Count>0 && actions[^1].Name==name && time-actions[^1].Time<65)return;
        if(actions.Count>0 && actions[^1].Name=="Melee + Hate" && name is ("Two-handed melee" or "Melee" or "Unarmed") && time-actions[^1].Time<500)return;
        actions.Add((time,name,did,++castNumber,spell,healing,intended,elements,variant,style));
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
        if(!Accept(hit.Id)||(hit.Fraction<=0 && hit.Amount<=0) || !float.IsFinite(hit.Fraction) || Saved ||
           End is long end && hit.Time>end+150)return;
        if(hit.Amount==0 && last.TryGetValue(hit.Id,out var prev) && prev.Fx!=hit.Fx && hit.Time-prev.At<=20 && prev.Flags==hit.Flags &&
            prev.Fraction==hit.Fraction && prev.Current==hit.Current)return;
        last[hit.Id]=(hit.Time,hit.Flags,hit.Fraction,hit.Current,hit.Fx);
        Start??=hit.Time;
        int at=queue.Count;
        while(Strict && at>0 && queue[at-1].Time>hit.Time)at--;
        queue.Insert(at,hit);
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
            if(!finish && now-p.Time<(Strict?750:160))break;
            if(p.Amount<0){
                if(!finish && now-p.Time<2000 && !Targets.ContainsKey(p.Id)){i++;continue;}
                queue.RemoveAt(i);UseClaim(p);continue;
            }
            if(!Targets.TryGetValue(p.Id,out var target) || target.Max<=0){
                if(!finish && now-p.Time<2000){i++;continue;}
                Missed++;queue.RemoveAt(i);continue;
            }
            queue.RemoveAt(i);
            var points=p.Amount>0?p.Amount:Math.Round((double)p.Fraction*target.Max);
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
            if(!Hurt.TryGetValue(p.Id,out var first) || p.Time<first)Hurt[p.Id]=p.Time;
            if(Strict){
                var used=Infer(p);
                Events.Add(new(p.Time,p.Id,target,p.Flags,raw,loss,used.Name??"Unassigned",used.Did,used.Cast,p.Fx,used.Label,p.Type));
                continue;
            }
            // A heal can hurt undead. Require a positive damage component on the
            // explicit target, otherwise keep looking for the preceding attack.
            const uint positive=1u<<22;
            var action=actions.FindLast(x=>x.Time<=p.Time+25 && p.Time-x.Time<=(x.Spell?1800:1150)
                && (!x.Healing || (x.Intended==p.Id && (p.Flags&positive)!=0)));
            Events.Add(new(p.Time,p.Id,target,p.Flags,raw,loss,action.Name??"Unassigned",action.Did,action.Cast,p.Fx));
        }
    }
    // Abilities queue claims on incoming results. A melee script names its attack
    // exactly, whether it hits or misses. Otherwise the oldest matching claim takes the
    // result. All elements in one combat result are one attack and are claimed together.
    readonly record struct Claim(string? Name,uint Did,long Cast,string Label,string? Style=null);
    readonly List<(long Time,ulong Id,uint Variant,string Name,uint Did,string Style,HashSet<ulong> Used)> confirmed=[];
    readonly Dictionary<(long Group,ulong Id),(long Time,Claim Claim)> grouped=new();
    readonly List<(long Time,string Name,uint Did,long Cast)> nextHits=[];
    // One entry per weapon attack and target.
    public readonly List<AttackRoll> Rolls=[];
    static bool Swing(string? name)=>name is "Melee" or "Two-handed melee" or "Unarmed";
    // A buff such as Adrenaline takes the next physical hit no named attack claims.
    public void NextHit(long time,string name,uint did)
    {
        if(End==null && (nextHits.Count==0 || time-nextHits[^1].Time>600))nextHits.Add((time,name,did,++castNumber));
    }
    // Target 0: the swing resolved against whatever it reached.
    public void Confirm(long time,ulong target,uint variant,string name,uint did,string style)
    {
        if(End==null && (target==0 || Accept(target)))confirmed.Add((time,target,variant,name,did,style,[]));
    }
    public void NoDamage(long time,ulong target,Outcome outcome)
    {
        if(End!=null || Saved || !Accept(target))return;
        int at=queue.Count;
        while(at>0 && queue[at-1].Time>time)at--;
        queue.Insert(at,new(time,target,0,DamageKinds.Physical,0,0,-1){Weapon=true,Outcome=outcome});
    }
    Claim Infer(Pending p)
    {
        if(p.Group==0)return Choose(p,p.Flags,p.Weapon);
        if(grouped.TryGetValue((p.Group,p.Id),out var known))return known.Claim.Name!=null?known.Claim:Additional(p);
        var all=queue.Where(x=>x.Group==p.Group && x.Id==p.Id).Append(p).ToArray();
        var claim=Choose(p,all.Aggregate(0u,(flags,x)=>flags|x.Flags),all.Any(x=>x.Weapon));
        foreach(var old in grouped.Where(x=>p.Time-x.Value.Time>5000).Select(x=>x.Key).ToArray())grouped.Remove(old);
        grouped[(p.Group,p.Id)]=(p.Time,claim);
        return claim;
    }
    Claim Choose(Pending p,uint flags,bool weapon)
    {
        bool physical=(flags&DamageKinds.Physical)!=0;
        var claim=Own(p,flags,weapon);
        var style=claim?.Style;
        if((claim==null || Swing(claim.Value.Name)) && physical && Buff(p) is {} buff)claim=buff;
        if(weapon)Roll(p,claim?.Label,style);
        return claim??Additional(p);
    }
    void Roll(Pending p,string? label,string? style)=>Rolls.Add(new(p.Time,label??"DoT / Additional Hits",
        style??actions.FindLast(x=>x.Style!=null && x.Time<=p.Time+25).Style??"Weapon",p.Outcome));
    Claim? Own(Pending p,uint flags,bool weapon)
    {
        confirmed.RemoveAll(c=>p.Time-c.Time>5000);
        if((flags&DamageKinds.Physical)!=0){
            int at=-1;
            for(int i=0;i<confirmed.Count;i++)
                if((confirmed[i].Id==p.Id || confirmed[i].Id==0) && !confirmed[i].Used.Contains(p.Id) && Math.Abs(confirmed[i].Time-p.Time)<=80 &&
                    (at<0 || Math.Abs(confirmed[i].Time-p.Time)<Math.Abs(confirmed[at].Time-p.Time)))at=i;
            if(at>=0){
                var hit=confirmed[at];
                // One swing sends both a targeted and an untargeted script.
                foreach(var same in confirmed)
                    if(same.Variant==hit.Variant && Math.Abs(same.Time-hit.Time)<=80 && (same.Id==0 || same.Id==p.Id))same.Used.Add(p.Id);
                var action=actions.FindLast(x=>x.Variant==hit.Variant && x.Time<=hit.Time+25 && hit.Time-x.Time<=2500);
                if(action.Name==null)return new(hit.Name,hit.Did,0,hit.Name,hit.Style);
                claimed.Add((action.Cast,p.Id,0));
                return new(action.Name,action.Did,action.Cast,action.Name,hit.Style);
            }
        }
        // Oldest first: its next matching hit has not been seen yet.
        foreach(var x in actions){
            var match=x.Elements&flags&DamageKinds.Elements;
            if(match==0 || (weapon && x.Style==null) || x.Time>p.Time+25 || p.Time-x.Time>(x.Spell?1800:1150) ||
                (x.Healing && x.Intended!=p.Id) || (p.Amount<0 && x.Intended!=0 && x.Intended!=p.Id))continue;
            // A weapon attack is one hit whatever its physical types.
            if(claimed.Add((x.Cast,p.Id,x.Style==null?match&(~match+1):0)))return new(x.Name,x.Did,x.Cast,x.Name+" (inferred)",x.Style);
        }
        return null;
    }
    static Claim Additional(Pending p)=>new(null,0,0,"DoT / Additional Hits ("+DamageKinds.Element(p.Type|p.Flags)+")");
    Claim? Buff(Pending p)
    {
        nextHits.RemoveAll(b=>p.Time-b.Time>9000);
        int at=nextHits.FindIndex(b=>b.Time<=p.Time);
        if(at<0)return null;
        var buff=nextHits[at];nextHits.RemoveAt(at);
        return new(buff.Name,buff.Did,buff.Cast,buff.Name+" (inferred)");
    }
    // An attack that dealt no damage uses up its claim. It leaves Adrenaline waiting.
    void UseClaim(Pending p)
    {
        var claim=Own(p,DamageKinds.Physical,true);
        // Hosts leave out targets such as other players.
        if(Targets.ContainsKey(p.Id))Roll(p,claim?.Label,claim?.Style);
    }
}
