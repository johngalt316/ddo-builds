#nullable disable
// Builds the map of one dungeon block from an installed DDO client. Read-only on the game folder.
// The exporter and the Unbalanced plugin both compile this file. The result contains game assets:
// keep it on the player's PC, never commit, upload or deploy it.
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using VoK.Sdk.Common;
using VoK.Sdk.Dat;
using VoK.Sdk.Enums;
using VoK.Sdk.Properties;

namespace DungeonMaps;

internal sealed class GameFiles
{
    public readonly string Folder;
    public readonly IPropertyMaster Master;
    public readonly IDatFile Logic,General,Meshes;
    public readonly IDatFile[] Surfaces;
    readonly IDatFile[] cells=new IDatFile[5];
    public GameFiles(string folder,IPropertyMaster master=null)
    {
        Folder=folder;Master=master??PropertyMasterFactory.GetPropertyMaster(VoK.Sdk.GameId.DDO,folder);
        Logic=Open("client_gamelogic");General=Open("client_general");Meshes=Open("client_mesh");
        Surfaces=[Open("client_surface"),Open("client_highres")];
    }
    IDatFile Open(string name)=>DatFactory.LoadDatFile(Path.Combine(Folder,name+".dat"));
    public IDatFile Cell(uint region)=>region is >=1 and <=4?cells[region]??=Open("client_cell_"+region):throw new InvalidDataException("Unknown region");
    // Changes when the game updates.
    public long Stamp=>new[]{"client_gamelogic","client_mesh","client_cell_1","client_cell_2","client_cell_3","client_cell_4"}
        .Max(n=>File.GetLastWriteTimeUtc(Path.Combine(Folder,n+".dat")).Ticks);
}

// Textures repeat across dungeons and are most of a map's size, so a folder of maps stores each one once.
internal interface ITextureStore { bool Has(string key); void Save(string key,object texture); }

// The block has no rooms, and is an explorer zone or has no ground either.
internal sealed class OutdoorArea():Exception("Explorer zones are not supported yet.");

