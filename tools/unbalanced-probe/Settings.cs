using DdoMeter;
using ImGuiNET;
using System.Diagnostics;
namespace Unbalanced;

public sealed partial class Plugin
{
    static void Launch(string path){using var p=Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
    void Background(Func<Task> work){
        if(working)return;
        working=true;
        _=Task.Run(async ()=>{
            try {await work();}
            catch(OperationCanceledException){note="Canceled.";}
            catch(Exception ex){note=ex is InvalidOperationException ? ex.Message:"Operation failed. Check the selected file or connection.";}
            finally {working=false;}
        });
    }
    volatile string? loginName;
    volatile bool relink;
    async Task ReviewUpload(Guid id){
        var account=relink?null:MeterConnection.Load();
        if(account==null){
            linkCancel=new();
            try{
                account=await MeterConnection.Connect((code,url)=>{linkCode=code;Launch(url);},linkCancel.Token);
                relink=false;
            }finally{linkCode="";linkCancel.Dispose();linkCancel=null;}
        }
        if(chosen?.Id!=id)return;
        loginName=account.Username;
        confirmSend=true;
    }
    internal static string ExportFileName(string? character,DateTime now){
        var invalid=Path.GetInvalidFileNameChars();
        var name=new string((character??"").Select(c=>invalid.Contains(c)?'_':c).ToArray()).Trim(' ','.');
        return $"Unbalanced-{(name.Length>0?name+"-":"")}{now:yyyyMMdd-HHmmss-fff}.DDOBuild";
    }
    async Task Export(){
        if(game==null)return;
        note="Reading equipped items and bonuses…";
        var build=await CharacterSnapshot.ReadAsync(game,examinations,(done,total)=>note=$"Reading equipped items… {done}/{total}");
        Directory.CreateDirectory(Home);
        var file=ExportFileName(build.ActiveName,DateTime.Now);
        BuildExport.Create(build).Save(Path.Combine(Home,file));
        note="Saved "+file+". "+(build.IncompleteEquipment.Count>0
            ?"Incomplete item details for "+string.Join(", ",build.IncompleteEquipment)+"."
            :$"{build.Gear.Count} equipped items. Enhancement ranks may be incomplete.");
    }
    void Utilities(){
        Zone current;PersonalRun? target;bool available;string targetName;
        lock(gate){
            current=zone;target=single;
            available=capturing && selected!=0 && selected!=self && !timer.Loading;
            targetName=target?.Targets.GetValueOrDefault(target.Focus)?.Name??"Selected target";
        }
        Color(Gold,(current.CharacterName??"Active character")+"   ·   "+current.ClassText);
        if(current.IsExplorer)ZoneHeading(current,current.Place);
        if(target==null){
            ImGui.BeginDisabled(!available);
            if(ImGui.Button("Create Single Target Trace"))lock(gate)CreateTarget();
            ImGui.EndDisabled();
            if(!available)Color(Muted,capturing?"Select a target to start.":"Enable capture to start.");
        }else{
            Color(Mint,targetName+" · "+(target.End!=null?"Finishing…":target.Start!=null?"Recording":"Waiting for first attack"));
            if(target.End==null && ImGui.Button("Cancel Single Target Trace")){
                lock(gate)if(single==target && target.End==null){single=null;note="Single target trace canceled.";}
            }
        }
#if DEV
        if(ImGui.Checkbox("Count overkill",ref overkill))SavePreferences();
#endif
        ImGui.Separator();
        Color(Gold,"Data");
        static string RetentionLabel(int d)=>d==0?"Permanent":d+" days";
        Text("Keep local traces");Next();
        ImGui.SetNextItemWidth(Font*8);
        if(ImGui.BeginCombo("##retention",RetentionLabel(history.Days))){
            foreach(int days in CompletionStore.Periods){
                if(ImGui.Selectable(RetentionLabel(days),history.Days==days) && days!=history.Days){
                    try{
                        history.SetRetention(days);
                        note=days==0?"Saved traces will be kept permanently.":"Removing local traces older than "+days+" days.";
                    }catch{note="Could not change trace retention.";}
                }
            }
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered()){
            ImGui.BeginTooltip();Text("Applies to existing and future saved traces.");Text("Published runs and standalone exports are unaffected.");ImGui.EndTooltip();
        }
        if(ImGui.Button("Export build"))Background(Export);
        if(Width>Font*21)Next();
        if(ImGui.Button("Open export folder")){
            try{Directory.CreateDirectory(Home);Launch(Home);}catch{note="Could not open folder.";}
        }
        if(Width>Font*21)Next();
        if(ImGui.Button("Open DDOBuilds")){try{Launch(MeterConnection.Origin);}catch{note="Could not open browser.";}}
        if(!confirmClear){
            Next();if(ImGui.Button("Clear all data"))confirmClear=true;
        }else{
            Text("Clear session history? Saved files stay on disk.");
            if(ImGui.Button("Clear session")){
                lock(gate){timer=new();ResetRun();history.ClearSession();refreshAt=0;}
                confirmClear=false;note="Session cleared.";
            }
            Next();if(ImGui.Button("Keep data"))confirmClear=false;
        }
        if(working)Text("Working…");
        ImGui.PushTextWrapPos(0);Text(note);ImGui.PopTextWrapPos();
        DrawMaps();
#if DEV
        ImGui.Separator();Color(Gold,"Diagnostics");
        if(ImGui.Checkbox("Show live diagnostics",ref diagnostics))SavePreferences();
        DrawProbe();
#endif
    }
    internal static (string Title,string Stats,string Date) TraceLabel(Completion row){
        bool target=row.Type=="Target";
        string name=row.Place;
        if(!target && !name.Contains(" · ")){
            // Existing archives use a single space before the tier.
            foreach(var tier in new[]{" Heroic "," Epic "," Legendary "}){
                int at=name.LastIndexOf(tier,StringComparison.Ordinal);
                if(at>0){name=name[..at]+" · "+name[(at+1)..];break;}
            }
        }
        string duration=TimeSpan.FromMilliseconds(row.Duration).ToString(row.Duration>=3600000?@"h\:mm\:ss":row.Duration<60000?@"mm\:ss\.fff":@"mm\:ss");
        string stats=duration;
#if DEV
        string amount=row.Damage>=1000000?$"{row.Damage/1e6:0.##}M":row.Damage>=10000?$"{row.Damage/1e3:0.#}K":Qty(row.Damage);
        double dps=row.Damage*1000d/Math.Max(1,row.Duration);
        string rate=dps>=10000?Qty((long)Math.Round(dps)).ToUpperInvariant():dps.ToString("N1");
        stats+=$" · {amount} damage · {rate} DPS";
#endif
        var who=string.IsNullOrWhiteSpace(row.CharacterName)?"Character not recorded":row.CharacterName;
        if(row.World!=null)who+=" ("+row.World+")";
        string kind=target?"Single target":row.Participation switch {"party"=>"Party instance","solo"=>"Solo instance",_=>"Instance · Group unknown"};
        return ($"{who} · {name}",$"{kind} · {stats}",row.At.ToLocalTime().ToString("MMM d, h:mm tt"));
    }
    static bool TraceEntry(Completion row,bool selectable){
        var label=TraceLabel(row);
        var start=ImGui.GetCursorScreenPos();
        float w=Width,pad=Font*.32f;
        string[] lines=[label.Title,label.Stats,label.Date];
        float[] heights=lines.Select(s=>ImGui.CalcTextSize(s,false,w-2*pad).Y+pad).ToArray();
        float h=heights.Sum()+pad;
        bool click=selectable && ImGui.Selectable("##"+row.Id,false,ImGuiSelectableFlags.None,new System.Numerics.Vector2(w,h));
        if(!selectable)ImGui.Dummy(new System.Numerics.Vector2(w,h));
        var draw=ImGui.GetWindowDrawList();
        var origin=start+new System.Numerics.Vector2(pad,pad);
        for(int i=0;i<lines.Length;i++){
            draw.AddText(ImGui.GetFont(),Font,origin,ImGui.GetColorU32(i==0?Gold:i==1?Mint:Muted),lines[i],w-2*pad);
            origin.Y+=heights[i];
        }
        ImGui.Separator();
        return click;
    }
    UploadSnapshot? review;
    void Picker(){
        if(chosen==null){
            Color(Gold,"Completed traces");Next();
            if(ImGui.Button("Refresh"))ListTraces();
            if(choices.Length==0)Text("No completed traces yet.");
            foreach(var row in choices){
                if(TraceEntry(row,true)){
                    try{
                        var loaded=history.Load(row.Id);
#if DEV
                        replay=new LocalReplay(loaded,did=>reader?.Name(did,VoK.Sdk.Enums.DdoProperty.Name),did=>Spell(did)?.Name);
                        playbackMs=replay.Duration;playAt=0;replayWindow=0;replayRaw=false;
#endif
                        review=loaded;chosen=row;confirmSend=false;note="";
                    }catch{note="Could not read that recording.";}
                }
            }
        }else if(review!=null){
            var row=chosen;
            if(ImGui.Button("Completed traces") && !working){ListTraces();return;}
            if(Width>Font*9)Next();
            ImGui.BeginDisabled(working || confirmSend);
            if(ImGui.Button("Upload Trace") && !working && !confirmSend){
#if DEV
                playAt=0;
#endif
                note="";
                Background(()=>ReviewUpload(row.Id));
            }
            ImGui.EndDisabled();
            Color(Gold,TraceLabel(row with {CharacterName=review?.Build?.CharacterName??row.CharacterName}).Title);
            if(working && linkCode.Length>0){
                ImGui.PushTextWrapPos(0);
                Text("Log in to DDO Builds with Discord in your browser, then match this code to connect Unbalanced.");
                ImGui.PopTextWrapPos();
                Color(Mint,linkCode);
                if(ImGui.Button("Cancel login"))linkCancel?.Cancel();
            }
            else if(working)Text("Working…");
            else if(!confirmSend){
#if DEV
                if(replay!=null)PlayRecording(replay);
#else
                Text(TraceLabel(row).Stats);
                ImGui.PushTextWrapPos(0);Text("To watch this run on the dungeon map, open DDOBuilds and choose Dungeons.");ImGui.PopTextWrapPos();
#endif
            }
            else if(review?.Build==null){
                if(ImGui.Button("Cancel upload")){confirmSend=false;return;}
                ImGui.PushTextWrapPos(0);Text("No build was saved with this run. Only attach your current character if it matches the recording.");ImGui.PopTextWrapPos();
                if(ImGui.Button("Attach current character and build")){
                    var owner=self;
                    Background(async ()=>{
                        var attached=await CaptureBuild(owner,"attached_later");
                        if(attached==null)throw new InvalidOperationException("Build unavailable. Check your active character.");
                        if(!string.IsNullOrEmpty(row.CharacterName) && row.CharacterName!=attached.CharacterName)
                            throw new InvalidOperationException("Switch to "+row.CharacterName+" before attaching a build.");
                        if(review?.Id==row.Id)review=review with {Build=attached};
                        note="Attached for this upload only.";
                    });
                }
            }
            else{
                ImGui.PushTextWrapPos(0);
                var upload=review;
                var attached=upload.Build;
                Color(Gold,attached.CharacterName+" · Build snapshot");
                Text("DDO Builds account @"+loginName);
                Text("Build captured "+attached.CapturedAt.ToLocalTime().ToString("MMM d, yyyy h:mm tt"));
                Text("Publish to the DDOBuilds leaderboard? Anyone can view this character’s name, server, build, combat summary and full replay, including where you moved and where monsters died.");
                Text("The build can include gear, feats, enhancements and past lives. Uses one upload slot. Limit 4 MiB compressed.");
                ImGui.PopTextWrapPos();
                if(ImGui.Button("Publish trace and build")){
                    confirmSend=false;
                    Background(async ()=>{
                        var account=MeterConnection.Load();
                        if(account==null || account.Username!=loginName){
                            loginName=null;
                            throw new InvalidOperationException("Login changed. Review the upload again.");
                        }
                        try{await RunUpload.Send(MeterConnection.Origin,account.Device,upload);}
                        catch(MeterLoginRequired){relink=true;await ReviewUpload(row.Id);return;}
                        note="Published trace and build.";
                    });
                }
                Next();if(ImGui.Button("Cancel"))confirmSend=false;
            }
        }
        ImGui.PushTextWrapPos(0);Text(note);ImGui.PopTextWrapPos();
    }
}
