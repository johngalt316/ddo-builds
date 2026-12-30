using DdoMeter;
using ImGuiNET;
using System.Numerics;
using System.Text.Json;

namespace Unbalanced;

// The damage meter: live and instance breakdowns, timeline and in-game replay. Development builds only.
internal sealed class LocalReplay(UploadSnapshot data,Func<uint,string?>? resolve=null,Func<uint,string?>? spell=null)
    : CombatReplay(data.Json,data.Parts,resolve,spell,ability=>Skills.Find(ability,"")?.Name);

public sealed partial class Plugin
{
    readonly BarColors barColors=new();
    int group,window=10,replayWindow,playbackMs;
    bool timeline,diagnostics,overkill,replayRaw;
    long playAt;
    LocalReplay? replay;
    readonly Dictionary<string,nint> icons=new();
    string Prefs=>Path.Combine(Home,"dh5-ui.json");
    void LoadPreferences(){
        try{
            using var doc=JsonDocument.Parse(File.ReadAllText(Prefs));
            var r=doc.RootElement;
            int seconds=r.GetProperty("window").GetInt32();
            if(LiveWindow.Presets.Contains(seconds))window=seconds;
            overkill=r.GetProperty("overkill").GetBoolean();
            if(r.TryGetProperty("diagnostics",out var d))diagnostics=d.GetBoolean();
        }catch{ }
    }
    void SavePreferences(){
        try{Directory.CreateDirectory(Home); File.WriteAllText(Prefs,JsonSerializer.Serialize(new {window,overkill
            ,diagnostics
        }));}
        catch{note="Could not save display preferences.";}
    }
    void Icon(string action,Vector2 pos){
        if((spellIcons.GetValueOrDefault(action)??Skills.Find(0,action)) is not {} skill)return;
        if(!icons.TryGetValue(action,out var id)){
            try{
                byte[]? png=null;
                try {png=game?.ImageExporter?.GetPngImageBytes(skill.ImageId);}catch{ }
                if(png==null || png.Length==0){
                    using var resource=typeof(Plugin).Assembly.GetManifestResourceStream("Art."+skill.Asset+".png");
                    if(resource!=null){using var s=new MemoryStream();resource.CopyTo(s);png=s.ToArray();}
                }
                if(png is {Length:>0})id=ImGui.LoadTexture(png);
            }catch{ }
            icons[action]=id;
        }
        if(id!=0)ImGui.GetWindowDrawList().AddImage(id,pos,pos+new Vector2(Font*1.13f));
    }
    void MeterView(bool live){
        var now=Now;
        PersonalRun current;
        Zone location;
        Component[] events;
        AttackRoll[] rolls;
        Dictionary<string,double> alive;
        long elapsed,healed;
        string label;
        lock(gate){
            current=live && single!=null?single:run;location=current.FirstDamageZone??(current.Focus!=0?zone.ForTarget():zone);
            if(!live && location.IsExplorer){
                ZoneHeading(location,location.Place);
                Text("Instance recording is off in explorer zones.");
                ImGui.PushTextWrapPos(0);Text("Use Live or open Utilities to create a single target trace.");ImGui.PopTextWrapPos();
                if(ImGui.Button("Utilities"))page=Array.IndexOf(Pages,"Utilities");
                return;
            }
            elapsed=(current.End??now)-(current.Start??now);
            long cutoff=live?(capturing?now:current.End??now)-window*1000L:long.MinValue;
            events=current.Events.Where(x=>x.Time>cutoff).ToArray();
            rolls=current.Rolls.Where(x=>x.Time>cutoff).ToArray();
            alive=current.Alive(cutoff,current.End??now);
            healed=current.Gains.Where(x=>x.Time>cutoff).Sum(x=>(long)x.After-x.Before);
            label=current.Focus==0?location.Place:current.Targets.GetValueOrDefault(current.Focus)?.Name??"Single target";
        }
        if(!live && location.QuestId!=0)label+=" · "+(current.Group.Value switch {"party"=>"Party","solo"=>"Solo",_=>"Group unknown"});
        ZoneHeading(location,current.Focus!=0 && location.IsExplorer?location.Place:label);
        if(current.Focus!=0 && location.IsExplorer)Color(Mint,label);
        if(live){
            ImGui.SetNextItemWidth(Font*6);
            if(ImGui.BeginCombo("##window",LiveWindow.Label(window))){
                foreach(int sec in LiveWindow.Presets)if(ImGui.Selectable(LiveWindow.Label(sec),window==sec)){window=sec;SavePreferences();}
                ImGui.EndCombo();
            }
        } else {
            AutoSaveOption();
            if(Width>Font*23)Next();
            Color(Muted,(current.Partial?"Partial  ":"")+Time(elapsed));
        }
        double seconds=live?window:Math.Max(.001,elapsed/1000d);
        var total=Stats(events,healed,seconds,overkill);
        if(rolls.Length>0)Text(Breakdown.MissRates(rolls));
        if(!capturing)Color(Gold,"Capture paused");
        else if(current.End!=null)Color(Mint,current.Focus==0?"Quest complete":"Target defeated");
        else if(current.Start==null)Color(Muted,"Waiting for first action");
        if(current.Missed>0)Color(Gold,$"{current.Missed} missing target scales");
        if(!live){
            if(Choice("Breakdown",!timeline))timeline=false;Next();
            if(Choice("Timeline",timeline))timeline=true;
        }
        if(live || !timeline){
            if(!live && Width>Font*21)Next();
            Grouped(events,total,seconds,overkill,rolls,alive);
        }else DrawTimeline(events,current.Start??now,seconds);
        if(live && diagnostics){
            ImGui.Separator();Text("Damage source: "+FeedStatus);Color(Gold,"Recent activity");
            foreach(var hit in events.TakeLast(5).Reverse())Text($"{hit.Enemy.Name}  ·  {hit.Kind}  {hit.Raw:N0}");
        }
        if(history.Warning!=null)Color(Gold,history.Warning);
    }
    static long Stats(Component[] events,long healed,double seconds,bool overkill){
        long total=events.Sum(x=>(long)(overkill?x.Raw:x.Loss));
        Color(Mint,$"{total/seconds:N1} DPS");Next();Text(Qty(total)+" damage");
        if(Width>Font*23)Next();
        Color(Muted,$"{events.Length} components   +{Qty(healed)} HP");
        return total;
    }
    void Grouped(Component[] events,long total,double seconds,bool raw,AttackRoll[]? rolls=null,Dictionary<string,double>? alive=null){
            ImGui.SetNextItemWidth(Font*8);
            string[] modes=["Ability","Damage type","Target"];
            if(ImGui.BeginCombo("##group",modes[group])){
                for(int i=0;i<modes.Length;i++)if(ImGui.Selectable(modes[i],group==i))group=i;
                ImGui.EndCombo();
            }
            ImGui.Separator();
            DrawRows(events,total,seconds,modes[group],raw,rolls,group==2?alive:null);
    }
    void DrawRows(Component[] events,long total,double seconds,string heading,bool overkill,AttackRoll[]? rolls=null,Dictionary<string,double>? alive=null){
        bool ability=group==0;
        var rows=Breakdown.Rows(events,group,overkill,barColors);
        var draw=ImGui.GetWindowDrawList();
        float w=Width,f=Font,gap=f*.55f,right=w-f*.35f;
        var muted=ImGui.GetColorU32(Muted);
        var ink=ImGui.GetColorU32(ImGuiCol.Text);
        static float Measure(string text)=>ImGui.CalcTextSize(text).X;
        string Number(double n)=>Qty((long)Math.Round(n));
        var values=rows.Select(r=>(Damage:Qty(r.Amount),Dps:Number(r.Amount/(alive?.GetValueOrDefault(r.Name,1)??seconds)),
            Dpc:r.PerCast is double avg?Number(avg):"—")).ToArray();
        float Column(string title,IEnumerable<string> cells)=>Math.Max(Measure(title),cells.Select(Measure).DefaultIfEmpty().Max())+gap;
        float dps=right-(ability?Column("DPC",values.Select(v=>v.Dpc)):0);
        float damage=dps-Column("DPS",values.Select(v=>v.Dps));
        float left=damage-Column("Damage",values.Select(v=>v.Damage));
        bool stacked=left<f*7;
        float height=f*(stacked?2.56f:1.48f);
        void Right(Vector2 origin,float end,string text,uint color)=>
            draw.AddText(origin+new Vector2(end-Measure(text),0),color,text);
        void Columns(Vector2 pos,string amount,string rate,string perCast,uint color){
            if(stacked)pos.Y+=f*1.13f;
            Right(pos,damage,amount,color);
            Right(pos,dps,rate,color);
            if(ability)Right(pos,right,perCast,color);
        }
        var header=ImGui.GetCursorScreenPos();
        draw.AddText(header+new Vector2(f*.35f,0),muted,heading);
        Columns(header,"Damage","DPS","DPC",muted);
        ImGui.InvisibleButton("##columns",new Vector2(w,height-f*.18f));
        if(ImGui.IsItemHovered() && ability){
            ImGui.BeginTooltip();Text("DPS   Damage per second");Text("DPC   Damage per cast");ImGui.EndTooltip();
        }
        if(alive!=null && ImGui.IsItemHovered()){
            ImGui.BeginTooltip();Text("DPS   Damage per second alive, from its first damage");ImGui.EndTooltip();
        }
        if(rows.Length==0)Color(Muted,"No personal damage in this interval.");
        for(int i=0;i<rows.Length;i++){
            var row=rows[i];
            var pos=ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##row"+i,new Vector2(w,height));
            bool hovered=ImGui.IsItemHovered();
            draw.AddRectFilled(pos,pos+new Vector2(w,height),hovered?0x693e3934u:0x402b2927u,3);
            float fill=w*row.Amount/Math.Max(1,total);
            if(fill>0)draw.AddRectFilled(pos,pos+new Vector2(fill,height),
                ImGui.GetColorU32(row.Tint with {W=hovered?.50f:.32f}),3);
            draw.AddRectFilled(pos,pos+new Vector2(Math.Max(2,f*.19f),height),ImGui.GetColorU32(row.Tint),2);
            float x=f*.47f;
            if(ability){
                Icon(row.Name.Replace(" (inferred)",""),pos+new Vector2(x,.16f*f));
                x+=f*1.4f;
            }
            float room=(stacked?right:left)-x;
            string name=row.Name;
            if(Measure(name)>room){
                int len=name.Length;
                while(len>0 && Measure(name[..len])+Measure("…")>room)len--;
                name=name[..len]+"…";
            }
            var line=pos+new Vector2(0,f*.19f);
            draw.AddText(line+new Vector2(x,0),ink,name);
            var v=values[i];
            Columns(line,v.Damage,v.Dps,v.Dpc,ink);
            if(hovered){
                ImGui.BeginTooltip();
                Color(row.Tint,row.Name);
                if(ability && attackStyles.TryGetValue(row.Name.Replace(" (inferred)",""),out var style))Text(style+" attack");
                Text($"{row.Amount:N0} damage  /  {row.Hits} components  /  {row.Casts} casts");
                if(alive?.TryGetValue(row.Name,out var lived)==true)Text($"Alive: {lived:0.0}s");
                if(ability && Breakdown.Spread(events.Where(x=>row.Name==Breakdown.Key(x,0)),overkill) is {} spread){
                    Text($"Targets: {spread.Targets:0.0} average");
                    Text("DPT: "+Number(spread.PerTarget));
                }
                if(ability && rolls?.Where(x=>x.Ability==row.Name).ToArray() is {Length:>0} own)Text("Attacks: "+Breakdown.Misses(own));
                foreach(var g in events.Where(x=>row.Name==Breakdown.Key(x,group)).GroupBy(x=>x.Kind))
                    Text($"{g.Key}   {g.Sum(x=>(long)(overkill?x.Raw:x.Loss)):N0}");
                ImGui.EndTooltip();
            }
        }
    }
    void DrawTimeline(Component[] events,long start,double seconds){
        if(events.Length==0){Color(Muted,"Waiting for damage.");return;}
        var history=new DamageHistory();
        foreach(var hit in events)history.Add(hit.Time-start,"Self",Breakdown.Key(hit,0),overkill?hit.Raw:hit.Loss);
        var chart=history.Snapshot(seconds,true);
        var palette=chart.Series.Select(s=>barColors.For(0,s.Name)).ToArray();
        double peak=Enumerable.Range(0,chart.Count).Max(i=>chart.Series.Sum(s=>chart.Rate(s,i)));
        Text($"Peak {peak:N0} DPS");
        var origin=ImGui.GetCursorScreenPos();
        var w=Width;float h=Math.Clamp(ImGui.GetContentRegionAvail().Y-Font*6,80,320);
        var draw=ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin,origin+new Vector2(w,h),0x69221d17,4);
        float step=w/chart.Count;
        for(int i=0;i<chart.Count;i++){
            float y=h;
            for(int j=0;j<chart.Series.Length;j++){
                float dy=(float)(chart.Rate(chart.Series[j],i)/Math.Max(1,peak)*h);
                if(dy>0)draw.AddRectFilled(origin+new Vector2(i*step,y-dy),origin+new Vector2((i+1)*step-1,y),ImGui.GetColorU32(palette[j]));
                y-=dy;
            }
        }
        ImGui.InvisibleButton("##chart",new Vector2(w,h));
        if(ImGui.IsItemHovered()){
            int i=Math.Clamp((int)((ImGui.GetMousePos().X-origin.X)/step),0,chart.Count-1);
            ImGui.BeginTooltip();Text(Time(i*chart.Step*1000L));
            foreach(var series in chart.Series)Text($"{series.Name}  {chart.Rate(series,i):N0} DPS");
            ImGui.EndTooltip();
        }
        Text("0:00");ImGui.SameLine(w*.45f);Text(Time((long)(seconds*500)));ImGui.SameLine(w-Font*5);Text(Time((long)(seconds*1000)));
        for(int j=0;j<chart.Series.Length;j++)Color(palette[j],chart.Series[j].Name);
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
