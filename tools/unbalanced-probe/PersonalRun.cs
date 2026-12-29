using DdoMeter;

namespace Unbalanced;

// The host owns character capture, zone metadata and publication.
internal sealed class PersonalRun : CombatRun
{
    public readonly Participation Group=new();
    public Zone? FirstDamageZone;
    public RunPath Path {get;init;}=new();
    public void PruneLive(long now,ulong keep)=>Prune(now,keep,LiveWindow.MaxMs);
    public Task<RunBuild?>? Build;
    public void StartBuild(ulong id,Func<Task<RunBuild?>> capture){
        if(!Saved && Accept(id))Build??=capture();
    }
    public UploadSnapshot Snapshot(Zone zone,string version,string? build,long now)
    {
        if(Focus==0 && zone.IsExplorer)throw new InvalidOperationException("Explorer zones only support single target traces.");
        if(Focus!=0)zone=(FirstDamageZone??zone).ForTarget();
        long time=Start!.Value,stop=End!.Value;
        var segment=new UploadSegment(Focus!=0,()=>time){FromEvents=true,Participation=Focus==0?Group.Value:null,Partial=Partial||Missed>0};
        if(Focus!=0 && Targets.TryGetValue(Focus,out var enemy)){
            segment.MaxHp=enemy.Max;segment.TargetDefinition=enemy.Did;
        }
        segment.FirstAction();
        segment.SetStartUtc(DateTime.UtcNow.AddMilliseconds(time-now));
        var ordered=Events.OrderBy(e=>e.Time);
        // Heals, movement and deaths go between the hits in time order.
        var (steps,deaths)=Focus==0?Path.Between(time,stop):([],[]);
        var others=Gains.Select(x=>(x.Time,Write:(Action)(()=>segment.Gain(x.Before,x.After))))
            .Concat(steps.Select(x=>(x.Time,Write:(Action)(()=>segment.Move(x.Spot.Block,x.Spot.Room,x.Spot.At,x.Spot.Heading)))))
            .Concat(deaths.Select(x=>(x.Time,Write:(Action)(()=>segment.Death(x.Id,Hurt.ContainsKey(x.Id),x.Did,x.Spot.Block,x.Spot.Room,x.Spot.At)))))
            .OrderBy(x=>x.Time).ToArray();
        int next=0;
        void AddOthers(long until){
            while(next<others.Length && others[next].Time<=until){
                time=Math.Clamp(others[next].Time,time,stop);
                others[next++].Write();
            }
        }
        foreach(var e in ordered){
            AddOthers(e.Time);
            time=Math.Clamp(e.Time,time,stop);
            var action=UploadSegment.ActionKey(e.Action)!=null?e.Action:e.Ability!=0?"ability_"+e.Ability:"Unassigned";
            segment.Signal(e.Id,"Self",e.Fx,0,e.Cast,action,e.Ability);
            segment.Add(new(time,e.Loss,new Attack("Self",action),e.Raw-e.Loss,e.Ability,e.Cast,e.Loss),e.Id,e.Enemy.Did,e.Flags);
        }
        AddOthers(stop+850);
        time=stop;
        if(Focus!=0)segment.TargetDied();else segment.QuestComplete();
        return segment.Snapshot(zone,version,build);
    }
}