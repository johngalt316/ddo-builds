#nullable disable
using System.Numerics;

namespace DungeonMaps;

internal record Ladder(Vector3 Bottom,float Height);
internal record NavGraph(short[] Nodes,int[] Links,int[] Extra,float Step,float X,float Y,float Z);

// Builds a walkable grid from floors and walls. Doors are not in the client data, so closed doors are not known.
internal static class Navigation
{
    const float Grid=1.25f,Climb=1.6f,Drop=60,Bucket=2.5f;
    public static NavGraph Build(List<Vector3[]> triangles,List<(Vector3 Min,Vector3 Max)> rooms,List<(int A,int B)> openings,List<Ladder> ladders,Vector3 start,TextWriter log,int threads,CancellationToken cancel,List<(Vector3 Min,Vector3 Max)> outdoors=null)
    {
        var spaces=rooms.Concat(outdoors??[]).ToList(); // Open ground has no openings to join, so it is not a room.
        var min=spaces.Select(r=>r.Min).Aggregate(Vector3.Min)-new Vector3(.37f,.41f,0);var max=spaces.Select(r=>r.Max).Aggregate(Vector3.Max);
        int width=(int)((max.X-min.X)/Grid)+2,height=(int)((max.Y-min.Y)/Grid)+2;
        var walls=new Dictionary<(int,int),List<int>>();var floors=new List<float>[width*height];
        for(int i=0;i<triangles.Count;i++){
            var (a,b,c)=(triangles[i][0],triangles[i][1],triangles[i][2]);var lo=Vector3.Min(a,Vector3.Min(b,c));var hi=Vector3.Max(a,Vector3.Max(b,c));
            for(int x=(int)MathF.Floor(lo.X/Bucket);x<=(int)MathF.Floor(hi.X/Bucket);x++)for(int y=(int)MathF.Floor(lo.Y/Bucket);y<=(int)MathF.Floor(hi.Y/Bucket);y++){
                if(!walls.TryGetValue((x,y),out var list))walls[(x,y)]=list=[];
                list.Add(i);
            }
            var normal=Vector3.Normalize(Vector3.Cross(b-a,c-a));if(!(normal.Z>.6f))continue;
            for(int x=Math.Max(0,(int)MathF.Ceiling((lo.X-min.X)/Grid));x<width && min.X+x*Grid<=hi.X;x++)for(int y=Math.Max(0,(int)MathF.Ceiling((lo.Y-min.Y)/Grid));y<height && min.Y+y*Grid<=hi.Y;y++){
                float px=min.X+x*Grid,py=min.Y+y*Grid;
                float Side(Vector3 p,Vector3 q)=>(q.X-p.X)*(py-p.Y)-(q.Y-p.Y)*(px-p.X);
                if(Side(a,b)<-1e-3f || Side(b,c)<-1e-3f || Side(c,a)<-1e-3f)continue;
                (floors[y*width+x]??=[]).Add(a.Z-(normal.X*(px-a.X)+normal.Y*(py-a.Y))/normal.Z);
            }
        }
        var points=new List<Vector3>();var columns=new int[width*height+1];
        for(int k=0;k<floors.Length;k++){
            columns[k]=points.Count;if(floors[k]==null)continue;
            var p=new Vector3(min.X+k%width*Grid,min.Y+k/width*Grid,0);var last=float.MaxValue;
            foreach(var z in floors[k].OrderDescending()){
                if(last-z<.6f)continue;
                p.Z=z;var body=p+Vector3.UnitZ;
                if(spaces.Any(r=>body.X>=r.Min.X-.1f && body.X<=r.Max.X+.1f && body.Y>=r.Min.Y-.1f && body.Y<=r.Max.Y+.1f && body.Z>=r.Min.Z-.1f && body.Z<=r.Max.Z+1)){points.Add(p);last=z;}
            }
        }
        columns[^1]=points.Count;
        bool Blocked(Vector3 a,Vector3 b)
        {
            var d=b-a;var seen=new HashSet<(int,int)>();
            foreach(var q in new[]{a,(a+b)/2,b}){
                var key=((int)MathF.Floor(q.X/Bucket),(int)MathF.Floor(q.Y/Bucket));if(!seen.Add(key) || !walls.TryGetValue(key,out var list))continue;
                foreach(var i in list){
                    var t=triangles[i];var e1=t[1]-t[0];var e2=t[2]-t[0];var h=Vector3.Cross(d,e2);var det=Vector3.Dot(e1,h);if(MathF.Abs(det)<1e-7f)continue;
                    var s=a-t[0];var u=Vector3.Dot(s,h)/det;if(u<0 || u>1)continue;var w=Vector3.Cross(s,e1);var v=Vector3.Dot(d,w)/det;if(v<0 || u+v>1)continue;
                    var m=Vector3.Dot(e2,w)/det;if(m>=0 && m<=1)return true;
                }
            }
            return false;
        }
        var links=new int[points.Count*4];Array.Fill(links,-1);var drops=new System.Collections.Concurrent.ConcurrentBag<(int A,int B)>();
        Parallel.For(0,floors.Length,new ParallelOptions{MaxDegreeOfParallelism=threads,CancellationToken=cancel},k=>{
            for(int n=columns[k];n<columns[k+1];n++)for(int side=0;side<4;side++){
                int x=k%width+(side==0?1:side==2?-1:0),y=k/width+(side==1?1:side==3?-1:0);if(x<0 || y<0 || x>=width || y>=height)continue;
                var p=points[n];int next=-1,fall=-1;var c=y*width+x;
                for(int o=columns[c];o<columns[c+1];o++){ // Highest first.
                    var dz=points[o].Z-p.Z;
                    if(MathF.Abs(dz)<=Climb){if(next<0 || MathF.Abs(dz)<MathF.Abs(points[next].Z-p.Z))next=o;}
                    else if(dz<0 && dz>-Drop && fall<0)fall=o;
                }
                if(next>=0){var a=p+Vector3.UnitZ*1.1f;if(!Blocked(a,points[next]+Vector3.UnitZ*1.1f))links[n*4+side]=next;}
                else if(fall>=0){var a=p+Vector3.UnitZ*1.1f;if(!Blocked(a,new Vector3(points[fall].X,points[fall].Y,a.Z)))drops.Add((n,fall));}
            }
        });
        int Near(Vector3 p,float flat,float up)
        {
            int best=-1;var score=float.MaxValue;
            for(int i=0;i<points.Count;i++){var d=points[i]-p;var xy=MathF.Sqrt(d.X*d.X+d.Y*d.Y);if(xy>flat || MathF.Abs(d.Z)>up)continue;var s=xy+MathF.Abs(d.Z)*2;if(s<score){score=s;best=i;}}
            return best;
        }
        var extra=drops.Select(d=>(d.A,d.B,Kind:0)).ToList();int climbs=0;
        foreach(var l in ladders){
            int low=Near(l.Bottom,3.5f,3),high=Near(l.Bottom+Vector3.UnitZ*l.Height,4,3);
            if(low<0 || high<0 || low==high){log.WriteLine($"  ladder at {l.Bottom} could not be joined");continue;}
            extra.Add((low,high,1));extra.Add((high,low,1));climbs++;
        }
        // Regions with no walkable link still share an opening between rooms: a ladder, lift, door or jump that the
        // client does not place. Each room gets a hub so a route can pass through and the page can say so.
        var region=Enumerable.Range(0,points.Count).ToArray();
        int Root(int x){while(region[x]!=x)x=region[x]=region[region[x]];return x;}
        for(int i=0;i<links.Length;i++)if(links[i]>=0)region[Root(i/4)]=Root(links[i]);
        var size=new int[points.Count];for(int i=0;i<points.Count;i++)size[Root(i)]++;
        var hub=points.Count;
        for(int k=0;k<rooms.Count;k++){
            var (lo,hi)=rooms[k];var centre=(lo+hi)/2;var nearest=new Dictionary<int,(int Point,float Distance)>();
            for(int x=Math.Max(0,(int)((lo.X-min.X)/Grid));x<width && min.X+x*Grid<=hi.X;x++)for(int y=Math.Max(0,(int)((lo.Y-min.Y)/Grid));y<height && min.Y+y*Grid<=hi.Y;y++)
                for(int c=y*width+x,o=columns[c];o<columns[c+1];o++){
                    if(points[o].Z<lo.Z-.5f || points[o].Z>hi.Z+.5f || size[Root(o)]<12)continue;
                    var d=Vector3.Distance(points[o],centre);if(!nearest.TryGetValue(Root(o),out var was) || d<was.Distance)nearest[Root(o)]=(o,d);
                }
            foreach(var p in nearest.Values){extra.Add((p.Point,hub+k,2));extra.Add((hub+k,p.Point,2));}
        }
        foreach(var (a,b) in openings){extra.Add((hub+a,hub+b,2));extra.Add((hub+b,hub+a,2));}
        points.AddRange(rooms.Select(r=>(r.Min+r.Max)/2));
        Array.Resize(ref links,points.Count*4);Array.Fill(links,-1,hub*4,rooms.Count*4);
        var outgoing=extra.ToLookup(e=>e.A,e=>e.B);var keep=new int[points.Count];Array.Fill(keep,-1);var order=new List<int>();
        var first=Near(start,6,6);if(first<0)first=Near(start,1e6f,1e6f);if(first<0)throw new InvalidDataException("No floor found");
        int Reach(bool useOpenings)
        {
            Array.Fill(keep,-1);order.Clear();keep[first]=0;order.Add(first);
            for(int i=0;i<order.Count;i++){
                var p=order[i];
                void Visit(int m){if(m>=0 && keep[m]<0){keep[m]=order.Count;order.Add(m);}}
                for(int s=0;s<4;s++)Visit(links[p*4+s]);
                foreach(var m in outgoing[p])if(useOpenings || m<hub)Visit(m);
            }
            return order.Count;
        }
        log.WriteLine($"  reachable on foot from the entrance: {Reach(false):N0} points");Reach(true);
        log.WriteLine($"  reachable including openings: {order.Count:N0} of {points.Count:N0}, ladders joined {climbs}/{ladders.Count}");
        return new(order.SelectMany(i=>new[]{(short)MathF.Round((points[i].X-min.X)/Grid),(short)MathF.Round((points[i].Y-min.Y)/Grid),(short)MathF.Round((points[i].Z-min.Z)*20)}).ToArray(),
            order.SelectMany(i=>Enumerable.Range(0,4).Select(s=>links[i*4+s]<0?-1:keep[links[i*4+s]])).ToArray(),
            extra.Where(e=>keep[e.A]>=0 && keep[e.B]>=0).SelectMany(e=>new[]{keep[e.A],keep[e.B],e.Kind}).ToArray(),Grid,min.X,min.Y,min.Z);
    }
}
