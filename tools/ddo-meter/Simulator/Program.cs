using System.Drawing.Imaging;
using System.Diagnostics;

namespace DdoMeter;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        var sim=new Encounter();
        using var window=new Dashboard(typeof(Program).Assembly.GetName().Version!.ToString(3), sim.Frame,
            sim.Command,()=>sim.Status,simulated:true,focus:sim.FocusState,setDuration:s=>sim.WindowSeconds=s);
        void Render(string path,string name,Form? target=null)
        {
            window.RefreshFrame();
            var capture=target??window;
            using var bmp=new Bitmap(capture.ClientSize.Width,capture.ClientSize.Height);
            using var full=new Bitmap(capture.Width,capture.Height);
            capture.DrawToBitmap(full,new Rectangle(Point.Empty,full.Size));
            var origin=capture.PointToScreen(Point.Empty);
            using var g=Graphics.FromImage(bmp);
            g.DrawImageUnscaled(full,capture.Left-origin.X,capture.Top-origin.Y);
            bmp.Save(Path.Combine(path,name+".png"),ImageFormat.Png);
        }
        if(args is ["--render",var path])
        {
            Directory.CreateDirectory(path);
            window.StartPosition=FormStartPosition.Manual;
            window.Location=new Point(-24000,-24000);
            window.ShowInTaskbar=false;
            window.Show();
            Application.DoEvents();
            window.Board.CreateControl();
            Render(path,"live");
            if(window.Board.Capacity<10 || window.Popup!=null) throw new InvalidOperationException("Live should start with ten rows and no popup");
            var instanceDamage=sim.Frame(false).Total;
            foreach(ToolStripMenuItem preset in window.WindowMenu.Items)
            {
                preset.PerformClick();
                if(sim.Frame(true).Seconds!=(int)preset.Tag! || sim.Frame(false).Total!=instanceDamage || !preset.Checked)
                    throw new Exception("Rolling duration");
            }
            window.WindowMenu.Items[3].PerformClick();
            window.PerCast.PerformClick(); Render(path,"dpc");
            if(!window.Board.ByCast)throw new Exception("DPC panel");
            window.PerSecond.PerformClick();
            window.WindowMenu.Items[1].PerformClick();
            window.Board.Choose(2); Render(path,"skill");
            window.SelectPage(1); Render(path,"instance");
            if(window.Board.ShowRecent || window.Board.Capacity<10)throw new Exception("Hidden activity");
            window.PerCast.PerformClick(); Render(path,"instance-dpc"); window.PerSecond.PerformClick();
            sim.Scene=4;
            var partyTotal=sim.Frame(false).Total;
            window.TimelineButton.PerformClick(); Render(path,"timeline");
            if(!window.GroupButton.Visible || sim.Frame(false,false).Chart!.Series.Sum(s=>s.Amounts.Sum())!=partyTotal)
                throw new Exception("Source totals");
            window.ClientSize=window.MinimumSize-(window.Size-window.ClientSize);
            Render(path,"timeline-compact");
            window.ClientSize=new Size(485*window.DeviceDpi/96,400*window.DeviceDpi/96);
            window.GroupButton.PerformClick(); Render(path,"timeline-abilities");
            if(sim.Frame(false,true).Chart!.Series.Sum(s=>s.Amounts.Sum())!=partyTotal)
                throw new Exception("Ability totals");
            window.GroupButton.PerformClick();
            window.SelectPage(0);
            if(window.TimelineButton.Visible || window.Board.ByCast)throw new Exception("Timeline leaked into Live");
            window.SelectPage(1);
            if(!window.GroupButton.Visible)throw new Exception("Timeline selection lost");
            sim.Scene=3; Render(path,"timeline-idle");
            sim.Scene=0;
            window.PerSecond.PerformClick();
            window.CaptureToggle.Select();
            typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window.CaptureToggle,[EventArgs.Empty]);
            sim.Advance(10);
            if(sim.Capturing || sim.Tick!=0) throw new InvalidOperationException("Capture did not freeze");
            typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window.CaptureToggle,[EventArgs.Empty]);
            if(!sim.Capturing) throw new InvalidOperationException("Capture did not resume");
            sim.Reset();
            window.SelectPage(2); Render(path,"settings");
            sim.Scene=2; Render(path,"split");
            if(window.Character.Text!="Arlen   ·   Fighter 12 / Monk 6 / Rogue 2")throw new InvalidOperationException("Missing split");
            sim.Scene=0;
            void ToggleFocus()=>typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window.FocusToggle,[EventArgs.Empty]);
            var all=sim.Frame(true).Total;
            ToggleFocus();
            if(!window.CaptureToggle.Text.Contains("Focus only") || sim.Frame(true).Total>=all)throw new Exception("Focus filter");
            Render(path,"focus");
            ToggleFocus();
            if(sim.Frame(true).Total!=all)throw new Exception("Clear focus");
            sim.Scene=3; window.RefreshFrame();
            if(window.FocusToggle.Enabled)throw new Exception("No selection");
            sim.Scene=0; window.RefreshFrame();
            if(window.Character.Text!="Arlen   ·   Dragon Lord 8") throw new InvalidOperationException("Missing class");
            window.ShowDiagnostics.Checked=true;
            window.SelectPage(1); Render(path,"instance-activity");
            if(!window.Board.ShowRecent)throw new Exception("Visible activity");
            window.SelectPage(0);
            if(window.Popup is not {Visible:true}) throw new InvalidOperationException("Popup missing");
            if(window.ShowDiagnostics.Text!="Hide live diagnostics")throw new Exception("Diagnostics toggle label");
            window.SelectPage(2);
            Render(path,"diagnostics-on");
            Render(path,"diagnostics",window.Popup);
            window.Popup.Close();
            if(window.ShowDiagnostics.Checked || window.Popup!=null) throw new InvalidOperationException("Popup close failed");
            window.ShowDiagnostics.Checked=true;
            window.ShowDiagnostics.Checked=false;
            if(window.Popup!=null) throw new InvalidOperationException("Settings toggle failed");
            window.SelectPage(0); sim.Scene=2; Render(path,"dense"); sim.Scene=1; Render(path,"caster");
            sim.Scene=2; window.ClientSize=window.MinimumSize- (window.Size-window.ClientSize); Render(path,"compact");
            window.Board.Choose(8); Render(path,"scroll");
            sim.Scene=3; Render(path,"idle");
            sim.Scene=0; window.SelectPage(0);
            window.ClientSize=new Size(485*window.DeviceDpi/96,400*window.DeviceDpi/96);
        }
        var strip=new FlowLayoutPanel { BackColor=Dashboard.Edge, Dock=DockStyle.Bottom,
            Height=44,Padding=new Padding(6,3,0,0),WrapContents=false };
        window.ClientSize=new Size(window.ClientSize.Width,window.ClientSize.Height+44);
        window.MinimumSize+=new Size(0,strip.Height);
        window.Controls.Add(strip);
        void Fit()
        {
            foreach(Control c in window.Controls)
                if(c is Breakdown or Panel && c!=strip) c.Height=window.ClientSize.Height-c.Top-strip.Height;
        }
        window.Resize+=(_,_)=>Fit(); Fit();
        strip.Controls.Add(new Label { Text="Simulation",ForeColor=Dashboard.Gold,AutoSize=true,Padding=new Padding(2,6,6,0) });
        var scene=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=127,Margin=new Padding(3,6,6,3)};
        scene.Items.AddRange(["Melee","Caster","Many skills","Idle","Party"]);
        scene.SelectedIndex=0;
        scene.SelectedIndexChanged+=(_,_)=>{sim.Scene=scene.SelectedIndex; window.SelectPage(0);};
        strip.Controls.Add(scene);
        var watch=Stopwatch.StartNew();
        var pause=Dashboard.MakeButton("Pause",()=>{if(watch.IsRunning)watch.Stop(); else watch.Start();});
        pause.Size=new Size(74,30);
        strip.Controls.Add(pause);
        var restart=Dashboard.MakeButton("Replay",()=>{sim.Reset();watch.Restart();window.SelectPage(0);});
        restart.Size=new Size(74,30); strip.Controls.Add(restart);
        using var timer=new System.Windows.Forms.Timer{Interval=125};
        timer.Tick+=(_,_)=>{sim.Advance(watch.ElapsedMilliseconds/250); pause.Text=watch.IsRunning?"Pause":"Resume"; window.RefreshFrame();};
        if(args is ["--render",var folder])
        {
            Application.DoEvents();
            Render(folder,"simulator");
            scene.SelectedIndex=2;
            pause.PerformClick();
            if(watch.IsRunning || sim.Scene!=2) throw new InvalidOperationException("Simulation controls failed");
            restart.PerformClick();
            if(!watch.IsRunning || window.Board.Bottom!=strip.Top || strip.Top!=400*window.DeviceDpi/96 ||
                window.Board.Width!=485*window.DeviceDpi/96) throw new InvalidOperationException("Replay layout failed");
            if(sim.Frame(true).Rows.Length!=10 || sim.Frame(false).Total<=sim.Frame(true).Total)
                throw new InvalidOperationException("Live and instance windows must use different time ranges");
            scene.SelectedIndex=3;
            if(sim.Frame(true).Rows.Length!=0) throw new InvalidOperationException("Idle simulation has unexpected damage");
            return;
        }
        timer.Start();
        Application.Run(window);
    }
}

