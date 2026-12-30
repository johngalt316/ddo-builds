// Adds a dungeon map to the folder that the website's Dungeons page opens. Unbalanced does the same from its Utilities page.
// Read-only on the game folder. The output contains game assets: keep it local, never commit or deploy it.
// Usage: dotnet run -- "The Pit"   or   dotnet run -- --find "pit"   or   dotnet run -- --list
using DungeonMaps;

const string installed=@"C:\Program Files (x86)\StandingStoneGames\Dungeons & Dragons Online";
var mode=args.FirstOrDefault() is "--find" or "--list"?args[0]:"";var words=mode==""?args:args[1..];
if(words.Length<1 && mode!="--list"){Console.Error.WriteLine("Usage: <quest name> [game folder] [maps folder], --find <text> [game folder], or --list [game folder]");return 2;}
var game=words.ElementAtOrDefault(mode=="--list"?0:1)??installed;var output=words.ElementAtOrDefault(2)??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Unbalanced","Maps");
var log=Console.Out;Console.SetOut(TextWriter.Null); // The SDK prints debugging text.
var files=new GameFiles(game);var cache=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../obj"));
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
