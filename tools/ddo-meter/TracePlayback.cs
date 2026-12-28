using System.Diagnostics;
using System.Text.Json;

namespace DdoMeter;

internal sealed class TracePlayback
{
    internal record Hit(int Ms,int Target,int Before,int After,string Action,long Total,long Raw);
    internal readonly List<Hit> Hits=new();
    internal readonly int Duration;
    public TracePlayback(UploadSnapshot data)
    {
        using var header=JsonDocument.Parse(data.Json);
        Duration=header.RootElement.GetProperty("header").GetProperty("durationMs").GetInt32();
        long total=0,raw=0;
        foreach(var part in data.Parts)
        {
            using var doc=JsonDocument.Parse(part);
            foreach(var e in doc.RootElement.EnumerateArray())
            {
                if(e.GetProperty("kind").ValueEquals("component")){
                    total+=e.GetProperty("effective").GetInt32();
                    raw+=e.GetProperty("raw").GetInt64();
                    Hits.Add(new(e.GetProperty("ms").GetInt32(),e.GetProperty("target").GetInt32(),0,0,
                        e.GetProperty("action").GetString()?.Replace('_',' ')??"Unassigned",total,raw));
                    continue;
                }
                if(!e.GetProperty("kind").ValueEquals("observed_loss"))continue;
                var before=e.GetProperty("before").GetInt32();
                var after=e.GetProperty("after").GetInt32();
                total+=before-Math.Max(0,after);
                raw+=(long)before-after;
                var action=e.GetProperty("action").GetString()?.Replace('_',' ')??"Unmatched";
                Hits.Add(new(e.GetProperty("ms").GetInt32(),e.GetProperty("target").GetInt32(),before,after,action,total,raw));
            }
        }
    }
    public int CountAt(int ms)
    {
        int lo=0,hi=Hits.Count;
        while(lo<hi){
            int mid=(lo+hi)/2;
            if(Hits[mid].Ms<=ms)lo=mid+1; else hi=mid;
        }
        return lo;
    }
#if !DH5
    public void Show(Form owner)
    {
        using var form=new Form{Text="Unbalanced · Damage replay",ClientSize=new Size(580,369),
            StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,AutoScaleMode=AutoScaleMode.Dpi};
        var over=new CheckBox{Text="Count overkill",Left=438,Top=10,Width=132};
        var stats=new Label{Left=14,Top=14,Width=420,Height=24};
        var list=new ListView{Left=12,Top=43,Width=556,Height=222,View=View.Details,FullRowSelect=true,HeaderStyle=ColumnHeaderStyle.Nonclickable};
        foreach(var (name,w) in new[]{("Time",93),("Target",58),("Action",144),("HP before → after",144),("Damage",91)})
            list.Columns.Add(name,w);
        var seek=new TrackBar{Left=8,Top=277,Width=565,Height=32,TickStyle=TickStyle.None,Maximum=Duration,Value=Duration,LargeChange=1000};
        var play=new Button{Left=12,Top=322,Width=88,Height=32,Text="Play"};
        var caption=new Label{Left=119,Top=330,Width=440,Height=22,Text="Observed HP changes only. Playback settings stay local."};
        form.Controls.AddRange([stats,over,list,seek,play,caption]);
        using var timer=new System.Windows.Forms.Timer{Interval=50};
        var watch=new Stopwatch();
        int shown=-1,origin=0;
        static string Time(int ms)=>TimeSpan.FromMilliseconds(ms).ToString(@"h\:mm\:ss\.fff");
        void Draw()
        {
            int count=CountAt(seek.Value);
            long amount=count==0?0:over.Checked?Hits[count-1].Raw:Hits[count-1].Total;
            stats.Text=$"{Time(seek.Value)}   ·   {amount:N0} damage   ·   {amount*1000d/Math.Max(1,seek.Value):N1} DPS";
            if(shown==count)return;
            shown=count;
            list.BeginUpdate();
            list.Items.Clear();
            for(int i=count-1;i>=Math.Max(0,count-10);i--){
                var h=Hits[i];
                long loss=(long)h.Before-(over.Checked?h.After:Math.Max(0,h.After));
                list.Items.Add(new ListViewItem(new[]{Time(h.Ms),"T"+h.Target,h.Action,$"{h.Before:N0} → {h.After:N0}",loss.ToString("N0")}));
            }
            list.EndUpdate();
        }
        void Pause(){timer.Stop();play.Text="Play";}
        timer.Tick+=(_,_)=>{
            seek.Value=(int)Math.Min(Duration,origin+watch.ElapsedMilliseconds);
            if(seek.Value==Duration)Pause();
        };
        play.Click+=(_,_)=>{
            if(timer.Enabled){Pause();return;}
            if(seek.Value==Duration)seek.Value=0;
            origin=seek.Value;watch.Restart();timer.Start();play.Text="Pause";
        };
        over.CheckedChanged+=(_,_)=>{shown=-1;Draw();};
        seek.Scroll+=(_,_)=>Pause();
        seek.ValueChanged+=(_,_)=>Draw();
        Draw();
        form.ShowDialog(owner);
    }
#endif
}