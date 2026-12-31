// Builds dungeon maps for the local 3D viewer. Unbalanced starts it, so the work and its memory stay out of the game.
// It only reads the game folder, only writes to the maps folder, and makes no network connections.
// UnbalancedMaps <sdk folder> <game folder> <maps folder> <parent process id> [<quest id> <block> <x> <y> <z>]
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DungeonMaps;

if(args.Length is not (4 or 9)){Console.Error.WriteLine("Unbalanced starts this program.");return 2;}
var sdk=args[0];
AssemblyLoadContext.Default.Resolving+=(context,name)=>{
    var file=Path.Combine(sdk,name.Name+".dll");
    return File.Exists(file)?context.LoadFromAssemblyPath(file):null;
};
try{using var self=Process.GetCurrentProcess();self.PriorityClass=ProcessPriorityClass.Idle;}catch{}
if(int.TryParse(args[3],out var parent) && parent>0)new Thread(()=>{
    // Stop with the game. Finished maps are kept, so the next run continues from there.
    try{using var game=Process.GetProcessById(parent);game.WaitForExit();}catch{}
    Environment.Exit(3);
}){IsBackground=true}.Start();
return Work.Run(args);

static class Work
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run(string[] args)
    {
        var output=Console.Out;Console.SetOut(TextWriter.Null); // The SDK prints debugging text.
        void Say(params object[] parts){output.WriteLine(string.Join('\t',parts));output.Flush();}
        try{
            Say("status","Reading game files");
            var files=new GameFiles(args[1]);var store=new MapStore(args[2],files.Stamp);
            List<(Quest Quest,uint Block)> jobs;Vector3? standing=null;
            if(args.Length==9){
                var quest=Quests.Read(files,uint.Parse(args[4]),null);
                if(quest==null){Say("error","This area has no quest map.");return 1;}
                // The player may be in a later part of the quest. Start from where the quest does, when that is known.
                if(quest.Destination!=null && Quests.All(files,args[2],TextWriter.Null).Find(q=>q.Destination.Equals(quest.Destination,StringComparison.OrdinalIgnoreCase)) is {} known)
                    quest=quest with {Blocks=known.Blocks,Sections=known.Sections};
                var at=uint.Parse(args[5]);if(quest.Blocks.Length>0 && !quest.Blocks.Contains(at))at=quest.Blocks[0];
                float F(int i)=>float.Parse(args[i],CultureInfo.InvariantCulture);
                if(at==uint.Parse(args[5]))standing=new(F(6),F(7),F(8));
                jobs=[(quest,at)];
            }else{
                Say("status","Finding dungeons");
                var all=Quests.All(files,args[2],TextWriter.Null);MapBuilder.Zones=Ground.Names(files,all);
                jobs=all.Select(q=>(q,q.Blocks[0])).DistinctBy(j=>MapStore.Name(j.q,j.Item2)).ToList();
            }
            int built=0,kept=0,outdoor=0,failed=0;
            for(int i=0;i<jobs.Count;i++){
                var (quest,block)=jobs[i];
                Say("map",i,jobs.Count,quest.Title);
                if(store.Current(quest,block)){kept++;continue;}
                try{store.Add(files,quest,block,Math.Max(1,Environment.ProcessorCount/4),default,standing);store.SaveIndex();built++;}
                catch(OutdoorArea){outdoor++;}
                catch(IOException e){Say("error",e.Message);return 1;} // A full or missing disk affects every map.
                catch(Exception e){failed++;Console.Error.WriteLine($"{quest.Title} {block:X8}: {e}");}
            }
            Say("done",built,kept,outdoor,failed,store.Size);
            return 0;
        }catch(Exception e){Say("error",e.Message);return 1;}
    }
}
