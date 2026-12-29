// Reads one dungeon block from an installed DDO client and writes a local data file for index.html.
// Read-only on the game folder. The output contains game assets: keep it local, never commit or deploy it.
// Usage: dotnet run -- "The Pit"   or   dotnet run -- --find "pit"
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using VoK.Sdk.Common;
using VoK.Sdk.Dat;
using VoK.Sdk.Enums;
using VoK.Sdk.Properties;

const string installed=@"C:\Program Files (x86)\StandingStoneGames\Dungeons & Dragons Online";
bool find=args.FirstOrDefault()=="--find";var words=find?args[1..]:args;
if(words.Length<1){Console.Error.WriteLine("Usage: [--find] <quest name> [game folder]");return 2;}
var game=words.Length>1?words[1]:installed;var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
var log=Console.Out;Console.SetOut(TextWriter.Null); // The SDK prints debugging text.
var master=PropertyMasterFactory.GetPropertyMaster(VoK.Sdk.GameId.DDO,game);
var matches=Quests.Find(words[0],game,Path.Combine(root,"exporter","obj"),master,log);
if(find){
    foreach(var q in matches.OrderBy(q=>q.Title))log.WriteLine($"{q.Title}  level {q.Normal}  {q.Destination}  {(q.Blocks.Length>0?string.Join(",",q.Blocks.Select(b=>b.ToString("X8"))):"no block found")}");
    return 0;
}
var quest=matches.Where(q=>q.Title.Equals(words[0],StringComparison.OrdinalIgnoreCase)).OrderByDescending(q=>q.Blocks.Length>0).FirstOrDefault();
if(quest==null || quest.Blocks.Length==0){log.WriteLine($"No map found for \"{words[0]}\". Try --find with part of the name.");return 1;}
var (title,entranceName,did)=(quest.Title,quest.Destination,quest.Blocks[0]);
var slug=Regex.Replace(title.ToLowerInvariant().Replace("'",""),"[^a-z0-9]+","-").Trim('-');var output=Path.Combine(root,"data",slug+".js");
IDatFile Open(string name)=>DatFactory.LoadDatFile(Path.Combine(game,name+".dat"));
var region=did>>16&0xF;
var logic=Open("client_gamelogic");var general=Open("client_general");var meshes=Open("client_mesh");
var surfaces=new[]{Open("client_surface"),Open("client_highres")};
var block=LandblockInfo.Load(Open("client_cell_"+region),master,did);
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
    textures[key]=new {format,levels};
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
var parent=block.Cells.Keys.ToDictionary(k=>k,k=>k);
uint Root(uint k){while(parent[k]!=k)k=parent[k]=parent[parent[k]];return k;}
foreach(var (k,c) in block.Cells)foreach(var n in c.Neighbors??[])if(parent.ContainsKey(n.NeighborIndex))parent[Root(k)]=Root(n.NeighborIndex);
var models=new Dictionary<string,object>();var boxes=new Dictionary<uint,(Vector3 Min,Vector3 Max)>();var bounds=new List<(uint Group,Vector3 Min,Vector3 Max)>();
var rooms=new List<object>();var roomIds=new List<uint>();var collision=new List<Vector3[]>();var ladders=new List<Ladder>();var solid=new HashSet<string>();
void Collide(string key,Vector3 p,Quaternion q,Vector3 s){foreach(var t in shapes[key])collision.Add([..t.Select(v=>Vector3.Transform(v*s,q)+p)]);}
foreach(var (k,c) in block.Cells){
    var key="c"+c.CellMeshId.ToString("X8");
    try{
        if(!models.ContainsKey(key)){
            var m=new CellMesh(new BinaryReader(new MemoryStream(general.GetFileContents(c.CellMeshId))),master);
            models[key]=Mesh(m.RenderMesh,key);
            var points=(m.Vertices?.Count>0?m.Vertices:m.RenderMesh.VertexArray.SelectMany(a=>a.Vertices).Select(a=>a.Position.Value)).ToList();
            boxes[c.CellMeshId]=(points.Aggregate(Vector3.Min),points.Aggregate(Vector3.Max));
        }
        var o=c.Position?.Offset??Vector3.Zero;var q=c.Position?.Rotation??Quaternion.Identity;var box=boxes[c.CellMeshId];
        var a=Vector3.Transform(box.Min,q)+o;var z=Vector3.Transform(box.Max,q)+o;
        roomIds.Add(k);bounds.Add((Root(k),Vector3.Min(a,z),Vector3.Max(a,z)));
        Collide(key,o,q,Vector3.One);
        rooms.Add(new {id=k,g=Root(k),m=key,p=new[]{R(o.X),R(o.Y),R(o.Z)},q=new[]{q.X,q.Y,q.Z,q.W}});
    }catch(Exception e){warnings.Add($"room {k:X}: {e.Message}");}
}
uint Group(Vector3 p)
{
    uint best=0;float distance=float.MaxValue;
    foreach(var b in bounds){var d=Vector3.Distance(p,Vector3.Clamp(p,b.Min,b.Max));if(d<distance){distance=d;best=b.Group;}}
    return best;
}
var scales=new Dictionary<ulong,Vector3>();var details=block.Weenies.Where(w=>w.Properties!=null).GroupBy(w=>w.EntityId).ToDictionary(w=>w.Key,w=>w.First().Properties);
foreach(var w in block.Weenies)if(w.Properties?.GetProperty((uint)DdoProperty.Render_AdjustableScale) is IVectorProperty {VectorValue:{} s})scales[w.EntityId]=s;
var lights=new List<object>();
int[] Argb(IProperty p){var n=uint.TryParse(p?.ToString()?.Split(": ").Last(),out var v)?v:0xFFFFFFFF;return [(int)(n>>16&255),(int)(n>>8&255),(int)(n&255)];}
var objects=new List<object>();var visuals=new Dictionary<uint,string>();
foreach(var e in block.Entities.Where(e=>e.Offset!=null)){
    var type=e.EntityType.ToString();var p=e.Offset.Value;var q=e.Rotation??Quaternion.Identity;string model=null;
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
foreach(var l in block.Links)if(Regex.Match(l.Name??"",@"^Link \[(.+?)\] to \[(.+?)\] type") is {Success:true} m){names[l.OutputId]=m.Groups[1].Value;names.TryAdd(l.InputId,m.Groups[2].Value);}
var links=block.Links.Select(l=>new {n=l.Name,a=l.InputId.ToString("X"),b=l.OutputId.ToString("X")});
var begin=block.Entities.First(e=>e.Name==entranceName).Offset.Value;
var slot=roomIds.Select((k,n)=>(k,n)).ToDictionary(x=>x.k,x=>x.n);
var openings=block.Cells.SelectMany(c=>(c.Value.Neighbors??[]).Select(n=>(A:c.Key,B:(uint)n.NeighborIndex))).Where(x=>slot.ContainsKey(x.A) && slot.ContainsKey(x.B)).Select(x=>(slot[x.A],slot[x.B])).Distinct().ToList();
var nav=Navigation.Build(collision,bounds.Select(b=>(b.Min,b.Max)).ToList(),openings,ladders,begin,log);
var data=new {title,quest=new {quest.Normal,quest.Hard,quest.Elite,quest.Objectives},lights,
    nav=new {nodes=B64(nav.Nodes),links=B64(nav.Links),extra=B64(nav.Extra),nav.Step,origin=new[]{nav.X,nav.Y,nav.Z}},block=did.ToString("X8"),entrance=entranceName,rooms,objects,models,materials=materials.ToDictionary(x=>x.Key.ToString(),x=>x.Value),textures,
    names=names.ToDictionary(x=>x.Key.ToString("X"),x=>x.Value),links};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
File.WriteAllText(output,"window.DUNGEON="+JsonSerializer.Serialize(data)+";");
// The page's dungeon menu.
var menu=Path.Combine(root,"data","maps.js");var maps=File.Exists(menu)?JsonSerializer.Deserialize<SortedDictionary<string,string>>(File.ReadAllText(menu)["window.MAPS=".Length..].TrimEnd(';')):[];
maps[slug]=title;File.WriteAllText(menu,"window.MAPS="+JsonSerializer.Serialize(maps)+";");
log.WriteLine($"{title}: {rooms.Count}/{block.Cells.Count} rooms, {objects.Count} objects, {models.Count} models, {materials.Count} materials, {textures.Count} textures, {lights.Count} lights, {quest.Objectives.Count} objectives, {new FileInfo(output).Length/1048576.0:0.0} MB");
foreach(var g in bounds.GroupBy(b=>b.Group).OrderByDescending(x=>x.Count()))log.WriteLine($"  group {g.Key:X}: {g.Count()} rooms {g.Select(b=>b.Min).Aggregate(Vector3.Min)} to {g.Select(b=>b.Max).Aggregate(Vector3.Max)}");
foreach(var w in warnings)log.WriteLine("  warning: "+w);
return 0;
