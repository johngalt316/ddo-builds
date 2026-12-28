using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace DdoMeter;

// Only copied values enter this queue. The writer never calls Dungeon Helper.
internal sealed partial class ProbeJournal : IDisposable
{
    public const int DurationMs=300000;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Channel<object> lines=Channel.CreateBounded<object>(new BoundedChannelOptions(1024)
        {SingleReader=true,SingleWriter=true});
    readonly Task pump;
    readonly long limit;
    int seq,dropped;
    volatile bool failed,full;
    volatile string? reason;
    readonly int durationMs;
    public int Count=>seq;
    public long ElapsedMs=>clock.ElapsedMilliseconds;
    public bool Done=>failed || full || clock.ElapsedMilliseconds>=durationMs;
    public string Status=>failed?"Probe write failed":full?"Probe size limit":
        $"Probe  •  {seq:N0} events  •  {Math.Max(0,(durationMs-clock.ElapsedMilliseconds+999)/1000)}s left  •  {dropped} skipped";
    public string FilePath {get;}
    public bool Failed=>failed;
    public bool Full=>full;
    static readonly JsonSerializerOptions Json=new(){NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals};

    public ProbeJournal(string folder,string meterVersion,string? gameBuild,bool focused,long byteLimit=64L*1024*1024,int durationMs=DurationMs)
    {
        Directory.CreateDirectory(folder);
        FilePath=Path.Combine(folder,$"probe-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.jsonl");
        var stream=new FileStream(FilePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536);
        limit=byteLimit;
        this.durationMs=durationMs;
        Write("start",new {schema="ddobuilds.probe.v1",startedAt=DateTime.UtcNow,meterVersion,gameBuild,
            host=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetName())
                .FirstOrDefault(a=>a.Name=="DungeonHelper")?.Version?.ToString(),
            sdk=typeof(VoK.Sdk.Ddo.IDdoGameDataProvider).Assembly.GetName().Version?.ToString(),focused,
            durationLimitMs=durationMs,byteLimit});
        pump=Task.Run(()=>Drain(stream));
    }



    public void Write(string kind,object data)
    {
        if(reason!=null || Done)return;
        long us=clock.Elapsed.Ticks/10;
        if(!lines.Writer.TryWrite(new {seq=++seq,ms=us/1000,us,kind,data})) dropped++;
    }

    async Task Drain(FileStream stream)
    {
        try {
            using(stream)
            {
                // The file remains readable during capture. Flush even if activity stops.
                while(true)
                {
                    if(clock.ElapsedMilliseconds>=durationMs && reason==null)
                    {
                        reason="timeout";
                        lines.Writer.TryComplete();
                    }
                    int batch=0;
                    while(batch++<512 && lines.Reader.TryRead(out var item))
                    {
                        var bytes=JsonSerializer.SerializeToUtf8Bytes(item,Json);
                        if(stream.Position+bytes.Length+1024>limit) {full=true;break;}
                        stream.Write(bytes);
                        stream.WriteByte(10);
                    }
                    stream.Flush();
                    if(full || lines.Reader.Completion.IsCompleted)break;
                    if(reason==null)await Task.Delay(200).ConfigureAwait(false);
                }
                var us=clock.Elapsed.Ticks/10;
                stream.Write(JsonSerializer.SerializeToUtf8Bytes(new {seq=seq+1,ms=us/1000,us,kind="end",
                    data=new {reason=full?"size_limit":reason,dropped,truncated=full || dropped>0}},Json));
                stream.WriteByte(10);
            }
        }
        catch {failed=true;}
    }
    public void Stop(string why)
    {
        reason??=why;
        lines.Writer.TryComplete();
        pump.GetAwaiter().GetResult();
    }
    public void Dispose()=>Stop("closed");
}