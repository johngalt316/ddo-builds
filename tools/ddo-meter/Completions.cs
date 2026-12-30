using System.IO.Compression;
using System.Text.Json;

namespace DdoMeter;

internal record Completion(Guid Id,DateTime At,string Type,string Place,long Duration,long Damage)
{
    public string? CharacterName {get;init;}
    public string? World {get;init;}
    public string? Participation {get;init;}
    // Movement and kills with monster names for the local 3D viewer, stored as path.json.
    // Uploads carry the same points as trace events, without names.
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? Path {get;init;}
    public string TimeText=>At.ToLocalTime().ToString("MMM d, HH:mm:ss");
    public string Elapsed=>TimeSpan.FromMilliseconds(Duration).ToString(@"h\:mm\:ss\.fff");
}

// Store only the upload payload plus local labels. Never attach the archive or its labels to a request.
internal sealed class CompletionStore(string folder)
{
    string Preference=>Path.Combine(folder,"auto-save.txt");
    string PathFor(Guid id)=>Path.Combine(folder,id.ToString("N")+".zip");
    public bool Enabled
    {
        get=>File.Exists(Preference);
        set {
            if(value) { Directory.CreateDirectory(folder); File.WriteAllText(Preference,"enabled"); }
            else if(File.Exists(Preference)) File.Delete(Preference);
        }
    }
    readonly object gate=new();
    readonly Dictionary<Guid,(Completion Info,UploadSnapshot Data)> recent=new();
    public string? Warning {get;private set;}
#if DH5
    // Runs and their settings used to be inside AppData. Nothing is replaced: a file that exists in both places stays put.
    public void MoveFrom(string old){
        try{
            if(!Directory.Exists(old))return;
            Directory.CreateDirectory(folder);
            foreach(var path in Directory.EnumerateFiles(old).Where(p=>Path.GetExtension(p) is ".zip" || Path.GetFileName(p) is "auto-save.txt" or "retention-days.txt").ToArray()){
                var target=Path.Combine(folder,Path.GetFileName(path));
                if(!File.Exists(target))File.Move(path,target);
            }
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Warning="Some older runs could not be moved. They are in "+old;}
    }
    internal static readonly int[] Periods=[7,14,30,60,90,0];
    string RetentionFile=>Path.Combine(folder,"retention-days.txt");
    int days=30;
    long nextCleanup;
    public int Days=>Volatile.Read(ref days);
    public void LoadRetention(){
        try{
            var raw=File.ReadAllText(RetentionFile);
            if(!int.TryParse(raw,out int n)||!Periods.Contains(n))throw new InvalidDataException();
            days=n;
        }catch(FileNotFoundException){days=30;}
        catch(DirectoryNotFoundException){days=30;}
        catch{days=0;Warning="Trace retention unreadable. Automatic deletion is paused.";}
    }
    public void SetRetention(int value){
        if(!Periods.Contains(value))throw new ArgumentOutOfRangeException(nameof(value));
        lock(gate){
            Directory.CreateDirectory(folder);
            string temp=RetentionFile+".tmp";
            File.WriteAllText(temp,value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(temp,RetentionFile,true);
            days=value;
            Interlocked.Exchange(ref nextCleanup,0);
        }
    }
    public void CheckRetention(long now){
        if(Days==0 || now<Interlocked.Read(ref nextCleanup))return;
        Interlocked.Exchange(ref nextCleanup,now+86400000L);
        _=Task.Run(()=>{
            try{Prune(DateTime.UtcNow);}
            catch{Warning="Could not check local trace retention.";}
        });
    }
    internal void Prune(DateTime utc){
        if(Days==0 || !Directory.Exists(folder))return;
        foreach(var path in Directory.EnumerateFiles(folder,"*.zip")){
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id))continue;
            try{
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
                Completion info;
                using(var zip=ZipFile.OpenRead(path)){
                    info=Read<Completion>(zip,"info.json");
                    if(info.Id!=id || info.At.Kind!=DateTimeKind.Utc || info.Type is not ("Instance" or "Target") ||
                       info.At>utc.AddDays(-Days) || zip.GetEntry("0.json")==null || Read<UploadSnapshot>(zip,"run.json").Id!=id)continue;
                }
                lock(gate){
                    if(days==0 || info.At>utc.AddDays(-days))continue;
                    File.Delete(path);
                    recent.Remove(id);
                }
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException){
                Warning="Some local archives could not be checked. They were kept.";
            }
        }
    }