internal sealed class Encounter
{
    public int Scene;
    public int WindowSeconds=10;
    bool focused;
    public (bool,bool,string) FocusState()
    {
        if(Scene==3)focused=false;
        return (focused,Scene!=3,Scene==3?"Select a target first":"Training dummy T1");
    }
    public long Tick;
    public bool Capturing=true;
    long lastClock;
    public void Advance(long clock)
    {
        if(Capturing) Tick+=clock-lastClock;
        lastClock=clock;
    }
    long baseline=-752;
    long? recording;
    public string Status=>recording is long t && Tick-t<120 ? $"Simulated trace · {30-(Tick-t)/4} seconds left" : "Preview only. No game connection or recording.";
    public void Reset(){Tick=0;lastClock=0;baseline=-752;recording=null;}
    public string Command(string action)
    {
        if(action=="Focus Target" && Scene!=3){focused=true;return "Only damage against this target will count.";}
        if(action=="Clear focus"){focused=false;return "Counting all attack targets.";}
        if(action=="Pause capture") { Capturing=false; recording=null; return "Capture paused."; }
        if(action=="Resume capture") { Capturing=true; return "Capture resumed."; }
        if(action=="Clear all data") { baseline=Tick; return "Simulated meter history cleared."; }
        if(action=="Local probe")return "SDK probe requires Dungeon Helper.";
        if(action is "Trace 30s" or "All fields 30s") { if(!Capturing)return "Enable Capture to start a trace."; recording=Tick;return "Timer preview only. No data is collected."; }
        if(action is "Open export folder" or "Open DDOBuilds")return "External links are disabled in the simulation.";
        if(action is "Upload Trace" or "Connect Discord")return "Uploads are disabled in the simulation.";
        return action=="Export build"?"Exports are disabled in the simulation.":"Selection controls require Dungeon Helper.";
    }
    static readonly (string action,uint id,int damage)[] melee=[
        ("Two-handed melee",1879070391,620),("Whirlwind Attack",1879048376,840),
        ("Melee + Hate",1879289238,950),("Trip",1879063010,400),("Sunder",1879061772,320)];
    static readonly (string action,uint id,int damage)[] magic=[
        ("Moonlance",0,4200),("Ice Flowers",0,5500),("Unmatched",0,2400),("Multiple signals",0,1300)];
    static readonly (string action,uint id,int damage)[] many=[..melee,..magic,("A long unidentified melee ability",0,370)];
    public MeterFrame Frame(bool live,bool? chartByAbility=null)
    {
        var skills=Scene==1?magic:Scene==2?many:melee;
        long begin=Math.Max(baseline,live?Tick-WindowSeconds*4:baseline);
        var sums=new Dictionary<int,(long damage,int count,int peak)>();
        var signals=new Queue<Activity>();
        var history=chartByAbility.HasValue ? new DamageHistory() : null;
        string Source(int n)=>Scene==4 ? n switch {0=>"Self",1=>"Other 1",2=>"Other 2",_=>"Unknown"} :
            skills[n].action is "Unmatched" or "Multiple signals"?"Unknown":"Self";
        for(long i=begin+1; i<=Tick && Scene!=3;i++)
        {
            if(i%2!=0) continue;
            int slot=(int)((i%20+20)%20)/2;
            int n=Scene==2?slot: new[]{0,1,0,2,0,3,1,0,4,0}[slot]%skills.Length;
            if(focused && n%2!=0)continue;
            int amount=skills[n].damage*(80+(int)((i*73%43+43)%43))/100;
            if(Scene==1) amount*=12;
            if(Scene==4)
            {
                double time=(i-baseline)/4d;
                if(time is >48 and <58 or >119 and <127)continue;
                amount=(int)(amount*(1.1+0.55*Math.Sin(time/8+n)+0.35*Math.Cos(time/3+n*2)));
            }
            history?.Add((i-baseline)*250,Source(n),skills[n].action,amount);
            var prev=sums.GetValueOrDefault(n);
            sums[n]=(prev.damage+amount,prev.count+1,Math.Max(prev.peak,amount));
            if(i>Tick-12) signals.Enqueue(new Activity((i-baseline)*250,skills[n].action+" signal",Source(n)+" → T"+(1+(n%2)),skills[n].action));

        }
        var rows=sums.Select(p=>{
            var a=skills[p.Key]; var s=p.Value;
            return new DamageLine(a.action,Source(p.Key),
                s.damage,s.count,s.peak,a.id,a.action is "Unmatched" or "Multiple signals"?null:
                    a.action is "Whirlwind Attack" or "Melee + Hate" or "Ice Flowers"?(s.count+1)/2:s.count);
        }).OrderByDescending(x=>x.Amount).ToArray();
        var seconds=live?WindowSeconds:Math.Max(1,(Tick-baseline)/4d);
        return new MeterFrame(Scene==1?"The Darklake":"The Catacombs",
            focused?"Reaper 1    /    Focus Target: T1":"Reaper 1    /    Simulated encounter",Scene==1?"Druid 20":Scene==2?"Fighter 12 / Monk 6 / Rogue 2":"Dragon Lord 8",seconds,
            rows.Sum(x=>x.Amount)+(rows.Length==0?0:live?82:1443),rows.Length==0?0:live?192:1548,0,rows,
            signals.Reverse().ToArray(),Scene==3?null:"Arlen",history?.Snapshot(seconds,chartByAbility==true));
    }
}