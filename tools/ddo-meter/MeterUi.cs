using VoK.Sdk.Plugins;

namespace DdoMeter;

internal sealed class MeterUi(Plugin plugin) : IPluginUI, IDisposable
{
    Dashboard? form;
    readonly string traceFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DdoMeter");
    string? lastExportFolder;
    static void Open(string destination)
    {
        using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(destination) { UseShellExecute=true });
    }
    // Match the 36 px bitmap used by 0.7.1. The host can clip larger images.
    static Bitmap CreateToolbarIcon()
    {
        using var logo=SkillArt.Asset("brand")!;
        var bitmap=new Bitmap(36,36);
        bitmap.SetResolution(96,96);
        using var g=Graphics.FromImage(bitmap);
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(logo,new Rectangle(Point.Empty,bitmap.Size),0,0,logo.Width,logo.Height,GraphicsUnit.Pixel);
        return bitmap;
    }
    readonly Bitmap icon=CreateToolbarIcon();
    public Image ToolbarImage=>icon;
    public bool EnabledInCharacterSelection=>false;
    public float? FocusedOpacity=>1;
    public Tuple<int,int> MinSize=>Tuple.Create(480,400);
    public object UserInterfaceForm=>form is { IsDisposed:false } ? form : form=Create();

    string Command(string action)
    {
        switch(action)
        {
            case "Pause capture":
                var message=plugin.HasTrace?Command("Save trace"):"Capture paused.";
                plugin.SetCapture(false);
                return message;
            case "Resume capture": plugin.SetCapture(true); return "Capture resumed.";
            case "Focus Target": plugin.LockTarget(); return "Only damage against this target will count.";
            case "Clear focus": plugin.Follow(); return "Counting all attack targets.";
            case "Local probe":
                if(plugin.Probing)return plugin.EndProbe();
                lastExportFolder=Path.GetDirectoryName(plugin.StartProbe(Path.Combine(traceFolder,"Probes")));
                return "Saving locally. Stop probe when finished.";
            case "Trace 30s":
                if(plugin.Probing)return plugin.MarkProbe();
                plugin.StartTrace(); return "Recording locally for 30 seconds.";
            case "All fields 30s": plugin.StartTrace(true); return "Recording all fields locally for 30 seconds.";
            case "Open export folder":
                var folder=lastExportFolder ?? traceFolder;
                if(folder==traceFolder)Directory.CreateDirectory(folder);
                if(!Directory.Exists(folder))return "The last export folder is unavailable.";
                Open(folder);
                return "Opened export folder.";
            case "Open DDOBuilds":
                Open(MeterConnection.Origin+"/");
                return "Opened DDOBuilds in your browser.";
            case "Clear all data":
                if(plugin.HasTrace)return "Save the active trace before clearing data.";
                if(MessageBox.Show(form,"Clear Live, Instance and all previous fights from this session? Saved files will be kept.",
                    "Clear all data",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
                    return "Data kept.";
                plugin.ClearAllData();
                retry=null;
                return "Meter history cleared. Saved files kept.";
            case "Export build":
                using(var dialog=new SaveFileDialog{
                    Title="Export DDOBuilds draft",Filter="DDOBuilder character (*.DDOBuild)|*.DDOBuild",
                    DefaultExt="DDOBuild",FileName=$"Unbalanced-{DateTime.Now:yyyyMMdd-HHmmss}.DDOBuild"})
                {
                    if(dialog.ShowDialog(form)!=DialogResult.OK) return "Export canceled.";
                    plugin.ExportBuild(dialog.FileName);
                    lastExportFolder=Path.GetDirectoryName(dialog.FileName);
                    return "Build saved. Review the draft notes on import.";
                }
            case "Connect Discord": return Connect() is {} account?"Connected as @"+account.Username:"Connection canceled.";
            case "Upload Trace":
                return Upload();
            case "Save trace":
                var dir=traceFolder;
                Directory.CreateDirectory(dir);
                var file=$"{(plugin.HasTrace?"trace":"summary")}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json";
                plugin.Save(Path.Combine(dir,file));
                lastExportFolder=dir;
                return "Saved in %LOCALAPPDATA%\\DdoMeter\n"+file;
            default: throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    MeterConnection.Account? Connect()
    {
        using var cancel=new CancellationTokenSource();
        using var dialog=new Form {Text=MeterConnection.Label+" · Connect Discord",ClientSize=new Size(425,215),
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Dpi};
        var status=new Label {Text="Starting connection…",Left=18,Top=17,Width=390,Height=58};
        var code=new Label {Left=18,Top=80,Width=390,Height=52,TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Consolas",21,FontStyle.Bold)};
        var close=new Button {Text="Cancel",Left=290,Top=158,Width=110,Height=32,DialogResult=DialogResult.Cancel};
        dialog.Controls.AddRange([status,code,close]);
        dialog.CancelButton=close;
        MeterConnection.Account? linked=null;
        dialog.FormClosing+=(_,_)=>cancel.Cancel();
        dialog.Shown+=async (_,_)=>{
            try {
                linked=await MeterConnection.Connect((match,url)=>{
                    status.Text="Check this code in your browser before approving.\n"+MeterConnection.Origin;
                    code.Text=match;
                    Open(url);
                },cancel.Token);
                if(!dialog.IsDisposed) dialog.DialogResult=DialogResult.OK;
            } catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
            catch(Exception ex) {
                if(dialog.IsDisposed)return;
                code.Text="";
                status.Text=ex is InvalidOperationException?ex.Message:"Connection failed. Check your browser and try again.";
                close.Text="Close";
            }
        };
        return dialog.ShowDialog(form)==DialogResult.OK?linked:null;
    }

    UploadSnapshot? retry;
    UploadSnapshot? PickCompletion()
    {
        var rows=plugin.Completions.List();
        if(rows.Length==0)throw new InvalidOperationException(plugin.CompletionError??
            "No completed traces. Finish a quest or defeat a focused target while capturing.");
        using var picker=new Form {Text="Unbalanced · Completed traces",ClientSize=new Size(620,343),
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Dpi};
        var list=new ListView {Left=12,Top=38,Width=596,Height=249,View=View.Details,FullRowSelect=true,
            HideSelection=false,MultiSelect=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,ShowItemToolTips=true};
        list.Columns.Add("Completed",126);
        list.Columns.Add("Type",68);
        list.Columns.Add("Quest or target",211);
        list.Columns.Add("Time",92,HorizontalAlignment.Right);
        list.Columns.Add("Damage",77,HorizontalAlignment.Right);
        foreach(var row in rows)list.Items.Add(new ListViewItem(new[]{row.TimeText,row.Type,row.Place,row.Elapsed,row.Damage.ToString("N0")})
            {Tag=row.Id,ToolTipText=row.Place});
        var next=new Button{Text="Review upload",Left=480,Top=298,Width=128,Height=32,DialogResult=DialogResult.OK};
        var cancel=new Button{Text="Cancel",Left=376,Top=298,Width=96,Height=32,DialogResult=DialogResult.Cancel};
        picker.Controls.AddRange([list,next,cancel,new Label{Left=12,Top=11,Width=595,Height=24,
            Text=plugin.CompletionError??"Newest first  ·  Local time  ·  Damage excludes overkill"}]);
        var replay=new Button{Text="Replay",Left=12,Top=298,Width=98,Height=32};
        picker.Controls.Add(replay);
        replay.Click+=(_,_)=>{
            if(list.SelectedItems.Count!=1)return;
            try { new TracePlayback(plugin.Completions.Load((Guid)list.SelectedItems[0].Tag!)).Show(picker); }
            catch(Exception ex){ MessageBox.Show(picker,ex.Message,"Unable to open trace"); }
        };
        picker.AcceptButton=next;
        picker.CancelButton=cancel;
        list.SelectedIndexChanged+=(_,_)=>next.Enabled=replay.Enabled=list.SelectedItems.Count==1;
        list.DoubleClick+=(_,_)=>{if(next.Enabled)next.PerformClick();};
        picker.Shown+=(_,_)=>{ list.Items[0].Selected=true; list.Focus(); };
        if(picker.ShowDialog(form)!=DialogResult.OK || list.SelectedItems.Count!=1)return null;
        return plugin.Completions.Load((Guid)list.SelectedItems[0].Tag!);
    }
    string Upload()
    {
        var snapshot=PickCompletion();
        if(snapshot==null)return "Upload canceled.";
        if(retry?.Id!=snapshot.Id)retry=null;
        var account=MeterConnection.Load()??Connect();
        if(account==null)return "Upload canceled.";
        using var dialog=new Form {Text=MeterConnection.Label+" · Private upload",ClientSize=new Size(485,238),
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Dpi};
        void Caption(string text,int top,int height=22)=>dialog.Controls.Add(new Label{Text=text,Left=14,Top=top,Width=455,Height=height});
        Caption(snapshot.Description,12,34);
        Caption($"Summary + replay · {snapshot.Parts.Length} part(s) · {snapshot.Parts.Sum(p=>p.Length)/1024d:N1} KiB\nUses one daily slot. Names, chat and diagnostics stay local.",47,40);
        Caption("Connected as @"+account.Username,100);
        var status=new Label {Left=14,Top=132,Width=455,Height=40};
        var send=new Button {Text=retry==null?"Upload both":"Retry both",Left=347,Top=185,Width=122,Height=32};
        var cancel=new Button {Text="Cancel",Left=233,Top=185,Width=100,Height=32,DialogResult=DialogResult.Cancel};
        dialog.Controls.AddRange([status,send,cancel]);
        dialog.CancelButton=cancel;
        dialog.FormClosing+=(_,e)=>e.Cancel=!send.Enabled && dialog.DialogResult!=DialogResult.OK && e.CloseReason==CloseReason.UserClosing;
        send.Click+=async (_,_)=>{
            send.Enabled=cancel.Enabled=false;
            status.Text="Uploading summary and replay…";
            try {
                retry=snapshot;
                await RunUpload.Send(MeterConnection.Origin,account.Device,snapshot);
                retry=null;
                dialog.DialogResult=DialogResult.OK;
            }
            catch(Exception ex) {
                status.Text=ex is InvalidOperationException ? ex.Message : "Upload interrupted. Retry to resume.";
            }
            finally {send.Enabled=cancel.Enabled=true;}
        };
        return dialog.ShowDialog(form)==DialogResult.OK?"Summary and replay uploaded.":"Upload canceled.";
    }

    Dashboard Create()
    {
        var preference=Path.Combine(traceFolder,"live-window.txt");
        try
        {
            if(File.Exists(preference) && int.TryParse(File.ReadAllText(preference),out int duration) &&
                LiveWindow.Presets.Contains(duration))plugin.WindowSeconds=duration;
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
        void SetDuration(int seconds)
        {
            plugin.WindowSeconds=seconds;
            try { Directory.CreateDirectory(traceFolder); File.WriteAllText(preference,seconds.ToString()); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
        var window=new Dashboard(plugin.Version.ToString(),plugin.View,Command,()=>plugin.TraceStatus,plugin.IconBytes,capturing:plugin.Capturing,focus:plugin.FocusState,setDuration:SetDuration,probing:()=>plugin.Probing);
        window.AutoSave.Checked=plugin.Completions.Enabled;
        window.AutoSave.Click+=(_,_)=>{
            try { plugin.Completions.Enabled=window.AutoSave.Checked; }
            catch(Exception ex) { window.AutoSave.Checked=plugin.Completions.Enabled; window.Notify(ex.Message); }
        };
        var overkill=Path.Combine(traceFolder,"count-overkill.txt");
        window.Overkill.Checked=plugin.CountOverkill=File.Exists(overkill);
        window.Overkill.Click+=(_,_)=>{
            try {
                if(window.Overkill.Checked) { Directory.CreateDirectory(traceFolder); File.WriteAllText(overkill,"enabled"); }
                else File.Delete(overkill);
                plugin.CountOverkill=window.Overkill.Checked;
                window.RefreshFrame();
            } catch(Exception ex) { window.Overkill.Checked=plugin.CountOverkill; window.Notify(ex.Message); }
        };
        bool saveFailed=false;
        var timer=new System.Windows.Forms.Timer { Interval=100 };
        timer.Tick+=(_,_)=>{
            plugin.Tick();
            if(!plugin.TraceDue) saveFailed=false;
            else if(!saveFailed)
            {
                try { window.Notify(Command("Save trace")); }
                catch(Exception ex) { window.Notify(ex.Message); saveFailed=true; }
            }
            window.RefreshFrame();
        };
        window.Disposed+=(_,_)=>{
            timer.Dispose();
            if(plugin.Probing)plugin.EndProbe("window_closed");
        };
        timer.Start();
        return window;
    }
    public void Dispose()
    {
        if(form is { IsDisposed:false } f)
        {
            if(f.InvokeRequired) f.BeginInvoke(f.Dispose);
            else f.Dispose();
        }
        icon.Dispose();
    }
}