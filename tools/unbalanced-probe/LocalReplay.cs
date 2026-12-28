using System.Text.Json;
using DdoMeter;
using ImGuiNET;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

// Decode once when a recording is selected. No callbacks into live capture.
internal sealed class LocalReplay
{
    internal readonly int Duration;
    readonly List<Component> hits=new();
    readonly List<(int Ms,long Gain)> heals=new();
    public LocalReplay(UploadSnapshot data,Func<uint,string?>? resolve=null,Func<uint,string?>? spell=null){
        using var doc=JsonDocument.Parse(data.Json);
        Duration=doc.RootElement.GetProperty("header").GetProperty("durationMs").GetInt32();
        var enemies=new Dictionary<ulong,Enemy>();
        foreach(var part in data.Parts){
            using var events=JsonDocument.Parse(part);
            foreach(var e in events.RootElement.EnumerateArray()){
                var ms=e.GetProperty("ms").GetInt32();
                var kind=e.GetProperty("kind").GetString();
                if(kind=="hp_gain"){
                    heals.Add((ms,e.GetProperty("after").GetInt64()-e.GetProperty("before").GetInt64()));
                    continue;
                }
                if(kind is not ("component" or "observed_loss"))continue;
                uint Number(string key)=>e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number?v.GetUInt32():0;
                if(Number("actor")!=1)continue;
                var id=Number("target");
                var did=Number("targetDid");
                if(!enemies.TryGetValue(id,out var enemy)){
                    var name=did==0?null:resolve?.Invoke(did);
                    enemies[id]=enemy=new(did,name??"Target "+id,0);
                }
                var key=e.GetProperty("action").GetString();
                var ability=Number("abilityDid");
                var resolved=ability==0?null:spell?.Invoke(ability);
                string action=key switch {
                    "whirlwind_attack"=>"Whirlwind Attack","melee_hate"=>"Melee + Hate",
                    "two_handed_melee"=>"Two-handed melee","ice_flowers"=>"Ice Flowers",
                    "melee"=>"Melee","unarmed"=>"Unarmed","ranged"=>"Ranged","trip"=>"Trip","sunder"=>"Sunder","moonlance"=>"Moonlance",
                    _=>Skills.Find(ability,"")?.Name??resolved??(ability==0?"Unassigned":"Ability "+ability)
                };
                int raw,loss;
                if(kind=="component"){raw=e.GetProperty("raw").GetInt32();loss=e.GetProperty("effective").GetInt32();}
                else{
                    int before=e.GetProperty("before").GetInt32(),after=e.GetProperty("after").GetInt32();
                    raw=before-after;loss=before-Math.Max(0,after);
                }
                hits.Add(new(ms,id,enemy,Number("flags"),raw,loss,action,ability,Number("cast"),0));
            }
        }
    }
    int CountAt(int ms){
        int lo=0,hi=hits.Count;
        while(lo<hi){int mid=(lo+hi)/2;if(hits[mid].Time<=ms)lo=mid+1;else hi=mid;}
        return lo;
    }
    public (Component[] Rows,long Healed) At(int ms,int seconds){
        int start=seconds==0?-1:ms-seconds*1000;
        int first=CountAt(start);
        var rows=new Component[CountAt(ms)-first];
        hits.CopyTo(first,rows,0,rows.Length);
        return (rows,heals.Where(h=>h.Ms>start && h.Ms<=ms).Sum(h=>h.Gain));
    }
}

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