internal static class MapBuilder
{
    // Raise when the file format or the contents change, so older maps are built again.
    public const int Format=2;
    // Set to map explorer zones too, each one whole. Holds the areas that have maps of their own.
    public static IReadOnlySet<int> Zones;
    public static string Slug(string title)=>Regex.Replace(title.ToLowerInvariant().Replace("'",""),"[^a-z0-9]+","-").Trim('-');
    public static string Build(GameFiles files,Quest quest,uint did,Stream output,TextWriter log,int threads,CancellationToken cancel,ITextureStore store,Vector3? standing,out string[] blocks)
    {
        var (title,entranceName)=(quest.Title,quest.Destination);var (master,logic,general,meshes,surfaces)=(files.Master,files.Logic,files.General,files.Meshes,files.Surfaces);
        var block=LandblockInfo.Load(files.Cell(did>>16&0xF),master,did);
        if(block==null || !(block.Cells?.Count>0) && !((!quest.Zone || Zones!=null) && Ground.Load(files,did)!=null))throw new OutdoorArea();
        // Small blocks can lack any of these lists.
        List<(uint Block,Vector3 Shift,Ground Ground,LandblockInfo Info)> Load(uint id)=>Ground.Area(files,id,quest.Zone?Zones:null).Select(a=>(a.Block,a.Shift,a.Ground,a.Block==did?block:files.Cell(id>>16&0xF).HasFile(a.Block)?LandblockInfo.Load(files.Cell(id>>16&0xF),master,a.Block):null)).ToList();
        (Vector3 Min,Vector3 Max) Extent(IEnumerable<(uint Block,Vector3 Shift,Ground Ground,LandblockInfo Info)> list)
        {
            var points=list.SelectMany(a=>(a.Info?.Cells??[]).Select(c=>(c.Value.Position?.Offset??default)+a.Shift).Concat(a.Ground==null?[]:a.Ground.Points.Select(p=>p+a.Shift))).ToList();
            return points.Count==0?default:(points.Aggregate(Vector3.Min),points.Aggregate(Vector3.Max));
        }
        var area=Load(did);var sections=new List<object>();
        // Sections reached by teleport have no true position beside the first, so line them up to the east.
        var main=Extent(area);var east=main.Max.X;
        foreach(var id in quest.Sections){
            if(area.Any(a=>a.Block==id))continue;
            var part=Load(id).Where(p=>!area.Any(a=>a.Block==p.Block)).ToList();if(!part.Any(p=>p.Info?.Cells?.Count>0 || p.Ground!=null))continue;
            var (lo,hi)=Extent(part);var move=new Vector3(MathF.Round(east+90-lo.X),MathF.Round(main.Min.Y-lo.Y),MathF.Round(main.Min.Z-lo.Z));east+=90+hi.X-lo.X;
            foreach(var p in part){area.Add((p.Block,p.Shift+move,p.Ground,p.Info));sections.Add(new {block=p.Block.ToString("X8"),shift=new[]{p.Shift.X+move.X,p.Shift.Y+move.Y,move.Z}});}
        }
        blocks=area.Count>1?area.Select(a=>a.Block.ToString("X8")).ToArray():null;
        var linksInBlock=area.SelectMany(a=>a.Info?.Links??[]).ToList();var weeniesInBlock=area.SelectMany(a=>a.Info?.Weenies??[]).ToList();
        var entitiesInBlock=block.Entities??[];
        // Rooms are numbered within a block. The first block keeps its own numbers.
        var cellsInArea=area.SelectMany((a,n)=>(a.Info?.Cells??[]).Select(c=>(Key:(uint)n<<24|c.Key,Cell:c.Value,Tag:(uint)n<<24,a.Shift))).ToList();
        uint U(byte[] b,int o)=>BitConverter.ToUInt32(b,o);
        float R(float x)=>MathF.Round(x,4);
        string B64<T>(T[] data) where T:struct=>Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()));

        // Visual (47) -> appearance (1F) -> setup (04). SDK 5.4.1 cannot parse some visuals, so follow the ids directly.
        uint SetupId(uint visual)
        {
            for(int depth=0;depth<8;depth++){
                var next=U(logic.GetFileContents(visual),12);
                if(next>>24==0x1F){
                    var b=general.GetFileContents(next);
                    for(int o=8;o+4<=b.Length;o++)if(U(b,o)>>24==4 && general.HasFile(U(b,o)))return U(b,o);
                    throw new InvalidDataException($"No setup in {next:X8}");
                }
                visual=next;
            }
            throw new InvalidDataException("Visual loop");
        }

        var materials=new Dictionary<uint,object>();var textures=new Dictionary<string,object>();var warnings=new List<string>();
        void Material(uint id)
        {
            if(materials.ContainsKey(id))return;
            string texture=null;float[] color=null;bool twoSided=false;uint shader=0;
            try{
                var instance=MaterialInstance.Load(general,id);
                shader=instance.RenderMaterialDid;
                foreach(var m in instance.Modifiers)foreach(var p in MaterialModifier.Load(general,m).MaterialProperties){
                    if(p.MaterialPropertyName=="DiffuseMap" && p.TextureDid is uint t)texture=Texture(t);
                    if(p.MaterialPropertyName=="DoubleSided")twoSided=p.BoolId==1;
                    if(p.MaterialPropertyName=="DiffuseColor")color=[p.ColorRed??1,p.ColorGreen??1,p.ColorBlue??1,p.ColorAlpha??1];
                }
            }catch(Exception e){warnings.Add($"material {id:X8}: {e.Message}");}
            materials[id]=new {texture,color,twoSided,shader=shader.ToString("X8")};
        }
        string Texture(uint id)
        {
            var key=id.ToString("X8");
            if(textures.ContainsKey(key))return key;
            if(store?.Has(key)==true){textures[key]=null;return key;}
            var levels=new List<object>();string format=null;
            foreach(var s in RenderTexture.Load(general,id).SurfaceDids){
                var file=surfaces.FirstOrDefault(x=>x.HasFile(s));if(file==null)continue;
                var b=file.GetFileContents(s);int w=(int)U(b,8),h=(int)U(b,12),size=(int)U(b,20);
                var code=System.Text.Encoding.ASCII.GetString(b,16,4);
                if(!code.StartsWith("DXT")){
                    var stride=U(b,16) switch {20=>3,21=>4,_=>0};
                    if(stride==0){warnings.Add($"texture {key}: format {U(b,16):X}");return null;}
                    if(w>512 || h>512)continue;
                    var rgba=new byte[w*h*4]; // Stored as BGR or BGRA.
                    for(int i=0;i<w*h;i++){int o=24+i*stride;rgba[i*4]=b[o+2];rgba[i*4+1]=b[o+1];rgba[i*4+2]=b[o];rgba[i*4+3]=stride==4?b[o+3]:(byte)255;}
                    format="RGBA";levels.Add(new {w,h,data=Convert.ToBase64String(rgba)});break;
                }
                if(format!=null && code!=format)break;
                format=code;
                if(w>512 || h>512)continue;
                levels.Add(new {w,h,data=Convert.ToBase64String(b,24,size)});
            }
            if(levels.Count==0){warnings.Add($"texture {key}: no surface");return null;}
            var texture=new {format,levels};
            if(store==null)textures[key]=texture;else{store.Save(key,texture);textures[key]=null;} // Null means it is in the store.
            return key;
        }
        var shapes=new Dictionary<string,List<Vector3[]>>();
        object Mesh(RenderMesh mesh,string key)
        {
            var parts=new List<object>();var shape=shapes[key]=[];
            if(mesh?.Fragments?.Count>0)foreach(var b in mesh.Fragments[0].Batches){ // Fragment 0 is the full-detail model.
                var v=mesh.VertexArray[(int)b.VertexArrayIndex].Vertices;var t=mesh.Indices[(int)b.IndexArrayIndex];
                var material=mesh.MaterialDids[(int)b.MaterialIndex];Material(material);
                foreach(var x in t)shape.Add([v[x.a1].Position??default,v[x.a2].Position??default,v[x.a3].Position??default]);
                parts.Add(new {material=material.ToString(),
                    position=B64(v.SelectMany(p=>{var a=p.Position??default;return new[]{a.X,a.Y,a.Z};}).ToArray()),
                    normal=v[0].Normal==null?null:B64(v.SelectMany(p=>{var a=p.Normal??Vector3.UnitZ;return new[]{a.X,a.Y,a.Z};}).ToArray()),
                    uv=v[0].UVMap?.Count>0?B64(v.SelectMany(p=>new[]{p.UVMap[0].U,p.UVMap[0].V}).ToArray()):null,
                    index=B64(t.SelectMany(x=>new[]{x.a1,x.a2,x.a3}).ToArray())});
            }
            return parts;
        }

        // Rooms, grouped by which are connected to each other.
        var parent=cellsInArea.ToDictionary(c=>c.Key,c=>c.Key);
        uint Root(uint k){while(parent[k]!=k)k=parent[k]=parent[parent[k]];return k;}
        foreach(var (k,c,tag,_) in cellsInArea)foreach(var n in c.Neighbors??[])if(parent.ContainsKey(tag|n.NeighborIndex))parent[Root(k)]=Root(tag|n.NeighborIndex);
        var models=new Dictionary<string,object>();var boxes=new Dictionary<uint,(Vector3 Min,Vector3 Max)>();var bounds=new List<(uint Group,Vector3 Min,Vector3 Max)>();
        var rooms=new List<object>();var roomIds=new List<uint>();var collision=new List<Vector3[]>();var ladders=new List<Ladder>();var solid=new HashSet<string>();
        void Collide(string key,Vector3 p,Quaternion q,Vector3 s){foreach(var t in shapes[key])collision.Add([..t.Select(v=>Vector3.Transform(v*s,q)+p)]);}
        foreach(var (k,c,_,shift) in cellsInArea){
            cancel.ThrowIfCancellationRequested();
            var key="c"+c.CellMeshId.ToString("X8");
            try{
                if(!models.ContainsKey(key)){
                    var m=new CellMesh(new BinaryReader(new MemoryStream(general.GetFileContents(c.CellMeshId))),master);
                    models[key]=Mesh(m.RenderMesh,key);
                    var points=(m.Vertices?.Count>0?m.Vertices:m.RenderMesh.VertexArray.SelectMany(a=>a.Vertices).Select(a=>a.Position.Value)).ToList();
                    boxes[c.CellMeshId]=(points.Aggregate(Vector3.Min),points.Aggregate(Vector3.Max));
                }
                var o=(c.Position?.Offset??Vector3.Zero)+shift;var q=c.Position?.Rotation??Quaternion.Identity;var box=boxes[c.CellMeshId];
                var a=Vector3.Transform(box.Min,q)+o;var z=Vector3.Transform(box.Max,q)+o;
                roomIds.Add(k);bounds.Add((Root(k),Vector3.Min(a,z),Vector3.Max(a,z)));
                Collide(key,o,q,Vector3.One);
                rooms.Add(new {id=k,g=Root(k),m=key,p=new[]{R(o.X),R(o.Y),R(o.Z)},q=new[]{q.X,q.Y,q.Z,q.W}});
            }catch(Exception e){warnings.Add($"room {k:X}: {e.Message}");}
        }
        // The names of the game's own ground textures are not known, so slopes are rock coloured and the rest is earth.
        var outdoors=new List<(Vector3 Min,Vector3 Max)>();
        foreach(var (id,shift,ground,_) in area){
            if(ground==null)continue;
            materials[1]=new {texture=(string)null,color=new[]{.42f,.38f,.27f,1f},twoSided=true,shader="ground"};
            materials[2]=new {texture=(string)null,color=new[]{.40f,.36f,.31f,1f},twoSided=true,shader="ground"};
            var key="g"+id.ToString("X8");shapes[key]=ground.Triangles.Select(t=>t.Select(i=>ground.Points[i]).ToArray()).ToList();
            var position=B64(ground.Points.SelectMany(v=>new[]{v.X,v.Y,v.Z}).ToArray());var normal=B64(ground.Normals.SelectMany(v=>new[]{v.X,v.Y,v.Z}).ToArray());
            models[key]=ground.Triangles.GroupBy(t=>Vector3.Normalize(Vector3.Cross(ground.Points[t[1]]-ground.Points[t[0]],ground.Points[t[2]]-ground.Points[t[0]])).Z>.75f?"1":"2")
                .Select(g=>new {material=g.Key,position,normal,uv=(string)null,index=B64(g.SelectMany(t=>t).ToArray())}).ToList();
            Collide(key,shift,Quaternion.Identity,Vector3.One);
            rooms.Add(new {id=0x80000000u|id&0xFFFF,g=0u,m=key,p=new[]{shift.X,shift.Y,shift.Z},q=new[]{0f,0f,0f,1f}});
            var used=ground.Triangles.SelectMany(t=>t).Select(i=>ground.Points[i]).ToList();
            outdoors.Add((used.Aggregate(Vector3.Min)+shift,used.Aggregate(Vector3.Max)+shift+new Vector3(0,0,30)));
        }
        uint Group(Vector3 p)
        {
            uint best=0;float distance=float.MaxValue;
            foreach(var b in bounds){var d=Vector3.Distance(p,Vector3.Clamp(p,b.Min,b.Max));if(d<distance){distance=d;best=b.Group;}}
            return best;
        }
        var scales=new Dictionary<ulong,Vector3>();var details=weeniesInBlock.Where(w=>w.Properties!=null).GroupBy(w=>w.EntityId).ToDictionary(w=>w.Key,w=>w.First().Properties);
        foreach(var w in weeniesInBlock)if(w.Properties?.GetProperty((uint)DdoProperty.Render_AdjustableScale) is IVectorProperty {VectorValue:{} s})scales[w.EntityId]=s;
        var lights=new List<object>();
        int[] Argb(IProperty p){var n=uint.TryParse(p?.ToString()?.Split(": ").Last(),out var v)?v:0xFFFFFFFF;return [(int)(n>>16&255),(int)(n>>8&255),(int)(n&255)];}
        var objects=new List<object>();var visuals=new Dictionary<uint,string>();
        foreach(var (e,shift) in area.SelectMany(a=>(a.Info?.Entities??[]).Where(e=>e.Offset!=null).Select(e=>(e,a.Shift)))){
            cancel.ThrowIfCancellationRequested();
            var type=e.EntityType.ToString();var p=e.Offset.Value+shift;var q=e.Rotation??Quaternion.Identity;string model=null;
            if(type=="Physics" && e.VisualDescId is uint visual){
                if(!visuals.TryGetValue(visual,out model)){
                    try{
                        var setup=Setup.Load(general,SetupId(visual),master);var id=setup.RenderMeshIds.FirstOrDefault(x=>x!=0);
                        if(id!=0){if(setup.PhysicsMeshId!=0)solid.Add("m"+id.ToString("X8"));model="m"+id.ToString("X8");if(!models.ContainsKey(model))models[model]=Mesh(RenderMesh.Load(meshes,id),model);}
                    }catch(Exception x){warnings.Add($"object {e.Name}: {x.Message}");}
                    visuals[visual]=model;
                }
            }
            var scale=scales.GetValueOrDefault(e.EntityId??0,e.Scale??Vector3.One);
            var extra=details.GetValueOrDefault(e.EntityId??0);
            if(model!=null && Regex.Match(e.Name??"",@"^int_clim_ladder.*_(\d+)m") is {Success:true} rung)ladders.Add(new(p,int.Parse(rung.Groups[1].Value)));
            else if(model!=null && solid.Contains(model) && !Regex.IsMatch(e.Name??"","invisible|cullobject") && extra?.GetProperty((uint)DdoProperty.Physics_NoPhysics)==null)Collide(model,p,q,scale);
            if(type=="Light" && extra!=null){
                var tint=extra.GetProperty((uint)DdoProperty.LightDiffuse) is IColorProperty c?new[]{(int)c.Red,(int)c.Green,(int)c.Blue}:Argb(extra.GetProperty((uint)DdoProperty.LightDiffuse));
                lights.Add(new {p=new[]{R(p.X),R(p.Y),R(p.Z)},c=tint,r=(extra.GetProperty((uint)DdoProperty.LightRange) as IFloatProperty)?.FloatValue??20,
                    i=(extra.GetProperty((uint)DdoProperty.LightDiffuseIntensity) as IWaveFormProperty)?.Base??1});
                continue;
            }
            objects.Add(new {id=(e.EntityId??0).ToString("X"),t=type,n=e.Name,g=Group(p),m=model,p=new[]{R(p.X),R(p.Y),R(p.Z)},q=new[]{q.X,q.Y,q.Z,q.W},s=new[]{scale.X,scale.Y,scale.Z}});
        }
        // The client names spawned objects only through their links. It holds no spawn position for them.
        var names=new Dictionary<ulong,string>();
        foreach(var l in linksInBlock)if(Regex.Match(l.Name??"",@"^Link \[(.+?)\] to \[(.+?)\] type") is {Success:true} m){names[l.OutputId]=m.Groups[1].Value;names.TryAdd(l.InputId,m.Groups[2].Value);}
        var links=linksInBlock.Select(l=>new {n=l.Name,a=l.InputId.ToString("X"),b=l.OutputId.ToString("X")});
        var begin=entitiesInBlock.FirstOrDefault(e=>e.Name!=null && e.Name.Equals(entranceName,StringComparison.OrdinalIgnoreCase))?.Offset??standing??throw new InvalidDataException("No entrance in this block");
        var slot=roomIds.Select((k,n)=>(k,n)).ToDictionary(x=>x.k,x=>x.n);
        var openings=cellsInArea.SelectMany(c=>(c.Cell.Neighbors??[]).Select(n=>(A:c.Key,B:c.Tag|(uint)n.NeighborIndex))).Where(x=>slot.ContainsKey(x.A) && slot.ContainsKey(x.B)).Select(x=>(slot[x.A],slot[x.B])).Distinct().ToList();
        // Routes across a very large area would be most of the file.
        var nav=area.Count>100?new NavGraph([],[],[],1,0,0,0):Navigation.Build(collision,bounds.Select(b=>(b.Min,b.Max)).ToList(),openings,ladders,begin,log,threads,cancel,outdoors);
        var data=new {title,quest=new {quest.Normal,quest.Hard,quest.Elite,quest.Epic,quest.EpicHard,quest.EpicElite,quest.Objectives},lights,
            nav=new {nodes=B64(nav.Nodes),links=B64(nav.Links),extra=B64(nav.Extra),nav.Step,origin=new[]{nav.X,nav.Y,nav.Z}},block=did.ToString("X8"),area=blocks,sections=sections.Count>0?sections:null,entrance=entranceName,rooms,objects,models,materials=materials.ToDictionary(x=>x.Key.ToString(),x=>x.Value),textures,
            names=names.ToDictionary(x=>x.Key.ToString("X"),x=>x.Value),links};
        cancel.ThrowIfCancellationRequested();
        JsonSerializer.Serialize(output,data);
        foreach(var g in bounds.GroupBy(b=>b.Group).OrderByDescending(x=>x.Count()))log.WriteLine($"  group {g.Key:X}: {g.Count()} rooms {g.Select(b=>b.Min).Aggregate(Vector3.Min)} to {g.Select(b=>b.Max).Aggregate(Vector3.Max)}");
        foreach(var w in warnings)log.WriteLine("  warning: "+w);
        return $"{roomIds.Count}/{cellsInArea.Count} rooms, {outdoors.Count} blocks of ground, {objects.Count} objects, {models.Count} models, {materials.Count} materials, {textures.Count} textures, {lights.Count} lights, {quest.Objectives.Count} objectives";
    }
}
