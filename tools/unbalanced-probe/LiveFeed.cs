using VoK.Sdk.Ddo;
using VoK.Sdk.Events;

namespace Unbalanced;

// Feeds the live meter from CombatFeed. Script damage takes over if it is unavailable.
public sealed partial class Plugin
{
    readonly DamageMerge merge=new();
    CombatFeed? meterFeed;
    internal Func<IEnumerable<Type>>? FeedTypes;
    bool feedStarted;
    long feedGroup;
    void StartFeed()
    {
        if(feedStarted || game is not {} provider)return;
        feedStarted=true;
        _=Task.Run(async ()=>{
            CombatFeed? source=null;
            try{source=CombatFeed.Open(FeedTypes?.Invoke()??CombatFeed.Types(provider.GetType().Assembly));source?.Read();}catch{source=null;}
            lock(gate)meterFeed=source;
            while(source!=null && game!=null){
                await Task.Delay(150);
                List<CombatFeed.Hit> hits;
                try{hits=source.Read();}catch{lock(gate)meterFeed=null;return;}
                var now=Now;var utc=DateTime.UtcNow;
                lock(gate){
                    if(!capturing || self==0 || timer.Loading)continue;
                    foreach(var hit in hits){
                        var at=now-(long)(utc-hit.Time).TotalMilliseconds;
                        // One message is one attack, with a result for each element.
                        feedGroup++;
                        foreach(var part in hit.Results??[]){
                            if(part.Ids[1]==self)continue;
                            if(part.Values[2]>int.MaxValue)continue;
                            // Values[3] counts weapon strikes. Debuffs also report zero but lack it.
                            bool weapon=part.Values[0]==1 && part.Values[3]!=0;
                            var outcome=Result(part.Values[4],part.Values[2]);
                            merge.Exact(at,part.Ids[1],part.Ids[0],(int)part.Values[2],feedGroup,weapon,outcome);
                            if(weapon && part.Values[2]==0){run.NoDamage(at,part.Ids[1],outcome);single?.NoDamage(at,part.Ids[1],outcome);}
                        }
                    }
                }
            }
        });
    }
    // The game sends combat text for the player and probably their summons, not for
    // others. It has no attacker field, so only count targets the player attacked.
    // Flags seen on recorded attacks. Grazing hits can still deal damage.
    internal static Outcome Result(uint flags,uint amount)=>(flags&0x20000000)!=0?Outcome.Dodge:(flags&0x100000)!=0?Outcome.Graze:
        amount>0?Outcome.Hit:(flags&0x20)!=0?Outcome.Miss:Outcome.NoDamage;
    void Engage(ulong id)
    {
        if(id==0 || id==self || !run.Accept(id))return;
        merge.Engage(id);
        _=FindTarget(run,id);
    }
    void MergeDamage(bool finish=false)
    {
        foreach(var hit in merge.Take(Now,id=>run.Targets.GetValueOrDefault(id)?.Max??single?.Targets.GetValueOrDefault(id)?.Max??0,finish)){
            FirstHit(hit.Id);
            run.Damage(hit);single?.Damage(hit);
        }
    }
    string FeedStatus=>meterFeed==null?"OnDamage only (combat results unavailable)":"Combat results";
}
