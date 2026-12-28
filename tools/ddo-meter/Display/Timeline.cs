namespace DdoMeter;

// Intervals are (start, end]. Coarsen old and new intervals together so the
// entire instance stays on one linear time scale, including downtime.
internal sealed class DamageHistory
{
    const int Limit=96;
    int seconds=1;
    Dictionary<(int Bin,string Actor,string Action),long> bins=new();
    void Fit(double elapsed)
    {
        while(elapsed>Limit*seconds)
        {
            seconds*=2;
            var merged=new Dictionary<(int,string,string),long>();
            foreach(var (key,value) in bins)
            {
                var index=(key.Bin/2,key.Actor,key.Action);
                merged[index]=merged.GetValueOrDefault(index)+value;
            }
            bins=merged;
        }
    }
    public void Add(long elapsedMs,string actor,string action,long damage)
    {
        Fit(elapsedMs/1000d);
        var key=((int)(Math.Max(0,elapsedMs-1)/(seconds*1000L)),actor,action);
        bins[key]=bins.GetValueOrDefault(key)+damage;
    }
    public Timeline Snapshot(double elapsed,bool abilities)
    {
        elapsed=Math.Max(.001,elapsed);
        Fit(elapsed);
        int count=(int)Math.Ceiling(elapsed/seconds);
        var amounts=new Dictionary<string,long[]>();
        foreach(var (key,value) in bins)
        {
            var label=abilities?key.Action:key.Actor;
            if(!amounts.TryGetValue(label,out var series))amounts[label]=series=new long[count];
            series[Math.Min(count-1,key.Bin)]+=value;
        }
        var ranked=amounts.OrderByDescending(p=>p.Value.Sum()).ThenBy(p=>p.Key,StringComparer.Ordinal).ToList();
        if(ranked.Count>4)
        {
            var other=new long[count];
            foreach(var pair in ranked.Skip(3))
                for(int i=0;i<count;i++)other[i]+=pair.Value[i];
            ranked.RemoveRange(3,ranked.Count-3);
            ranked.Add(new("Remaining",other));
        }
        return new Timeline(seconds,elapsed,count,ranked.Select(p=>new DamageSeries(p.Key,p.Value)).ToArray());
    }
}
internal record DamageSeries(string Name,long[] Amounts);
internal record Timeline(int Step,double Seconds,int Count,DamageSeries[] Series)
{
    public double Rate(DamageSeries series,int i)=>series.Amounts[i]/Math.Max(.001,Math.Min(Step,Seconds-i*Step));
}