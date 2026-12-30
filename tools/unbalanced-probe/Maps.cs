using System.Diagnostics;
using System.Globalization;
using ImGuiNET;
using VoK.Sdk;

namespace Unbalanced;

// Runs the separate map builder and reports its progress. Building maps inside the game would make it stutter.
internal sealed class MapJob
{
    Process? process;
    int generation;
    public bool Running=>process!=null;
    public string Status {get;private set;}="";
    public float Progress {get;private set;}
    public static string Folder=>Path.Combine(Plugin.Library,"Maps");
    // The client runs from a subfolder of the game folder that holds the .dat files.
    public static string? GameFolder(string? client)
    {
        for(var dir=Path.GetDirectoryName(client);dir!=null;dir=Path.GetDirectoryName(dir))
            if(File.Exists(Path.Combine(dir,"client_gamelogic.dat")))return dir;
        return null;
    }
    public void Start(string builder,string sdk,string? gameFolder,string folder,int parent,params string[] dungeon)
    {
        lock(this){
            if(process!=null)return;
            if(gameFolder==null){Status="Could not find the DDO game files.";return;}
            if(!File.Exists(builder)){Status="The map builder is missing. Reinstall Unbalanced.";return;}
            var info=new ProcessStartInfo(builder){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            foreach(var a in new[]{sdk,gameFolder,folder,parent.ToString()}.Concat(dungeon))info.ArgumentList.Add(a);
            int mine=++generation;Progress=0;Status="Starting…";
            var started=new Process{StartInfo=info,EnableRaisingEvents=true};
            try{started.Start();}catch{started.Dispose();Status="Could not start the map builder.";return;}
            process=started;
            _=Task.Run(async ()=>{
                bool ended=false;
                try{
                    while(await started.StandardOutput.ReadLineAsync() is {} line)lock(this)if(mine==generation)ended|=Read(line);
                    await started.WaitForExitAsync();
                }catch{ /* Stopped. */ }
                lock(this)if(mine==generation){process=null;if(!ended)Status="The map builder stopped early. Finished maps were kept.";}
                started.Dispose();
            });
        }
    }
    // Returns true for a final line.
    internal bool Read(string line)
    {
        var p=line.Split('\t');
        int N(int i)=>int.Parse(p[i],CultureInfo.InvariantCulture);
        switch(p[0]){
            case "status":Status=p[1]+"…";return false;
            case "map":Progress=N(1)/(float)Math.Max(1,N(2));Status=N(2)==1?"Building "+p[3]+"…":$"{N(1)+1:N0} of {N(2):N0} · {p[3]}";return false;
            case "done":
                Progress=1;
                var parts=new List<string>{N(1)==1?"1 map built":$"{N(1):N0} maps built"};
                if(N(2)>0)parts.Add($"{N(2):N0} already up to date");
                if(N(3)>0)parts.Add($"{N(3):N0} outdoor not supported");
                if(N(4)>0)parts.Add($"{N(4):N0} failed");
                Status=string.Join(", ",parts)+$". Folder size {long.Parse(p[5],CultureInfo.InvariantCulture)/1e9:0.0} GB.";
                return true;
            case "error":Status=p[1];return true;
            default:return false;
        }
    }
    public void Stop()
    {
        lock(this){
            if(process==null)return;
            generation++;
            try{process.Kill();}catch{ /* Already ended. */ }
            process=null;Status="Canceled. Finished maps were kept.";
        }
    }
}

public sealed partial class Plugin
{
    readonly MapJob maps=new();
    bool confirmMaps;
    void BuildMaps(params string[] dungeon)
    {
        confirmMaps=false;
        // A host that loads assemblies from memory reports no location. Use the standard folders then.
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static string Beside(Type type,string file,string otherwise){
            var dir=Path.GetDirectoryName(type.Assembly.Location);
            return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir,file))?dir:otherwise;
        }
        var here=Beside(typeof(Plugin),"UnbalancedMaps.exe",Path.Combine(local,"DungeonHelperData","plugins","Unbalanced"));
        var sdk=Beside(typeof(IEntity),"VoK.Sdk.dll",Path.Combine(local,"DungeonHelper","current"));
        maps.Start(Path.Combine(here,"UnbalancedMaps.exe"),sdk,MapJob.GameFolder(Environment.ProcessPath),MapJob.Folder,Environment.ProcessId,dungeon);
    }
    void DrawMaps()
    {
        ImGui.Separator();Color(Gold,"Dungeon maps");
        if(maps.Running){
            ImGui.ProgressBar(maps.Progress,new System.Numerics.Vector2(Width,0));
            if(ImGui.Button("Cancel maps"))maps.Stop();
        }else if(confirmMaps){
            ImGui.PushTextWrapPos(0);
            Text("Build maps of every dungeon from your game files? This takes about 5 to 10 minutes and 2 GB of disk space. They stay on this PC. You can keep playing or cancel at any time.");
            ImGui.PopTextWrapPos();
            if(ImGui.Button("Build all"))BuildMaps();
            Next();if(ImGui.Button("Not now"))confirmMaps=false;
        }else{
            uint quest;RunPath.Spot? here=null;
            lock(gate){
                quest=zone.IsExplorer || zone.Peaceful || timer.Loading?0:zone.QuestId;
                if(quest!=0)try{here=RunPath.Read(me?.Location);}catch{ /* Unavailable while zoning. */ }
            }
            if(ImGui.Button("Generate all dungeon maps"))confirmMaps=true;
            if(Width>Font*24)Next();
            ImGui.BeginDisabled(here==null);
            if(ImGui.Button("Generate this dungeon") && here is {} spot){
                static string F(float n)=>n.ToString(CultureInfo.InvariantCulture);
                BuildMaps(quest.ToString(),spot.Block.ToString(),F(spot.At.X),F(spot.At.Y),F(spot.At.Z));
            }
            ImGui.EndDisabled();
            if(Width>Font*32)Next();
            if(ImGui.Button("Open folder")){
                try{Directory.CreateDirectory(Library);Launch(Library);}catch{note="Could not open folder.";}
            }
        }
        ImGui.PushTextWrapPos(0);
        Color(Muted,"To see maps and saved runs, choose Dungeons on the DDOBuilds website and connect this folder: "+Library);
        ImGui.PopTextWrapPos();
        if(maps.Status.Length>0){ImGui.PushTextWrapPos(0);Text(maps.Status);ImGui.PopTextWrapPos();}
    }
}
