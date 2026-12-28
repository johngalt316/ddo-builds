using System.Numerics;

namespace Unbalanced;

internal sealed record Breakdown(string Name,long Amount,int Casts,int Hits,Vector4 Tint)
{
    public double? PerCast=>Casts>0?Amount/(double)Casts:null;
    public static string Key(Component hit,int group)=>group switch {0=>hit.Action,1=>hit.Kind,_=>hit.Enemy.Name};
    public static Breakdown[] Rows(Component[] events,int group,bool raw,BarColors colors)=>
        events.GroupBy(x=>Key(x,group)).Select(g=>new Breakdown(g.Key,
            g.Sum(x=>(long)(raw?x.Raw:x.Loss)),g.Where(x=>x.Cast>0).Select(x=>x.Cast).Distinct().Count(),
            g.Count(),colors.For(group,g.Key))).OrderByDescending(row=>row.Amount).ToArray();
}

// Allocate before sorting so changing ranks and rolling windows never recolor a row.
internal sealed class BarColors
{
    static readonly Vector4[] tones=[
        new(.30f,.85f,.73f,1),new(.99f,.72f,.32f,1),new(.40f,.69f,1,1),new(.94f,.50f,.72f,1),
        new(.71f,.57f,1,1),new(.67f,.85f,.39f,1),new(1,.50f,.36f,1),new(.30f,.82f,.95f,1),
        new(.87f,.81f,.46f,1),new(.57f,.61f,.97f,1),new(.95f,.43f,.49f,1),new(.48f,.87f,.53f,1)];
    readonly Dictionary<string,Vector4>[] groups=[new(),new(),new()];
    public Vector4 For(int group,string key){
        if(key is "Remaining" or "Unassigned" or "Unknown")return new(.64f,.70f,.78f,1);
        var labels=groups[group];
        if(!labels.TryGetValue(key,out var color)){
            int i=labels.Count;
            color=tones[i%tones.Length];
            if(i>=tones.Length){
                // Offset repeated hues for large target lists.
                color=Vector4.Lerp(color,tones[(i+3+i/tones.Length)%tones.Length],.35f);
            }
            labels.Add(key,color);
        }
        return color;
    }
}
