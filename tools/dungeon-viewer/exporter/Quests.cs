using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VoK.Sdk.Common;
using VoK.Sdk.Dat;
using VoK.Sdk.Enums;
using VoK.Sdk.Properties;

record Objective(string Text,string Done,string Story,bool Optional);
record Quest(uint Id,string Title,string Destination,uint[] Blocks,int? Normal,int? Hard,int? Elite,List<Objective> Objectives);

// Finds quests by name and the block that holds each quest's arrival point.
static class Quests
{
    public static List<Quest> Find(string text,string game,string cache,IPropertyMaster master,TextWriter log)
    {
        var blocks=Destinations(game,cache,master,log);
        // A definition refers to its text by string table, so search the tables first.
        var local=DatFactory.LoadDatFile(Path.Combine(game,"client_local_English.dat"));var needle=Encoding.Unicode.GetBytes(text);
        var tables=local.FileList.Where(f=>{try{return local.GetFileContents(f.Id).AsSpan().IndexOf(needle)>=0;}catch{return false;}}).Select(f=>BitConverter.GetBytes(f.Id)).ToList();
        var logic=DatFactory.LoadDatFile(Path.Combine(game,"client_gamelogic.dat"));var found=new List<Quest>();
        foreach(var f in logic.FileList.Where(f=>f.Id>>24==0x79 && f.Size>300)){
            byte[] raw;try{raw=logic.GetFileContents(f.Id);}catch{continue;}
            if(!tables.Any(t=>raw.AsSpan().IndexOf(t)>=0))continue;
            try{
                var id=f.Id&0xFFFFFF|0x70000000;var row=master.GetPropertyCollection(id);
                var title=Text(row?.GetProperty((uint)DdoProperty.Quest_Name),master,row);
                if(title?.Contains(text,StringComparison.OrdinalIgnoreCase)!=true)continue;
                var to=Value(row.GetProperty((uint)DdoProperty.Teleport_Destination));
                int? Level(DdoProperty p)=>int.TryParse(Value(row.GetProperty((uint)p)),out var n)?n:null;
                found.Add(new(id,title,to,to!=null && blocks.TryGetValue(to,out var b)?b.Select(x=>Convert.ToUInt32(x,16)).ToArray():[],
                    Level(DdoProperty.Quest_CR_Normal),Level(DdoProperty.Quest_CR_Hard),Level(DdoProperty.Quest_CR_Elite),Objectives(row,master)));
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
    static Dictionary<string,List<string>> Destinations(string game,string cache,IPropertyMaster master,TextWriter log)
    {
        // The index depends on the game version, so rebuild it when a cell file changes.
        var stamp=Enumerable.Range(1,4).Max(n=>File.GetLastWriteTimeUtc(Path.Combine(game,$"client_cell_{n}.dat"))).Ticks;
        var path=Path.Combine(cache,$"destinations-{stamp}.json");
        if(File.Exists(path))return new(JsonSerializer.Deserialize<Dictionary<string,List<string>>>(File.ReadAllText(path)),StringComparer.OrdinalIgnoreCase);
        var blocks=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);int unreadable=0;
        for(int n=1;n<=4;n++){
            var cell=DatFactory.LoadDatFile(Path.Combine(game,$"client_cell_{n}.dat"));
            foreach(var f in cell.FileList.Where(f=>f.Id>>20==0x802))try{
                foreach(var e in LandblockInfo.Load(cell,master,f.Id).Entities.Where(e=>e.Name!=null && e.EntityType.ToString()=="TeleportDestination")){
                    if(!blocks.TryGetValue(e.Name,out var list))blocks[e.Name]=list=[];
                    list.Add(f.Id.ToString("X8"));
                }
            }catch{unreadable++;}
        }
        Directory.CreateDirectory(cache);File.WriteAllText(path,JsonSerializer.Serialize(blocks));
        log.WriteLine($"Indexed {blocks.Count} destinations. {unreadable} blocks could not be read.");
        return blocks;
    }
}
