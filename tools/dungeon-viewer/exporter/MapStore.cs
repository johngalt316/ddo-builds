#nullable disable
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;

namespace DungeonMaps;

internal record MapEntry(string File,string Title,uint Quest,string Block,int? Normal,int? Hard,int? Elite,long Bytes,long Game,int Format,string[] Area=null,int? Epic=null,int? EpicHard=null,int? EpicElite=null);

// A folder of maps: index.json, one compressed file per dungeon, and the textures they share.
internal sealed class MapStore : ITextureStore
{
    readonly string folder,textures;readonly long game;readonly DateTime updated;
    readonly Dictionary<string,MapEntry> entries=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> ready=[];
    public IReadOnlyCollection<MapEntry> Entries=>entries.Values;
    public long Size=>new DirectoryInfo(folder).EnumerateFiles("*",SearchOption.AllDirectories).Sum(f=>f.Length);
    public MapStore(string folder,long game)
    {
        this.folder=folder;this.game=game;updated=new(game,DateTimeKind.Utc);textures=Path.Combine(folder,"textures");
        Directory.CreateDirectory(textures);
        foreach(var stale in Directory.EnumerateFiles(folder,"*.tmp",SearchOption.AllDirectories))File.Delete(stale); // Left by a canceled run.
        try{foreach(var e in JsonSerializer.Deserialize<MapEntry[]>(File.ReadAllText(Path.Combine(folder,"index.json"))))entries[e.File]=e;}
        catch{ /* Missing or damaged: maps are built again. */ }
    }
    public static string Name(Quest quest,uint block)=>$"{MapBuilder.Slug(quest.Title)}-{block:X8}.json.gz";
    public bool Current(Quest quest,uint block)=>entries.TryGetValue(Name(quest,block),out var e) && e.Game==game && e.Format==MapBuilder.Format && File.Exists(Path.Combine(folder,e.File));
    public MapEntry Add(GameFiles files,Quest quest,uint block,int threads,CancellationToken cancel,Vector3? standing=null)
    {
        var name=Name(quest,block);
        string[] area=null;
        Write(Path.Combine(folder,name),s=>MapBuilder.Build(files,quest,block,s,TextWriter.Null,threads,cancel,this,standing,out area));
        return entries[name]=new(name,quest.Title,quest.Id,block.ToString("X8"),quest.Normal,quest.Hard,quest.Elite,new FileInfo(Path.Combine(folder,name)).Length,game,MapBuilder.Format,area,quest.Epic,quest.EpicHard,quest.EpicElite);
    }
    public void SaveIndex()
    {
        var path=Path.Combine(folder,"index.json");
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(entries.Values.OrderBy(e=>e.Title,StringComparer.OrdinalIgnoreCase)));
        File.Move(path+".tmp",path,true);
    }
    bool ITextureStore.Has(string key)
    {
        if(ready.Contains(key))return true;
        var file=new FileInfo(Path.Combine(textures,key+".json.gz"));
        return file.Exists && file.LastWriteTimeUtc>updated && ready.Add(key);
    }
    void ITextureStore.Save(string key,object texture)
    {
        Write(Path.Combine(textures,key+".json.gz"),s=>JsonSerializer.Serialize(s,texture));ready.Add(key);
    }
    // Write beside the target first, so a canceled or failed map never replaces a good one.
    static void Write(string path,Action<Stream> write)
    {
        var temp=path+".tmp";
        try{
            using(var file=File.Create(temp))using(var zip=new GZipStream(file,CompressionLevel.Fastest))write(zip);
            File.Move(temp,path,true);
        }catch{File.Delete(temp);throw;}
    }
}
