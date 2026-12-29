using System.Numerics;
using System.Text.Json;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

// Where the player moved and where monsters died during one run. The same points go into the trace
// events and, with monster names, into the local archive for the 3D dungeon viewer.
internal sealed class RunPath
{
    internal readonly record struct Spot(uint Block,int Room,Vector3 At,float? Heading);
    internal record Fallen(long Time,ulong Id,uint Did,string Name,Spot Spot);
    const int Every=200,Still=2000,Limit=200000;
    readonly List<(long Time,Spot Spot)> steps=[];
    readonly List<Fallen> deaths=[];
    long next;
    public int Steps=>steps.Count;
    public int Kills=>deaths.Count;
    public bool Due(long now)=>now>=next;

    // Blocks use the same id as client_cell files: 0x802RXXYY for region R.
    public static Spot? Read(ILocation? where,double? heading=null)
    {
        if(where?.Position is not {} at || where.LandblockRaw==uint.MaxValue ||
           !float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z))return null;
        return new(0x80200000u|(uint)(where.Region&15)<<16|(uint)where.LandblockX<<8|where.LandblockY,where.CellId,at,
            heading is double h && double.IsFinite(h)?(float)h:null);
    }
    public void Move(long now,Spot? here)
    {
        next=now+Every;
        if(here is not {} spot || steps.Count>=Limit)return;
        if(steps.Count>0){
            var (time,last)=steps[^1];
            var turn=Math.Abs((spot.Heading??0)-(last.Heading??0));
            if(now-time<Still && spot.Block==last.Block && Vector3.Distance(spot.At,last.At)<.05f && Math.Min(turn,360-turn)<4)return;
            // Standing still is stored as two points, so playback waits instead of drifting.
            if(now-time>Every*3 && steps.Count<Limit-1)steps.Add((now-Every,last));
        }
        steps.Add((now,spot));
    }
    public void Death(Fallen monster)
    {
        if(deaths.Count<10000 && !deaths.Any(x=>x.Id==monster.Id))deaths.Add(monster);
    }
    // A run object is replaced shortly after zoning in. Keep what was seen since arrival.
    public RunPath Since(long time)
    {
        var kept=new RunPath();
        kept.steps.AddRange(steps.Where(x=>x.Time>=time));
        kept.deaths.AddRange(deaths.Where(x=>x.Time>=time));
        return kept;
    }
    public void Clear(){steps.Clear();deaths.Clear();}
    public (IEnumerable<(long Time,Spot Spot)> Steps,IEnumerable<Fallen> Deaths) Between(long start,long end)
    {
        // Begin with the last known position before the run clock started.
        int first=Math.Max(0,steps.FindLastIndex(x=>x.Time<=start));
        return (steps.Skip(first).Where(x=>x.Time<=end),deaths.Where(x=>x.Time>=start && x.Time<=end+850).OrderBy(x=>x.Time));
    }
    public byte[]? Save(uint quest,string? name,long start,long end,Func<ulong,bool> damaged)
    {
        var (moves,fallen)=Between(start,end);
        var inside=moves.ToArray();
        if(inside.Length==0)return null;
        static double R(float n)=>Math.Round(n,2);
        return JsonSerializer.SerializeToUtf8Bytes(new {
            schema="ddobuilds.path.v1",questDid=quest,quest=name,durationMs=end-start,
            columns=new[]{"ms","block","room","x","y","z","heading"},
            steps=inside.Select(x=>new object?[]{Math.Max(0,x.Time-start),x.Spot.Block,x.Spot.Room,
                R(x.Spot.At.X),R(x.Spot.At.Y),R(x.Spot.At.Z),x.Spot.Heading is float h?Math.Round(h):null}),
            deaths=fallen.Select(x=>new {
                ms=x.Time-start,did=x.Did,name=x.Name,block=x.Spot.Block,room=x.Spot.Room,
                x=R(x.Spot.At.X),y=R(x.Spot.At.Y),z=R(x.Spot.At.Z),damagedByYou=damaged(x.Id)})
        });
    }
}

public sealed partial class Plugin
{
    long arrivedAt;
    void TrackPosition()
    {
        if(timer.Loading || run.Saved || run.End!=null || !run.Path.Due(Now))return;
        // Explorer areas and towns never produce an instance recording.
        if(!timer.Waiting && (zone.QuestId==0 || zone.IsExplorer || zone.Peaceful)){run.Path.Clear();return;}
        RunPath.Spot? here=null;
        try{here=RunPath.Read(me?.Location,me?.Heading);}catch{ /* Unavailable while the client moves the character. */ }
        run.Path.Move(Now,here);
    }
    // Read the position in the death event itself, before the body can despawn.
    void TrackDeath(ulong id,long now)
    {
        if(game==null || id==0 || id==self || run.Saved || run.End is long end && now>end+850)return;
        if(!timer.Waiting && (zone.QuestId==0 || zone.IsExplorer))return;
        RunPath.Spot? where=null;
        try{where=RunPath.Read(game.GetEntityLocation(id));}catch{}
        if(where is {} spot)_=NameDeath(run,id,now,spot);
    }
    async Task NameDeath(PersonalRun current,ulong id,long now,RunPath.Spot spot)
    {
        Enemy? enemy;
        lock(gate)current.Targets.TryGetValue(id,out enemy);
        if(enemy==null)try{
            var entity=await game!.GetEntityAsync(id);
            // Never record another player. Skip anything that cannot be identified.
            if(entity==null || entity.InstanceId!=id || entity.HitPoints_Max is not >0 ||
               Id(entity.InstanceProperties,P.Entity_IsPlayer)>0 || Id(entity.WeeniePropertyCollection,P.Entity_IsPlayer)>0)return;
            var did=entity.WeenieId??0;
            enemy=new(did,reader?.Name(did,P.Name)??"Unknown monster",entity.HitPoints_Max.Value);
        }catch{return;}
        lock(gate)if(!current.Saved)current.Path.Death(new(now,id,enemy.Did,enemy.Name,spot));
    }
}
