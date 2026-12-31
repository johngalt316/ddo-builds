#nullable disable
using System.Numerics;
using VoK.Sdk.Common;
using VoK.Sdk.Properties;

namespace DungeonMaps;

// The outdoor ground of one block: a grid of 33 x 33 heights, 5 m apart. SDK 5.4.1 cannot read DDO's version.
internal sealed class Ground
{
    public const float Size=160;
    const float Step=5,Unit=.0305f;const int Side=33;
    public readonly Vector3[] Points=new Vector3[Side*Side],Normals=new Vector3[Side*Side];
    public readonly List<ushort[]> Triangles=[];

    // Null when the block has no ground, which is the case for most dungeons.
    public static Ground Load(GameFiles files,uint block)
    {
        var cell=files.Cell(block>>16&0xF);var id=block&~0x200000u;
        if(!cell.HasFile(id))return null;
        var b=cell.GetFileContents(id);if(b.Length<16+Side*Side*3)return null;
        uint U(int o)=>BitConverter.ToUInt32(b,o);int S(int o)=>BitConverter.ToUInt16(b,o);
        // A cavern stores its ceiling between the heights and the rest, so look for where the rest starts.
        int at=16+Side*Side*2,end=b.Length-(4+Side*Side+4+17*17*4);
        while(at<=end && !(U(at)==Side*Side && U(at+4+Side*Side)==17*17))at++;
        if(at>end)return null; // Unknown layout: show the map without its ground.
        at+=4+Side*Side+4+17*17*4; // Shadows, and the ground type of every 10 m.
        if(at+4>b.Length)return null;
        var layers=(int)U(at);at+=4;if(layers is <1 or >255)return null;
        at+=layers*17; // Each layer paints part of the ground. Their triangles overlap.
        if(at+4>b.Length)return null;
        // The number of corners is packed into 1, 2 or 4 bytes.
        int count;
        if(b[at]<0x80)count=b[at++];
        else if(b[at]<0xC0){count=(b[at]&0x3F)<<8|b[at+1];at+=2;}
        else{count=(b[at]&0x3F)<<24|b[at+1]<<16|S(at+2);at+=4;}
        if(count%3!=0 || at+count*2>b.Length)return null;
        if(count==0)return null;
        var ground=new Ground();var seen=new HashSet<(int,int,int)>();
        for(int n=0;n<Side*Side;n++)ground.Points[n]=new(n/Side*Step,n%Side*Step,S(16+n*2)*Unit);
        for(int n=0;n<count;n+=3){
            int x=S(at+n*2),y=S(at+n*2+2),z=S(at+n*2+4);
            if(Math.Max(x,Math.Max(y,z))>=Side*Side)return null;
            var normal=Vector3.Cross(ground.Points[y]-ground.Points[x],ground.Points[z]-ground.Points[x]);
            if(normal.Z<0){(y,z)=(z,y);normal=-normal;}
            var low=Math.Min(x,Math.Min(y,z));var high=Math.Max(x,Math.Max(y,z));
            if(normal.Z<1e-3f || !seen.Add((low,x+y+z-low-high,high)))continue;
            ground.Triangles.Add([(ushort)x,(ushort)y,(ushort)z]);
            foreach(var k in new[]{x,y,z})ground.Normals[k]+=normal;
        }
        for(int n=0;n<Side*Side;n++)ground.Normals[n]=ground.Normals[n]==default?Vector3.UnitZ:Vector3.Normalize(ground.Normals[n]);
        return ground;
    }

