using DdoMeter;
using ImGuiNET;

namespace Unbalanced;

internal sealed class LocalReplay(UploadSnapshot data,Func<uint,string?>? resolve=null,Func<uint,string?>? spell=null)
    : CombatReplay(data.Json,data.Parts,resolve,spell,ability=>Skills.Find(ability,"")?.Name);

public sealed partial class Plugin
{
    int replayWindow;
    void ListTraces(){
        chosen=null;review=null;replay=null;playAt=0;confirmSend=false;note="";
        try{choices=history.List();}
        catch{choices=[];note="Could not open completed traces.";}
    }
    void PlayRecording(LocalReplay recording){
        if(playAt>0){
            playbackMs=(int)Math.Min(recording.Duration,Now-playAt);
            if(playbackMs>=recording.Duration)playAt=0;
        }
        if(ImGui.Button(playAt>0?"Pause":"Play")){
            if(playAt>0)playAt=0;
            else{if(playbackMs==recording.Duration)playbackMs=0;playAt=Now-playbackMs;}
        }
        Next();
        ImGui.SetNextItemWidth(Font*6);
        if(ImGui.BeginCombo("##interval",replayWindow==0?"Full run":LiveWindow.Label(replayWindow))){
            if(ImGui.Selectable("Full run",replayWindow==0))replayWindow=0;
            foreach(var sec in LiveWindow.Presets)if(ImGui.Selectable(LiveWindow.Label(sec),replayWindow==sec))replayWindow=sec;
            ImGui.EndCombo();
        }
        if(Width>Font*9)Next();
        ImGui.Checkbox("Overkill",ref replayRaw);
        ImGui.SetNextItemWidth(Width);
        if(ImGui.SliderInt("##seek",ref playbackMs,0,recording.Duration,Time(playbackMs)+" / "+Time(recording.Duration)))playAt=0;
        var (events,healed)=recording.At(playbackMs,replayWindow);
        double seconds=replayWindow>0?replayWindow:Math.Max(.001,playbackMs/1000d);
        var total=Stats(events,healed,seconds,replayRaw);
        Grouped(events,total,seconds,replayRaw);
    }
}