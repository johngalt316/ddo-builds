#nullable disable
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VoK.Sdk.Common;
using VoK.Sdk.Dat;
using VoK.Sdk.Enums;
using VoK.Sdk.Properties;

namespace DungeonMaps;

internal record Objective(string Text,string Done,string Story,bool Optional);
internal record Quest(uint Id,string Title,string Destination,uint[] Blocks,int? Normal,int? Hard,int? Elite,List<Objective> Objectives,int? Epic=null,int? EpicHard=null,int? EpicElite=null)
{
    // Blocks that hold the rest of the quest, reached by teleport.
    public uint[] Sections {get;init;}=[];
    // Explorer zones and arenas have no required objectives. One quest does not list any.
    public bool Zone=>!Objectives.Any(o=>!o.Optional) && Title!="The Faithful Departed";
}

// Finds quests by name and the block that holds each quest's arrival point.
internal static class Quests
{
    // Reads one quest. Null when the row is not a quest with an arrival point and a name.
    public static Quest Read(GameFiles files,uint id,Dictionary<string,List<string>> blocks)
    {
        var master=files.Master;var row=master.GetPropertyCollection(id);
        var title=Text(row?.GetProperty((uint)DdoProperty.Quest_Name),master,row);
        if(string.IsNullOrWhiteSpace(title))return null;
        var to=Value(row.GetProperty((uint)DdoProperty.Teleport_Destination));
        int? Level(DdoProperty p)=>int.TryParse(Value(row.GetProperty((uint)p)),out var n)?n:null;
        // Some quests keep a level for a version that players cannot choose.
        bool Off(DdoProperty p)=>Value(row.GetProperty((uint)p)) is "0x00";
        bool heroic=!Off(DdoProperty.Quest_HasHeroicDifficulty),epic=!Off(DdoProperty.Quest_HasEpicDifficulty);
        return new(id,title,to,to!=null && blocks!=null && blocks.TryGetValue(to,out var b)?b.Select(x=>Convert.ToUInt32(x,16)).ToArray():[],
            heroic?Level(DdoProperty.Quest_CR_Normal):null,heroic?Level(DdoProperty.Quest_CR_Hard):null,heroic?Level(DdoProperty.Quest_CR_Elite):null,Objectives(row,master),
            epic?Level(DdoProperty.Quest_CR_Epic):null,epic?Level(DdoProperty.Quest_CR_Epic_Hard):null,epic?Level(DdoProperty.Quest_CR_Epic_Elite):null);
    }
    // Every quest whose arrival point is in a readable block, one per arrival point.
    public static List<Quest> All(GameFiles files,string cache,TextWriter log,CancellationToken cancel=default)
    {
        var blocks=Destinations(files,cache,log,cancel);var found=new List<Quest>();
        var name=BitConverter.GetBytes((uint)DdoProperty.Quest_Name);var to=BitConverter.GetBytes((uint)DdoProperty.Teleport_Destination);
        foreach(var f in files.Logic.FileList.Where(f=>f.Id>>24==0x79 && f.Size>300)){
            cancel.ThrowIfCancellationRequested();
            try{
                var raw=files.Logic.GetFileContents(f.Id).AsSpan();
                if(raw.IndexOf(name)<0 || raw.IndexOf(to)<0)continue;
                if(Read(files,f.Id&0xFFFFFF|0x70000000,blocks) is {Blocks.Length:>0} q)found.Add(q);
            }catch(Exception e) when(e is not OperationCanceledException){log.WriteLine($"  {f.Id:X8} unreadable: {e.Message}");}
        }
        var owners=found.Select(q=>q.Destination.ToLowerInvariant()).ToHashSet();var bases=owners.Select(Base).Distinct().ToList();
        return found.GroupBy(q=>(q.Blocks[0],q.Destination.ToLowerInvariant())).Select(g=>g.OrderBy(q=>q.Id).First()).OrderBy(q=>q.Title,StringComparer.OrdinalIgnoreCase)
            .Select(q=>q.Objectives.Any(o=>!o.Optional)?q with {Sections=Sections(q,blocks,owners,bases)}:q).ToList();
    }
    static string Base(string name)=>Regex.Replace(name,"[-_ ]?(entrance|start|enter|begin|in)$","");
    static readonly Regex Elsewhere=new("exit|_mtx|return|leave|questgiver|_out$|_qg|landscape|public|rare|transport|test|unused|abandon|grave?r?yard|_art_");
    // The game names a quest's arrival points alike: dread_raid, dread_raid_maze, dread_raid_boss2.
    static uint[] Sections(Quest quest,Dictionary<string,List<string>> blocks,HashSet<string> owners,List<string> bases)
    {
        var own=quest.Destination.ToLowerInvariant();var start=Base(own);if(start.Length<5)return [];
        bool Ours(string name)=>name.StartsWith(start) && (name.Length==start.Length || !char.IsLetter(name[start.Length])) && !Elsewhere.IsMatch(name[start.Length..]) &&
            (name==own || !owners.Contains(name)) && !bases.Any(b=>b.Length>start.Length && name.StartsWith(b));
        return blocks.Where(b=>Ours(b.Key.ToLowerInvariant())).SelectMany(b=>b.Value).Select(b=>Convert.ToUInt32(b,16)).Where(b=>b!=quest.Blocks[0]).Distinct().Order().Take(8).ToArray();
    }
    public static List<Quest> Find(string text,GameFiles files,string cache,TextWriter log)
    {
        var blocks=Destinations(files,cache,log);
        // A definition refers to its text by string table, so search the tables first.
        var local=DatFactory.LoadDatFile(Path.Combine(files.Folder,"client_local_English.dat"));var needle=Encoding.Unicode.GetBytes(text);
        var tables=local.FileList.Where(f=>{try{return local.GetFileContents(f.Id).AsSpan().IndexOf(needle)>=0;}catch{return false;}}).Select(f=>BitConverter.GetBytes(f.Id)).ToList();
        var found=new List<Quest>();
        foreach(var f in files.Logic.FileList.Where(f=>f.Id>>24==0x79 && f.Size>300)){
            byte[] raw;try{raw=files.Logic.GetFileContents(f.Id);}catch{continue;}
            if(!tables.Any(t=>raw.AsSpan().IndexOf(t)>=0))continue;
            try{
                var quest=Read(files,f.Id&0xFFFFFF|0x70000000,blocks);
                if(quest?.Title.Contains(text,StringComparison.OrdinalIgnoreCase)==true)found.Add(quest);
            }catch(Exception e){log.WriteLine($"  {f.Id:X8} unreadable: {e.Message}");}
        }
        return found;
    }
    static List<Objective> Objectives(IPropertyCollection row,IPropertyMaster master)
    {
        var list=new List<Objective>();
        foreach(var (prefix,optional) in new[]{("Quest_CompletionCondition_",false),("Quest_OptionalObjective_",true)})
            for(int n=1;n<=30;n++){
                if(!Enum.TryParse<DdoProperty>(prefix+n,out var key) || row.GetProperty((uint)key) is not IArrayProperty entry)continue;
                string Get(DdoProperty p)=>Text(Nested(entry,(uint)p),master,row);
                var text=Get(DdoProperty.DungeonEvent_DescriptionOverride);
                if(string.IsNullOrEmpty(text)){
                    var target=Value(Nested(entry,(uint)DdoProperty.DungeonEvent_SourceKeyword));
                    if(target==null)continue;
                    var name=Regex.Replace(Path.GetFileNameWithoutExtension(target),@"^(mn_|brk_|int_|it_)|sqst_|the_pit_|threebarrel_|npe_","").Replace('_',' ');
                    var count=Value(Nested(entry,(uint)DdoProperty.DungeonEvent_Number));
                    text=(target.Contains("/breakable/")?"Destroy: ":target.Contains("/monster/")?"Defeat: ":"")+name+(count is null or "0" or "1"?"":" × "+count);
                }
                list.Add(new(text,Get(DdoProperty.DungeonEvent_ProgressOverride),Get(DdoProperty.DMText),optional));
            }
        return list;
    }
    static IProperty Nested(IArrayProperty array,uint id)
    {
        foreach(var p in array.Properties){if(p.PropertyId==id)return p;if(p is IArrayProperty a && Nested(a,id) is {} hit)return hit;}
        return null;
    }
    static string Text(IProperty p,IPropertyMaster master,IPropertyCollection row)=>
        p is IStringInfoProperty s?(string.IsNullOrEmpty(s.Text)?s.GetText(master,null,row):s.Text)?.Trim():null;
    static string Value(IProperty p)=>p?.ToString()?.Split(": ",2).Last().Trim();
    static Dictionary<string,List<string>> Destinations(GameFiles files,string cache,TextWriter log,CancellationToken cancel=default)
    {
        // The index depends on the game version, so rebuild it when a cell file changes.
        var stamp=Enumerable.Range(1,4).Max(n=>File.GetLastWriteTimeUtc(Path.Combine(files.Folder,$"client_cell_{n}.dat"))).Ticks;
        var path=Path.Combine(cache,$"destinations-{stamp}.json");
        if(File.Exists(path))return new(JsonSerializer.Deserialize<Dictionary<string,List<string>>>(File.ReadAllText(path)),StringComparer.OrdinalIgnoreCase);
        var blocks=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);int unreadable=0;
        for(int n=1;n<=4;n++){
            var cell=files.Cell((uint)n);
            foreach(var f in cell.FileList.Where(f=>f.Id>>20==0x802))try{
                cancel.ThrowIfCancellationRequested();
                foreach(var e in LandblockInfo.Load(cell,files.Master,f.Id).Entities.Where(e=>e.Name!=null && e.EntityType.ToString()=="TeleportDestination")){
                    if(!blocks.TryGetValue(e.Name,out var list))blocks[e.Name]=list=[];
                    list.Add(f.Id.ToString("X8"));
                }
            }catch(Exception e) when(e is not OperationCanceledException){unreadable++;}
        }
        Directory.CreateDirectory(cache);File.WriteAllText(path,JsonSerializer.Serialize(blocks));
        log.WriteLine($"Indexed {blocks.Count} destinations. {unreadable} blocks could not be read.");
        return blocks;
    }
}
