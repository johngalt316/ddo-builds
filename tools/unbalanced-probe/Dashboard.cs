using DdoMeter;
using ImGuiNET;
using System.Numerics;
using System.Diagnostics;
using System.Text.Json;

namespace Unbalanced;

public sealed partial class Plugin
{
    static readonly Vector4 Gold=new(1,.81f,.37f,1),Mint=new(.44f,.91f,.74f,1),Muted=new(.69f,.75f,.81f,1);
    static void Text(string s)=>ImGui.TextUnformatted(s);
    static void Color(Vector4 c,string s)=>ImGui.TextColored(c,s.Replace("%","%%"));
    static void Next()=>ImGui.SameLine();
    static float Width=>ImGui.GetContentRegionAvail().X;
    static float Font=>ImGui.GetFontSize();
    static string Time(long ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(ms>=3600000?@"h\:mm\:ss":@"mm\:ss\.f");
    static string Qty(long n)=>n>=1000000?$"{n/1e6:0.##}m":n>=100000?$"{n/1e3:0.#}k":n.ToString("N0");
    static bool Choice(string label,bool selected,float width=0){
        if(selected)ImGui.PushStyleColor(ImGuiCol.Text,Gold);
        bool clicked=ImGui.Button(label,new Vector2(width,0));
        if(selected)ImGui.PopStyleColor();
        return clicked;
    }
    // This is the published plugin. It records, saves and uploads runs and has no damage meter.
    static readonly string[] Pages=["Runs","Utilities"];
    int page;
    bool confirmClear,confirmSend;
    Completion[] choices=[];
    Completion? chosen;
    CancellationTokenSource? linkCancel;
    volatile bool working;
    string linkCode="";
    public void ImGui_Render(){
        // Dungeon Helper can call this while the window is hidden, so the check belongs here.
        if(!WindowVisible)return;
        bool open=true;
        ImGui.SetNextWindowSize(new Vector2(492,430),ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(300,260),new Vector2(4096,4096));
        var visible=ImGui.Begin("Unbalanced  "+Version+BuildLabel+"###UnbalancedMeter",ref open,ImGuiWindowFlags.NoCollapse);
        if(!open)WindowVisible=false;
        try{
            if(!visible)return;
            bool focus;lock(gate)focus=single!=null;
            bool on=capturing;
            if(ImGui.Checkbox(focus?"Capture (single target active)":"Capture",ref on)){
                lock(gate){
                    capturing=on;
                    if(on){timer=new();ResetRun();refreshAt=0;}
                    else {
                        MergeDamage(true);
                        FinishTarget(true);single=null;run.Flush(Now,true);run.End??=Now;run.Partial=true;}
                }
            }
            if(Width>Font*(focus?40:29))Next();
            for(int i=0;i<Pages.Length;i++){
                if(i!=0)Next();
                if(Choice(Pages[i],page==i) && page!=i){
                    confirmSend=false;page=i;
                    if(Pages[i]=="Runs" && chosen==null)ListTraces();
                }
            }
            ImGui.Separator();
            if(Pages[page]=="Utilities")Utilities();
            else{
                if(chosen==null)RecordingStatus();
                Picker();
            }
        }finally{ImGui.End();}
    }
    static void ZoneHeading(Zone location,string label){
        ImGui.PushTextWrapPos(0);
        Color(Gold,label+(location.Difficulty=="Unknown"?"":" · "+location.Difficulty));
        ImGui.PopTextWrapPos();
    }
    void ListTraces(){
        CloseTrace();note="";
        try{choices=history.List();}
        catch{choices=[];note="Could not open completed traces.";}
    }
    void CloseTrace(){
        chosen=null;review=null;confirmSend=false;
    }
    void AutoSaveOption(){
        if(ImGui.Checkbox("Auto Save completions",ref autoSave)){
            try {history.Enabled=autoSave;}catch{autoSave=history.Enabled;note="Could not change local saving.";}
        }
    }
    void RecordingStatus(){
        Zone location;string state;bool partial;long elapsed;
        lock(gate){
            location=run.FirstDamageZone??zone;partial=run.Partial;
            elapsed=(run.End??Now)-(run.Start??Now);
            state=!capturing?"Capture paused":location.IsExplorer?"Instance recording is off in explorer zones.":
                run.End!=null?"Quest complete":run.Start==null?"Waiting for first action":"Recording";
        }
        ZoneHeading(location,location.Place);
        Color(state is "Recording" or "Quest complete"?Mint:Muted,state+(elapsed>0 && !location.IsExplorer?"  "+Time(elapsed)+(partial?"  Partial":""):""));
        AutoSaveOption();
        if(history.Warning!=null)Color(Gold,history.Warning);
        ImGui.Separator();
    }
}