    // The game names the area of most blocks. Zero when it does not.
    public static int Name(GameFiles files,uint block)=>
        files.Cell(block>>16&0xF).HasFile(block) && LandblockInfo.Load(files.Cell(block>>16&0xF),files.Master,block).Properties?.GetProperty(1601) is IInt32Property p?p.Int32Value??0:0;
    // The areas that quests and explorer zones start in.
    public static IReadOnlySet<int> Names(GameFiles files,IEnumerable<Quest> quests)=>
        quests.Where(q=>q.Blocks.Length>0 && Load(files,q.Blocks[0])!=null).Select(q=>Name(files,q.Blocks[0])).Where(n=>n!=0).ToHashSet();
    // Separate areas can lie side by side with no visible border. Blocks without a useful name go with the nearest area.
    static List<(uint Block,Vector3 Shift,Ground Ground)> Own(GameFiles files,uint block,List<(uint Block,Vector3 Shift,Ground Ground)> found,IReadOnlySet<int> others)
    {
        var own=Name(files,block);var names=found.ToDictionary(a=>a.Block,a=>Name(files,a.Block));var mine=new Dictionary<uint,bool>();
        foreach(var (b,name) in names)if(b==block || name!=0 && name==own)mine[b]=true;else if(others.Contains(name))mine[b]=false;
        IEnumerable<uint> Around(uint b){for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)if((x,y)!=(0,0))yield return (uint)(b+x*256+y);}
        var next=new Queue<uint>(mine.OrderByDescending(m=>m.Value).Select(m=>m.Key));
        while(next.TryDequeue(out var b))foreach(var n in Around(b))if(names.ContainsKey(n) && mine.TryAdd(n,mine[b]))next.Enqueue(n);
        var joined=new HashSet<uint>{block};next.Enqueue(block);
        while(next.TryDequeue(out var b))foreach(var n in Around(b))if(mine.GetValueOrDefault(n) && joined.Add(n))next.Enqueue(n);
        return found.Where(a=>joined.Contains(a.Block)).ToList();
    }

    // An outdoor area covers neighbouring blocks, up to a border of nearly empty ones. In a wilderness, take the
    // nearest ones and any beyond them that are joined by blocks with creatures or events, unless the whole area is asked for,
    // which leaves out what belongs to the other areas given.
    public static List<(uint Block,Vector3 Shift,Ground Ground)> Area(GameFiles files,uint block,IReadOnlySet<int> others=null)
    {
        var whole=others!=null;
        const int complete=60,scenery=15,near=2,far=4,events=10;
        var first=Load(files,block);if(first==null)return [(block,default,null)];
        var found=new List<(uint Block,Vector3 Shift,Ground Ground)>{(block,default,first)};var seen=new HashSet<uint>{block};
        int Column(uint b)=>(int)(b>>8&255);int Row(uint b)=>(int)(b&255);
        bool Border(uint b)=>b!=block && !(files.Cell(b>>16&0xF).HasFile(b) && LandblockInfo.Load(files.Cell(b>>16&0xF),files.Master,b).Entities?.Count(e=>e.EntityType.ToString()=="Physics")>=scenery);
        for(int i=0;i<found.Count && (whole || found.Count<=complete);i++){
            if(Border(found[i].Block))continue;
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++){
                int column=Column(found[i].Block)+x,row=Row(found[i].Block)+y;if(column is <0 or >255 || row is <0 or >255)continue;
                var next=block&0xFFFF0000u|(uint)column<<8|(uint)row;
                if(seen.Add(next) && Load(files,next) is {} g)found.Add((next,new((column-Column(block))*Size,(row-Row(block))*Size,0),g));
            }
        }
        if(whole)return Own(files,block,found,others);
        if(found.Count<=complete)return found;
        // Blocks from here to the edge of what could be shown, with their distance in blocks.
        var around=new Dictionary<(int X,int Y),(uint Block,Ground Ground)>();
        for(int x=-far;x<=far;x++)for(int y=-far;y<=far;y++){
            int column=Column(block)+x,row=Row(block)+y;if(column is <0 or >255 || row is <0 or >255)continue;
            var id=block&0xFFFF0000u|(uint)column<<8|(uint)row;if(Load(files,id) is {} g)around[(x,y)]=(id,g);
        }
        bool Busy(uint b){
            if(!files.Cell(b>>16&0xF).HasFile(b))return false;
            var info=LandblockInfo.Load(files.Cell(b>>16&0xF),files.Master,b);
            return (info.Links?.Count??0)+(info.Entities?.Count(e=>e.EntityType.ToString()=="PatrolPoint")??0)>=events;
        }
        var shown=around.Keys.Where(k=>Math.Abs(k.X)<=near && Math.Abs(k.Y)<=near).ToHashSet();var follow=new Queue<(int X,int Y)>([(0,0)]);var done=new HashSet<(int,int)>{(0,0)};
        while(follow.TryDequeue(out var k))
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++){
                var next=(X:k.X+x,Y:k.Y+y);if(!around.TryGetValue(next,out var a))continue;
                shown.Add(next);if(done.Add(next) && Busy(a.Block))follow.Enqueue(next);
            }
        return shown.OrderBy(k=>k!=(0,0)).ThenBy(k=>k).Select(k=>(around[k].Block,new Vector3(k.X*Size,k.Y*Size,0),around[k].Ground)).ToList();
    }
}
