// Adds a dungeon map to the folder that the website's Dungeons page opens. Unbalanced does the same from its Utilities page.
// Read-only on the game folder. The output contains game assets: keep it local, never commit or deploy it.
// Usage: dotnet run -- "The Pit"   or   dotnet run -- --find "pit"   or   dotnet run -- --list
//        dotnet run -- --outdoor 0/1 [game folder] [maps folder]   builds a share of the maps that have open ground
//        dotnet run -- --sections 0/1 [game folder] [maps folder]  the same for quests with parts reached by teleport
//        dotnet run -- --zones 0/1 [game folder] [maps folder]     the same for explorer zones, each one whole
//        dotnet run -- --levels <file> [game folder]   writes the level of every quest, for simplify.mjs --index
using DungeonMaps;

const string installed=@"C:\Program Files (x86)\StandingStoneGames\Dungeons & Dragons Online";
var mode=args.FirstOrDefault() is "--find" or "--list" or "--outdoor" or "--sections" or "--zones" or "--levels"?args[0]:"";var words=mode==""?args:args[1..];
if(words.Length<1 && mode!="--list"){Console.Error.WriteLine("Usage: <quest name> [game folder] [maps folder], --find <text> [game folder], or --list [game folder]");return 2;}
var game=words.ElementAtOrDefault(mode=="--list"?0:1)??installed;var output=words.ElementAtOrDefault(2)??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Unbalanced","Maps");
var log=Console.Out;Console.SetOut(TextWriter.Null); // The SDK prints debugging text.
var files=new GameFiles(game);var cache=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../obj"));
if(mode=="--levels"){
    File.WriteAllText(words[0],System.Text.Json.JsonSerializer.Serialize(Quests.All(files,cache,TextWriter.Null).Select(q=>new {Quest=q.Id,q.Normal,q.Hard,q.Elite,q.Epic,q.EpicHard,q.EpicElite})));
    return 0;
}
if(mode is "--outdoor" or "--sections" or "--zones"){

    var share=words[0].Split('/').Select(int.Parse).ToArray();var maps=new MapStore(output,files.Stamp);var failed=0;
    var jobs=Quests.All(files,cache,TextWriter.Null).Where(q=>mode=="--sections"?q.Sections.Length>0:(mode!="--zones" || q.Zone) && Ground.Load(files,q.Blocks[0])!=null).DistinctBy(q=>MapStore.Name(q,q.Blocks[0])).ToList();
    if(mode=="--zones")MapBuilder.Zones=Quests.All(files,cache,TextWriter.Null).Where(q=>q.Blocks.Length>0 && Ground.Load(files,q.Blocks[0])!=null).Select(q=>Ground.Name(files,q.Blocks[0])).Where(n=>n!=0).ToHashSet();
    for(int i=share[0];i<jobs.Count;i+=share[1]){
        if(maps.Current(jobs[i],jobs[i].Blocks[0]))continue;
        try{log.WriteLine($"{jobs[i].Title}: {maps.Add(files,jobs[i],jobs[i].Blocks[0],2,default).Bytes/1048576.0:0.0} MB");maps.SaveIndex();}
        catch(OutdoorArea){log.WriteLine($"{jobs[i].Title}: explorer zone, not supported yet");}
        catch(Exception e){failed++;log.WriteLine($"FAILED {jobs[i].Title}: {e.Message}");}
    }
    log.WriteLine("share finished, failed: "+failed);return failed>0?1:0;
}
var matches=mode=="--list"?Quests.All(files,cache,log):Quests.Find(words[0],files,cache,log);
if(mode!=""){
    foreach(var q in matches.OrderBy(q=>q.Title))log.WriteLine($"{q.Title}  level {q.Normal}  {q.Destination}  {(q.Blocks.Length>0?string.Join(",",q.Blocks.Select(b=>b.ToString("X8"))):"no block found")}");
    return 0;
}
var quest=matches.Where(q=>q.Title.Equals(words[0],StringComparison.OrdinalIgnoreCase)).OrderByDescending(q=>q.Blocks.Length>0).FirstOrDefault();
if(quest==null || quest.Blocks.Length==0){log.WriteLine($"No map found for \"{words[0]}\". Try --find with part of the name.");return 1;}
var store=new MapStore(output,files.Stamp);
var entry=store.Add(files,quest,quest.Blocks[0],-1,default);store.SaveIndex();
log.WriteLine($"{entry.Title}: {entry.Bytes/1048576.0:0.0} MB, saved to {output}");
return 0;
