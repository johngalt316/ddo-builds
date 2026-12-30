using DdoMeter;
using ImGuiNET;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

[PluginId("268b61d9-e40d-43cb-b434-738bf7df2b58")]
[PluginName("Unbalanced")]
[PluginIcon("Unbalanced.Toolbar.png")]
public sealed partial class Plugin : IPlugin
{
    readonly object gate=new();
    readonly Equipment.Examinations examinations=new();
    IDdoGameDataProvider? game;
#if DEV
    const string BuildLabel=" DEV";
#else
    const string BuildLabel="";
#endif
    static string Version=>typeof(Plugin).Assembly.GetName().Version!.ToString(3);
    public bool WindowVisible {get;set;}
    public byte[] ToolbarImage {get;}=Icon();
    static byte[] Icon()
    {
        using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("Unbalanced.Toolbar.png")!;
        using var output=new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }
    public void Initialize(IDdoGameDataProvider provider,IDdoEventProvider events,string config)
    {
        game=provider;
        events.OnExamineObject.AddHandler(examinations.Notify);
        history.MoveFrom(Path.Combine(Home,"Completions"));
        autoSave=history.Enabled;
        history.LoadRetention();
        events.OnUserInputState.AddHandler(Input);
#if DEV
        LoadPreferences();
        events.OnRunScript.AddHandler(e=>OnScript(e,false));
        Subscribe(events);
        events.OnLogout.AddHandler(()=>{Stop("logout");Logout();return Task.CompletedTask;});
#else
        events.OnRunScript.AddHandler(e=>{
            lock(gate)if(self!=0 && game!=null)Combat(e,((FX)e.FxId).ToString(),Mine(self,e));
            return Task.CompletedTask;
        });
        events.OnEnterPortalSpace.AddHandler(()=>{Transfer(true,null);return Task.CompletedTask;});
        events.OnExitPortalSpace.AddHandler(()=>{Transfer(false,null);return Task.CompletedTask;});
        events.OnMapAreaChange.AddHandler(map=>{Transfer(false,map);return Task.CompletedTask;});
        events.OnHotbarUsage.AddHandler(e=>{lock(gate)BeginAction("hotbar");return Task.CompletedTask;});
        events.OnQuestExperienceReport.AddHandler(e=>{ReceiveReport(e);return Task.CompletedTask;});
        events.OnLogout.AddHandler(()=>{Logout();return Task.CompletedTask;});
#endif
    }
    public void ClientFrameStep()
    {
        history.CheckRetention(Now);
        MeterTick();
#if DEV
        if(journal is not {} active)return;
        if(active.Done)Stop("timeout");
        else {CheckClock(active);PollTarget(active);}
#endif
    }
    public bool ResetUi(){WindowVisible=false;return true;}
    Task Input(uint action,InputState state,ulong unused)
    {
        if(state!=InputState.Pressed)return Task.CompletedTask;
        string name=((InputActions)action).ToString();
        if(name is "Use" or "Block" || name.StartsWith("Attack",StringComparison.Ordinal) ||
           name.StartsWith("MovementRoll",StringComparison.Ordinal) || name.Contains("Interact",StringComparison.Ordinal))
            lock(gate){
#if DEV
                Act(name);
#else
                BeginAction(name);
#endif
            }
        return Task.CompletedTask;
    }
    public void Dispose(){
        linkCancel?.Cancel();
        maps.Stop();
#if DEV
        Stop("unloaded");
#endif
        game=null;
    }
}
