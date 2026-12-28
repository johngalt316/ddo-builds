using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DdoMeter;

internal sealed class Dashboard : Form
{
    internal static readonly Color Ink=Color.FromArgb(17,17,24),Surface=Color.FromArgb(26,26,36),
        Edge=Color.FromArgb(46,46,64),TextColor=Color.FromArgb(232,232,240),Muted=Color.FromArgb(167,167,193),
        Gold=Color.FromArgb(231,192,72), Hover=Color.FromArgb(36,36,51);
    readonly Button[] nav;
    readonly Panel options=new(){BackColor=Ink};
    readonly Label status=new(){ForeColor=Gold},note=new(){ForeColor=TextColor};
    readonly Func<bool,bool?,MeterFrame> read;
    readonly Func<string> trace;
    readonly Func<bool>? probing;
    internal readonly Breakdown Board;
    readonly Bitmap? brand=SkillArt.Asset("brand");
    readonly Label title;
    internal readonly CheckBox CaptureToggle=new(){Text="Capture",Cursor=Cursors.Hand,BackColor=Surface,AutoCheck=false};
    internal readonly Label Character=new(){ForeColor=TextColor,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    internal readonly CheckBox ShowDiagnostics=new(){Text="Show live diagnostics",Appearance=Appearance.Button,
        TextAlign=ContentAlignment.MiddleCenter,FlatStyle=FlatStyle.Flat,BackColor=Surface,
        ForeColor=TextColor,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
    internal Form? Popup {get; private set;}
    Breakdown? feed;
    readonly Func<uint,byte[]?>? loadImage;
    readonly string version;
    public int Page {get; private set;}
    internal readonly CheckBox AutoSave=new(){Text="Auto Save completions",ForeColor=TextColor,Cursor=Cursors.Hand};
    internal readonly CheckBox Overkill=new(){Text="Count overkill",ForeColor=TextColor,Cursor=Cursors.Hand};
    internal readonly CheckBox FocusToggle=new(){Text="Focus Target",AutoCheck=false,Cursor=Cursors.Hand,ForeColor=TextColor};
    readonly Label focusLabel=new(){ForeColor=Muted,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    readonly Func<(bool Active,bool Available,string Description)> focusState;
    readonly List<Button> tools=new();
    internal readonly Button WindowButton,PerCast,PerSecond,TimelineButton,GroupButton;
    bool liveCasts,byAbility;
    int instanceView;
    internal readonly ContextMenuStrip WindowMenu=new();
    readonly ToolTip hints=new();
    public Dashboard(string version,Func<bool,bool?,MeterFrame> read,Func<string,string> command,
        Func<string> trace,Func<uint,byte[]?>? image=null,bool simulated=false,bool capturing=true,
        Func<(bool Active,bool Available,string Description)>? focus=null,Action<int>? setDuration=null,Func<bool>? probing=null)
    {
        this.probing=probing;
        focusState=focus ?? (()=>(false,false,"Select a target first"));
        loadImage=image; this.version=version; this.read=read; this.trace=trace;
        Text="Unbalanced v"+version+"  ·  DDOBuilds"+(simulated?"  ·  Simulation":"");
        // Dungeon Helper's toolbar owns visibility of the embedded meter.
        if(!simulated)
        {
            FormBorderStyle=FormBorderStyle.None;
            ControlBox=false;
            MinimizeBox=false;
            MaximizeBox=false;
            ShowIcon=false;
            ShowInTaskbar=false;
        }
        BackColor=Ink; ForeColor=TextColor; Font=new Font("Segoe UI",10);
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        ClientSize=new Size(U(485),U(400));
        MinimumSize=SizeFromClientSize(new Size(U(448),U(369)));
        title=new Label { Text="Unbalanced",Font=new Font("Segoe UI Semibold",10.5f),ForeColor=TextColor,
            TextAlign=ContentAlignment.MiddleLeft,BackColor=Surface };
        Controls.Add(title);
        CaptureToggle.Checked=capturing;
        CaptureToggle.ForeColor=capturing?Color.FromArgb(120,212,178):Muted;
        CaptureToggle.Click+=(_,_)=>ToggleCapture();
        void ToggleCapture() {
            bool enable=!CaptureToggle.Checked;
            try
            {
                note.Text=command(enable?"Resume capture":"Pause capture");
                CaptureToggle.Checked=enable;
                CaptureToggle.ForeColor=enable?Color.FromArgb(120,212,178):Muted;
                RefreshFrame();
            }
            catch(Exception ex) { note.Text=ex.Message; SelectPage(2); }
        }
        Controls.Add(CaptureToggle);
        nav=new[]{"Live","Instance","Settings"}.Select((name,i)=>{
            var b=MakeButton(name,()=>SelectPage(i)); Controls.Add(b); return b;
        }).ToArray();
        Board=new Breakdown(new SkillArt(image));
        Controls.Add(Board);
        void SwitchPanel(int mode)
        {
            if(Page==0)liveCasts=mode==1;
            else instanceView=mode;
            Board.Reset();
            RefreshFrame();
        }
        PerSecond=MakeButton("DPS",()=>SwitchPanel(0));
        PerCast=MakeButton("DPC",()=>SwitchPanel(1));
        TimelineButton=MakeButton("Timeline",()=>SwitchPanel(2));
        GroupButton=MakeButton("By source",()=>{byAbility=!byAbility;RefreshFrame();});
        hints.SetToolTip(GroupButton,"Switch between attackers and abilities");
        WindowButton=MakeButton("",()=>ShowWindowMenu());

        WindowButton.AccessibleName="Rolling window duration";
        PerCast.AccessibleName="Damage per cast";
        hints.SetToolTip(PerCast,"Damage per matched cast or swing. A dash means no reliable count.");
        hints.SetToolTip(WindowButton,"Change rolling window");
        foreach(int seconds in LiveWindow.Presets)
        {
            var option=new ToolStripMenuItem(LiveWindow.Label(seconds)){Tag=seconds};
            option.Click+=(_,_)=>{setDuration?.Invoke(seconds); RefreshFrame();};
            WindowMenu.Items.Add(option);
        }
        Board.Controls.AddRange([PerSecond,PerCast,TimelineButton,GroupButton,WindowButton]);
        options.Controls.AddRange([status,note,Character,ShowDiagnostics,FocusToggle,focusLabel]);
        FocusToggle.Click+=(_,_)=>{
            try { note.Text=command(FocusToggle.Checked?"Clear focus":"Focus Target"); }
            catch(Exception ex){ note.Text=ex.Message; }
            RefreshFrame();
        };
        ShowDiagnostics.FlatAppearance.BorderColor=Edge;
        ShowDiagnostics.FlatAppearance.CheckedBackColor=Color.FromArgb(24,56,53);
        ShowDiagnostics.FlatAppearance.MouseOverBackColor=Hover;
        ShowDiagnostics.CheckedChanged+=(_,_)=>{
            bool active=ShowDiagnostics.Checked;
            ShowDiagnostics.Text=active?"Hide live diagnostics":"Show live diagnostics";
            ShowDiagnostics.ForeColor=active?Color.FromArgb(120,212,178):TextColor;
            ShowDiagnostics.FlatAppearance.BorderColor=active?ShowDiagnostics.ForeColor:Edge;
            ToggleDiagnostics();
            RefreshFrame();
        };
        VisibleChanged+=(_,_)=>{
            if(!Visible) Popup?.Hide();
            else if(ShowDiagnostics.Checked) ToggleDiagnostics();
        };
        foreach(string action in new[]{"Upload Trace","Export build","Open export folder","Open DDOBuilds","Clear all data","Trace 30s","All fields 30s","Connect Discord","Local probe"})
        {
            var b=MakeButton(action,()=> {
                try { note.Text=command(action); } catch(Exception ex){ note.Text=ex.Message; }
                RefreshFrame();
            });
            b.FlatAppearance.BorderSize=1; b.FlatAppearance.BorderColor=Edge;
            if(action is "Upload Trace" or "Export build") b.ForeColor=Gold;
            if(action=="Local probe") hints.SetToolTip(b,"Save a local SDK timeline for up to five minutes. No upload.");
            if(action=="Upload Trace") hints.SetToolTip(b,"Upload summary and replay together. Diagnostics stay local.");
            options.Controls.Add(b); tools.Add(b);
        }
        options.Paint+=(_,e)=>{
            using var f=new Font("Segoe UI Semibold",11);
            e.Graphics.DrawString("Data",f,Brushes.White,U(18),U(61));
            e.Graphics.DrawString("Diagnostics",f,Brushes.White,U(18),U(187));
            using var brush=new SolidBrush(Muted);
            e.Graphics.DrawString("All fields includes text.",Font,brush,tools[6].Left,U(189));
        };
        options.Controls.Add(Overkill);
        Controls.Add(AutoSave);
        hints.SetToolTip(AutoSave,"Keep completed instances and focused targets on this PC for later upload.");
        hints.SetToolTip(Overkill,"Include HP below zero in local damage and DPS. Leaderboards exclude it.");
        Controls.Add(options);
        Resize+=(_,_)=>LayoutPanels();
        DpiChanged+=(_,_)=>LayoutPanels();
        LayoutPanels();
        SelectPage(0);
    }
    void ShowWindowMenu()=>WindowMenu.Show(WindowButton,new Point(0,WindowButton.Height));
    public static Button MakeButton(string text,Action run)
    {
        var b=new Button { Text=text,FlatStyle=FlatStyle.Flat,BackColor=Surface,ForeColor=TextColor,
            Cursor=Cursors.Hand,UseVisualStyleBackColor=false };
        b.FlatAppearance.BorderSize=0; b.FlatAppearance.MouseOverBackColor=Hover;
        b.Click+=(_,_)=>run(); return b;
    }
    int U(int v)=>(int)Math.Round(v*DeviceDpi/96d);
    void LayoutPanels()
    {
        int w=ClientSize.Width;
        for(int i=0;i<3;i++) nav[i].SetBounds(w-U(215-i*69),U(1),U(69),U(33));
        title.SetBounds(U(40),0,U(99),U(36));
        CaptureToggle.SetBounds(U(139),0,U(92),U(36));
        options.Bounds=new Rectangle(0,U(37),w,Math.Max(0,ClientSize.Height-U(37)));
        Board.Bounds=new Rectangle(0,U(37),w,Math.Max(0,options.Height-(Page==1?U(26):0)));
        AutoSave.SetBounds(U(12),ClientSize.Height-U(26),U(216),U(25));
        PerSecond.SetBounds(w-U(207),U(3),U(45),U(25));
        PerCast.SetBounds(w-U(161),U(3),U(45),U(25));
        TimelineButton.SetBounds(w-U(108),U(3),U(98),U(25));
        GroupButton.SetBounds(w-U(117),U(80),U(107),U(24));
        WindowButton.SetBounds(w-U(108),U(3),U(98),U(25));
        int col=(w-U(44))/2;
        Character.SetBounds(U(18),U(1),w-U(36),U(32));
        int left=U(18),right=U(26)+col,full=w-U(36);
        FocusToggle.SetBounds(left,U(30),col,U(28));
        focusLabel.SetBounds(right,U(30),col,U(28));
        Overkill.SetBounds(right,U(57),col,U(26));
        tools[0].SetBounds(left,U(84),col,U(29));
        tools[1].SetBounds(right,U(84),col,U(29));
        tools[2].SetBounds(left,U(118),col,U(29));
        tools[3].SetBounds(right,U(118),col,U(29));
        tools[4].SetBounds(left,U(152),col,U(29));
        tools[7].SetBounds(right,U(152),col,U(29));
        tools[5].SetBounds(left,U(211),col,U(29));
        tools[6].SetBounds(right,U(211),col,U(29));
        ShowDiagnostics.SetBounds(left,U(245),col,U(29));
        tools[8].SetBounds(right,U(245),col,U(29));
        status.SetBounds(left,U(279),full,U(22));
        note.SetBounds(left,U(302),full,Math.Max(U(30),options.Height-U(302)));
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var bg=new SolidBrush(Surface);
        e.Graphics.FillRectangle(bg,0,0,Width,U(36));
        if(brand!=null) e.Graphics.DrawImage(brand,U(9),U(4),U(28),U(28));
        using var rule=new Pen(Edge);
        e.Graphics.DrawLine(rule,0,U(36),Width,U(36));
        if(nav==null) return;
        using var accent=new SolidBrush(Gold);
        e.Graphics.FillRectangle(accent,nav[Page].Left+U(9),U(34),U(51),U(2));
        if(ClientSize.Width>=U(480))
        {
            using var muted=new SolidBrush(Muted);
            using var small=new Font("Segoe UI",8.5f);
            e.Graphics.DrawString("v"+version,small,muted,U(229),U(11));
        }
    }
    public void SelectPage(int index)
    {
        Page=index;
        LayoutPanels();
        for(int i=0;i<nav.Length;i++) nav[i].ForeColor=i==index?Gold:Muted;
        Board.Visible=index!=2; options.Visible=index==2;
        Board.Reset(); RefreshFrame(); Invalidate();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key)
    {
        if(key==(Keys.Control|Keys.Tab)){SelectPage((Page+1)%3);return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
    public void Notify(string message)=>note.Text=message;
    void ToggleDiagnostics()
    {
        if(!ShowDiagnostics.Checked) { Popup?.Close(); return; }
        if(!Visible) return;
        if(Popup==null)
        {
            feed=new Breakdown(new SkillArt(loadImage),true){Dock=DockStyle.Fill};
            Popup=new Form { Text="Live diagnostics", ShowInTaskbar=false,
                FormBorderStyle=FormBorderStyle.FixedToolWindow, StartPosition=FormStartPosition.Manual,
                ClientSize=new Size(U(405),U(132)), BackColor=Surface };
            Popup.Controls.Add(feed);
            var area=Screen.FromControl(this).WorkingArea;
            Popup.Location=new Point(Right+Popup.Width<=area.Right?Right:Math.Max(area.Left,Left-Popup.Width),
                Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Popup.Height)));
            Popup.FormClosed+=(_,_)=>{
                Popup=null;
                feed=null;
                if(!Disposing && !IsDisposed) ShowDiagnostics.Checked=false;
            };
        }
        RefreshFrame();
        if(!Popup.Visible) Popup.Show(this);
    }
    public void RefreshFrame()
    {
        status.Text=trace();
        var running=probing?.Invoke()==true;
        tools[8].Text=running?"Stop probe":"Local probe · 5 min";
        tools[8].ForeColor=running?Color.FromArgb(120,212,178):TextColor;
        tools[5].Text=running?"Mark trial":"Trace 30s";
        tools[6].Enabled=!running;
        var focus=focusState();
        FocusToggle.Enabled=focus.Available || focus.Active;
        FocusToggle.Checked=focus.Active;
        focusLabel.Text=focus.Description;
        CaptureToggle.Text=focus.Active?"Capture\nFocus only":"Capture";
        CaptureToggle.ForeColor=!CaptureToggle.Checked?Muted:focus.Active?Gold:Color.FromArgb(120,212,178);
        bool chart=Page==1 && instanceView==2;
        Board.ByCast=Page==0?liveCasts:instanceView==1;
        AutoSave.Visible=Page==1;
        TimelineButton.Visible=Page==1;
        TimelineButton.ForeColor=chart?Gold:Muted;
        GroupButton.Visible=chart;
        GroupButton.Text=byAbility?"By ability  ⇄":"By source  ⇄";
        var frame=read(Page!=1,chart?byAbility:null);
        Board.ShowRecent=ShowDiagnostics.Checked;
        WindowButton.Visible=Page==0;
        PerCast.ForeColor=Board.ByCast?Gold:Muted;
        PerSecond.ForeColor=Board.ByCast || chart?Muted:Gold;
        if(Page==0)
        {
            WindowButton.Text=LiveWindow.Label((int)frame.Seconds)+"  ▾";
            foreach(ToolStripMenuItem item in WindowMenu.Items)item.Checked=(int)item.Tag! == (int)frame.Seconds;
        }
        if(!CaptureToggle.Checked) frame=frame with { Context="Capture paused    /    "+frame.Context };
        if(Page==2) Character.Text=string.IsNullOrWhiteSpace(frame.CharacterName) ? frame.ClassText :
            frame.CharacterName+"   ·   "+frame.ClassText;
        else Board.UpdateFrame(frame,Page==0);
        if(feed!=null && Popup!=null)
        {
            var rolling=Page==1?read(true,null):frame;
            Popup.Text="Live diagnostics · "+LiveWindow.Label((int)rolling.Seconds);
            feed.UpdateFrame(rolling,true);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing) { Popup?.Dispose(); brand?.Dispose(); hints.Dispose(); WindowMenu.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class Breakdown : Control
{
    readonly SkillArt art;
    MeterFrame? data;
    bool live;
    int offset,hover=-1,chartX=-1;
    (string,string)? selected;
    const int First=97,Step=26,Footer=58;
    readonly Font small=new("Segoe UI",12,GraphicsUnit.Pixel),body=new("Segoe UI",13,GraphicsUnit.Pixel),
        bold=new("Segoe UI Semibold",13,GraphicsUnit.Pixel),heading=new("Segoe UI Semibold",16,GraphicsUnit.Pixel),
        number=new("Segoe UI Semibold",18,GraphicsUnit.Pixel);
    float ScaleFactor=>DeviceDpi/96f;
    int W=>(int)(ClientSize.Width/ScaleFactor);
    int H=>(int)(ClientSize.Height/ScaleFactor);
    readonly bool diagnosticsOnly;
    internal bool ByCast,ShowRecent;
    internal int Capacity=>Math.Max(1,(H-First-((live || !ShowRecent) && selected==null?0:Footer))/Step);
    public Breakdown(SkillArt art,bool diagnosticsOnly=false)
    {
        this.diagnosticsOnly=diagnosticsOnly;
        this.art=art; DoubleBuffered=true; ResizeRedraw=true; BackColor=Dashboard.Ink;
        TabStop=true; AccessibleName="Damage breakdown. Use arrow keys to select a skill, Escape to clear.";
        SetStyle(ControlStyles.Selectable,!diagnosticsOnly);
        if(diagnosticsOnly) { TabStop=false; AccessibleName="Live diagnostics"; }
    }
    public void Reset(){chartX=-1;offset=0; hover=-1; selected=null;}
    static (string,string) Key(DamageLine r)=>(r.Source,r.Action);
    public void UpdateFrame(MeterFrame frame,bool isLive)
    {
        data=ByCast ? frame with {Rows=frame.Rows.OrderByDescending(r=>r.Dpc).ToArray()} : frame; live=isLive;
        if(selected!=null && !frame.Rows.Any(x=>Key(x)==selected)) selected=null;
        offset=Math.Clamp(offset,0,Math.Max(0,frame.Rows.Length-Capacity));
        Invalidate();
    }
    int Hit(int y)
    {
        int pos=(int)(y/ScaleFactor)-First;
        if(diagnosticsOnly || data?.Chart!=null || data==null || pos<0 || pos/Step>=Capacity || pos/Step+offset>=data.Rows.Length) return -1;
        return pos/Step+offset;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(data?.Chart!=null)
        {
            chartX=e.Y/ScaleFactor>=108 && e.Y/ScaleFactor<H-72?(int)(e.X/ScaleFactor):-1;
            Cursor=chartX>=50 && chartX<W-15?Cursors.Cross:Cursors.Default;
            Invalidate(); return;
        }
        int i=Hit(e.Y);
        if(i==hover)return;
        hover=i; Cursor=i<0?Cursors.Default:Cursors.Hand; Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e){chartX=-1;hover=-1; Invalidate();}
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        offset=Math.Clamp(offset-Math.Sign(e.Delta),0,Math.Max(0,(data?.Rows.Length??0)-Capacity));
        hover=Hit(e.Y); Invalidate();
    }
    internal void Choose(int index)
    {
        if(data?.Chart!=null || data==null || index<0 || index>=data.Rows.Length) return;
        var k=Key(data.Rows[index]);
        selected=selected==k?null:k;
        offset=Math.Clamp(offset,Math.Max(0,index-Capacity+1),index);
        Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e){ Focus(); Choose(Hit(e.Y)); }
    protected override bool IsInputKey(Keys key)=>key is Keys.Up or Keys.Down or Keys.Escape || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(e.KeyCode==Keys.Escape){selected=null; Invalidate(); return;}
        if(data==null || data.Rows.Length==0 || e.KeyCode is not (Keys.Up or Keys.Down)) return;
        int i=Array.FindIndex(data.Rows,x=>Key(x)==selected);
        selected=null;
        Choose(Math.Clamp(i+(e.KeyCode==Keys.Up?-1:1),0,data.Rows.Length-1));
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing) { art.Dispose(); foreach(var f in new[]{small,body,bold,heading,number})f.Dispose(); }
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if(data is not {} f || W<250 || H<100)return;
        var g=e.Graphics;
        g.ScaleTransform(ScaleFactor,ScaleFactor);
        g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        var gold=Dashboard.Gold; var white=Dashboard.TextColor; var muted=Dashboard.Muted;
        int w=W, h=H;
        void Box(Color c,int x,int y,int width,int height)
        {
            using var brush=new SolidBrush(c);g.FillRectangle(brush,x,y,width,height);
        }
        void TextAt(string value,Font font,Color color,int x,int y,int width,bool right=false)
        {
            if(width<=0)return;
            using var format=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,
                LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
            using var brush=new SolidBrush(color);
            g.DrawString(value,font,brush,new RectangleF(x,y-17,width,34),format);
        }
        static string Qty(double v)=>v switch {
            >=1e9=>$"{v/1e9:0.#}b",>=1e6=>$"{v/1e6:0.##}m",>=1e5=>$"{v/1e3:0.#}k",_=>v.ToString("N0")
        };
        if(diagnosticsOnly) { DrawSignals(0,6); return; }
        var span=TimeSpan.FromSeconds(f.Seconds);
        TextAt(f.Place,heading,white,11,14,w-224);
        if(!live) TextAt($"{(int)span.TotalMinutes:00}:{span.Seconds:00} elapsed",small,muted,w-114,34,103,true);
        TextAt(f.Context,small,muted,11,34,w-(live?22:130));
        Box(Dashboard.Surface,10,46,w-20,29);
        int col=(w-20)/2;
        void Metric(int i,string name,string amount)
        {
            int x=10+col*i;
            if(i>0) Box(Dashboard.Edge,x,52,1,17);
            TextAt(name,small,muted,x+6,60,58);
            TextAt(amount,number,i==0?gold:white,x+(i==0?34:54),60,col-(i==0?40:60),true);
        }
        Metric(0,"DPS",f.Dps>=100000?Qty(f.Dps):f.Dps.ToString("N1"));
        Metric(1,"Damage",f.Total<100000000?f.Total.ToString("N0"):Qty(f.Total));
        if(f.Chart is {} chart)
        {
            int x0=53,x1=w-27,top=113,baseY=h-83;
            if(baseY<=top)return;
            static string TimeAt(double seconds)
            {
                var t=TimeSpan.FromSeconds(Math.Round(seconds));
                return t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{t.Minutes}:{t.Seconds:00}";
            }
            if(chart.Series.Length==0)
            {
                TextAt("Waiting for damage",heading,white,15,top+28,w-30);
                return;
            }
            double peak=0;
            for(int i=0;i<chart.Count;i++)peak=Math.Max(peak,chart.Series.Sum(s=>chart.Rate(s,i)));
            double scale=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(1,peak/4))));
            double tick=new[]{1d,1.5,2,2.5,3,4,5,6,8,10}.First(n=>n*scale>=peak/4);
            tick*=scale;
            Color[] colors=[gold,Color.FromArgb(80,201,179),Color.FromArgb(130,164,255),Color.FromArgb(206,147,241)];
            int X(double t)=>x0+(int)Math.Round((x1-x0)*t/chart.Seconds);
            int Y(double rate)=>baseY-(int)Math.Round((baseY-top)*rate/(4*tick));
            int active=chartX>=x0 && chartX<x1 ? Math.Min(chart.Count-1,(int)((chartX-x0)*chart.Seconds/(x1-x0)/chart.Step)):-1;
            var caption=active<0?$"DPS    /    {chart.Step}s intervals":
                $"{TimeAt(active*chart.Step)} – {TimeAt(Math.Min(chart.Seconds,(active+1)*chart.Step))}     {Qty(chart.Series.Sum(s=>chart.Rate(s,active)))} DPS";
            TextAt(caption,bold,white,11,92,w-134);
            for(int i=0;i<=4;i++)
            {
                int y=Y(i*tick);
                Box(i==0?muted:Dashboard.Edge,x0,y,x1-x0,1);
                var label=i*tick>=1000?$"{i*tick/1000:0.##}k":Qty(i*tick);
                TextAt(label,small,muted,0,y,x0-6,true);
            }
            int ticks=Math.Max(1,Math.Min(4,(int)chart.Seconds));
            for(int i=0;i<=ticks;i++)
            {
                double time=chart.Seconds*i/ticks;
                string stamp=TimeAt(time);
                int x=X(time);
                Box(muted,x,baseY,1,4);
                TextAt(stamp,small,muted,Math.Clamp(x-(int)g.MeasureString(stamp,small).Width/2,0,w-54),baseY+14,55);
            }
            for(int i=0;i<chart.Count;i++)
            {
                int leftEdge=X(i*chart.Step),rightEdge=X(Math.Min(chart.Seconds,(i+1)*chart.Step));
                double stack=0;
                if(active==i)Box(Dashboard.Hover,leftEdge,top,Math.Max(1,rightEdge-leftEdge),baseY-top);
                for(int j=0;j<chart.Series.Length;j++)
                {
                    int lower=Y(stack);
                    stack+=chart.Rate(chart.Series[j],i);
                    int upper=Y(stack);
                    var ink=active<0 || i==active?colors[j]:Color.FromArgb(145,colors[j]);
                    if(lower>upper)Box(ink,leftEdge,upper,Math.Max(1,rightEdge-leftEdge-1),lower-upper);
                }
                if(active==i)Box(white,(leftEdge+rightEdge)/2,top,1,baseY-top);
            }
            Box(Dashboard.Surface,10,h-56,w-20,52);
            for(int j=0;j<chart.Series.Length;j++)
            {
                var series=chart.Series[j];
                int x=18+(j%2)*col,y=h-42+(j/2)*23;
                Box(colors[j],x,y-4,9,9);
                TextAt(series.Name,body,white,x+14,y,col-82);
                var amount=active<0?(series.Amounts.Sum()/(double)Math.Max(1,f.Total)).ToString("0.#%"):Qty(chart.Rate(series,active));
                TextAt(amount,bold,colors[j],x+col-74,y,57,true);
            }
            return;
        }
        int barStart=Math.Clamp(w*37/100,172,206),barEnd=w-226;
        TextAt("Ability",small,muted,11,86,122);
        TextAt(ByCast?"Casts":"Share",small,muted,barEnd,86,52,true);
        TextAt("Hits",small,muted,w-173,86,42,true);
        TextAt("Damage",small,muted,w-129,86,66,true);
        TextAt(ByCast?"DPC":"DPS",small,muted,w-62,86,51,true);
        Box(Dashboard.Edge,10,96,w-20,1);
        if(f.Rows.Length==0)
        {
            TextAt("Waiting for a damage event",heading,white,18,First+24,w-36);
            TextAt("Select a target or land a melee attack to start tracking.",body,muted,18,First+48,w-36);
        }
        offset=Math.Min(offset,Math.Max(0,f.Rows.Length-Capacity));
        for(int i=offset;i<Math.Min(f.Rows.Length,offset+Capacity);i++)
        {
            var r=f.Rows[i]; int y=First+(i-offset)*Step;
            var active=selected==Key(r);
            if(active || i==hover)Box(active?Color.FromArgb(47,43,36):Dashboard.Hover,9,y,w-18,Step);
            if(active)Box(gold,8,y,2,Step);
            var image=art.Get(r.Skill);
            if(image!=null) g.DrawImage(image,13,y+3,20,20);
            else { Box(Dashboard.Edge,13,y+3,20,20); TextAt("?",bold,muted,18,y+13,13); }
            bool self=string.Equals(r.Source,"Self",StringComparison.OrdinalIgnoreCase);
            var label=self || r.Source=="Unknown"?r.Action:r.Source+" / "+r.Action;
            TextAt(label,bold,white,38,y+13,barStart-41);
            double share=r.Amount/(double)Math.Max(1,f.Total);
            int track=Math.Max(6,barEnd-barStart);
            Box(Dashboard.Edge,barStart,y+10,track,6);
            double fraction=ByCast?(r.Dpc??0)/Math.Max(1,f.Rows[0].Dpc??0):share;
            int fillWidth=Math.Max(1,(int)Math.Round(track*fraction));
            using var fill=new LinearGradientBrush(new Rectangle(barStart,y,fillWidth,6),Color.FromArgb(148,110,30),gold,0f);
            if(fraction>0)g.FillRectangle(fill,barStart,y+10,fillWidth,6);
            TextAt(ByCast?r.Casts?.ToString("N0")??"—":share.ToString("0.#%"),bold,gold,barEnd,y+13,53,true);
            TextAt(r.Drops>=10000?$"{r.Drops/1000d:N0}k":Qty(r.Drops),body,muted,w-173,y+13,42,true);
            TextAt(Qty(r.Amount),body,white,w-130,y+13,68,true);
            TextAt(ByCast?(r.Dpc is double dpc?Qty(dpc):"—"):Qty(r.Amount/Math.Max(.001,f.Seconds)),bold,white,w-62,y+13,52,true);
        }
        if(f.Rows.Length>Capacity)
        {
            int extent=Capacity*Step;
            Box(Dashboard.Edge,w-8,First,3,extent);
            Box(muted,w-8,First+extent*offset/f.Rows.Length,3,extent*Capacity/f.Rows.Length);
        }
        var detail=f.Rows.FirstOrDefault(x=>Key(x)==selected);
        if((live || !ShowRecent) && detail==null) return;
        int free=h-First-Math.Max(3,Math.Min(f.Rows.Length,Capacity))*Step;
        int lines=Math.Clamp(2+(free-Footer)/18,2,detail==null?Math.Max(2,f.Recent.Length):5);
        int bottom=h-Footer-(lines-2)*18;
        Box(Dashboard.Surface,0,bottom,w,h-bottom);
        Box(Dashboard.Edge,0,bottom,w,1);
        if(detail!=null)
        {
            TextAt(detail.Action+"  /  "+detail.Source,bold,gold,10,bottom+11,w-115);
            TextAt("Esc to close",small,muted,w-112,bottom+11,101,true);
            if(lines>=4)
            {
                Box(Dashboard.Edge,10,bottom+57,w-20,1);
                TextAt($"{detail.Amount:N0} damage      {detail.Amount/Math.Max(.001,f.Seconds):N1} DPS      {detail.Amount*100d/Math.Max(1,f.Total):N1}% share",body,white,10,bottom+72,w-20);
                if(lines>=5 && detail.Definition!=0)
                    TextAt($"Action ID {detail.Definition}     Icon ID {detail.Skill?.ImageId}",small,muted,10,bottom+92,w-20);
            }
            TextAt(ByCast?(detail.Dpc is double average?$"{detail.Casts:N0} matched casts     {average:N1} damage per cast":"Cast count unavailable for this activity"):$"Hits {detail.Drops:N0}     Avg {detail.Amount/(double)Math.Max(1,detail.Drops):N0}     Largest {detail.Peak:N0}",body,white,10,bottom+29,w-20);
            TextAt(detail.Action=="Melee + Hate"?"Includes the full swing. Bonus damage is unknown.":"Damage is estimated from observed HP loss.",small,muted,10,bottom+46,w-20);
        }
        else DrawSignals(bottom,lines);
        void DrawSignals(int top,int count)
        {
            var signals=f.Recent;
            int bottom=top,lines=count;
            TextAt($"HP gained     Self +{Qty(f.SelfGain)}     Target +{Qty(f.TargetGain)}",body,Color.FromArgb(120,212,178),10,bottom+11,w-143);
            TextAt("Raw "+Qty(f.Raw),body,muted,w-135,bottom+11,125,true);
            if(signals.Length==0)
                TextAt("Waiting for attack signals",small,muted,10,bottom+31,w-20);
            for(int i=0;i<Math.Min(lines,signals.Length);i++)
            {
                var signal=signals[i]; int y=bottom+29+i*18;
                TextAt(signal.Time,small,muted,10,y,65);
                var img=art.Get(Skills.Find(0,signal.Icon));
                if(img!=null) g.DrawImage(img,77,y-7,14,14);
                TextAt(signal.Description,small,i==0?white:muted,96,y,w-224);
                TextAt(signal.Context,small,muted,w-125,y,114,true);
            }
        }
    }
}