#endif
    public void ClearSession(){lock(gate) recent.Clear();}
    public void Remember(Completion info,UploadSnapshot data,bool save)
    {
        lock(gate)
        {
            recent[info.Id]=(info,data);
            while(recent.Count>1 && (recent.Count>20 || recent.Values.Sum(x=>x.Data.Parts.Sum(p=>(long)p.Length))>64*1024*1024))
                recent.Remove(recent.Keys.First());
        }
        if(!save)return;
        _=Task.Run(()=>{
            try { Write(info,data); }
            catch(Exception ex) { Warning="Could not save completion. "+ex.Message; }
        });
    }
    internal void Write(Completion info,UploadSnapshot data)
    {
        Directory.CreateDirectory(folder);
        var path=PathFor(info.Id);
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var zip=ZipFile.Open(tmp,ZipArchiveMode.Create)){
                using(var s=zip.CreateEntry("info.json").Open()) JsonSerializer.Serialize(s,info);
                using(var s=zip.CreateEntry("run.json").Open()) JsonSerializer.Serialize(s,data with {Parts=[],Build=data.Build is {} b?b with {Xml=""}:null});
                if(data.Build!=null){
                    using var writer=new StreamWriter(zip.CreateEntry("build.DDOBuild").Open());
                    writer.Write(data.Build.Xml);
                }
                if(info.Path!=null){
                    using var s=zip.CreateEntry("path.json").Open();
                    s.Write(info.Path);
                }
                for(int i=0;i<data.Parts.Length;i++){
                    using var s=zip.CreateEntry($"{i}.json",CompressionLevel.Fastest).Open();
                    s.Write(data.Parts[i]);
                }
            }
            File.Move(tmp,path);
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    static T Read<T>(ZipArchive zip,string name)
    {
        var item=zip.GetEntry(name);
        if(item==null || item.Length>1024*1024)throw new InvalidDataException("Invalid saved trace.");
        using var s=item.Open();
        return JsonSerializer.Deserialize<T>(s)??throw new InvalidDataException("Missing trace metadata.");
    }
    public Completion[] List()
    {
        Dictionary<Guid,Completion> rows;
        lock(gate) rows=recent.ToDictionary(x=>x.Key,x=>x.Value.Info);
        if(Directory.Exists(folder))foreach(var path in Directory.EnumerateFiles(folder,"*.zip"))
        {
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id)||rows.ContainsKey(id))continue;
            try {
                using var zip=ZipFile.OpenRead(path);
                var info=Read<Completion>(zip,"info.json");
                if(info.Id==id)rows[id]=info;
            } catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){
                Warning="One or more saved traces could not be read.";
            }
        }
        return rows.Values.OrderByDescending(x=>x.At).ToArray();
    }
    public UploadSnapshot Load(Guid id)
    {
        lock(gate) if(recent.TryGetValue(id,out var item))return item.Data;
        using var zip=ZipFile.OpenRead(PathFor(id));
        var run=Read<UploadSnapshot>(zip,"run.json");
        if(run.Id!=id)throw new InvalidDataException("Invalid trace ID.");
        var parts=TraceParts.Read(zip,id,run.Json);
        if(run.Build is {} build){
            var file=zip.GetEntry("build.DDOBuild");
            if(file==null || file.Length is <1 or >262144)throw new InvalidDataException("Missing or oversized build.");
            using var reader=new StreamReader(file.Open());
            run=run with {Build=build with {Xml=reader.ReadToEnd()}};
        }
        return run with {Parts=parts};
    }
}