using System.Text.Json;

namespace Unbalanced;

// Decode once when a recording is selected. No callbacks into live capture.
internal class CombatReplay
{
    internal readonly int Duration;
    readonly List<Component> hits=new();
    readonly List<(int Ms,long Gain)> heals=new();
    public CombatReplay(string json,IEnumerable<byte[]> parts,Func<uint,string?>? resolve,Func<uint,string?>? spell,Func<uint,string?>? skill){
        using var doc=JsonDocument.Parse(json);
        Duration=doc.RootElement.GetProperty("header").GetProperty("durationMs").GetInt32();
        var enemies=new Dictionary<ulong,Enemy>();
        foreach(var part in parts){
            using var events=JsonDocument.Parse(part);
            foreach(var e in events.RootElement.EnumerateArray()){
                var ms=e.GetProperty("ms").GetInt32();
                var kind=e.GetProperty("kind").GetString();
                if(kind=="hp_gain"){
                    heals.Add((ms,e.GetProperty("after").GetInt64()-e.GetProperty("before").GetInt64()));
                    continue;
                }
                if(kind is not ("component" or "observed_loss"))continue;
                uint Number(string key)=>e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number?v.GetUInt32():0;
                if(Number("actor")!=1)continue;
                var id=Number("target");
                var did=Number("targetDid");
                if(!enemies.TryGetValue(id,out var enemy)){
                    var name=did==0?null:resolve?.Invoke(did);
                    enemies[id]=enemy=new(did,name??"Target "+id,0);
                }
                var key=e.GetProperty("action").GetString();
                var ability=Number("abilityDid");
                var resolved=ability==0?null:spell?.Invoke(ability);
                string action=key switch {
                    "whirlwind_attack"=>"Whirlwind Attack","melee_hate"=>"Melee + Hate",
                    "two_handed_melee"=>"Two-handed melee","ice_flowers"=>"Ice Flowers",
                    "melee"=>"Melee","unarmed"=>"Unarmed","ranged"=>"Ranged","trip"=>"Trip","sunder"=>"Sunder","moonlance"=>"Moonlance",
                    _=>skill?.Invoke(ability)??resolved??(ability==0?"Unassigned":"Ability "+ability)
                };
                int raw,loss;
                if(kind=="component"){raw=e.GetProperty("raw").GetInt32();loss=e.GetProperty("effective").GetInt32();}
                else{
                    int before=e.GetProperty("before").GetInt32(),after=e.GetProperty("after").GetInt32();
                    raw=before-after;loss=before-Math.Max(0,after);
                }
                hits.Add(new(ms,id,enemy,Number("flags"),raw,loss,action,ability,Number("cast"),0));
            }
        }
    }
    int CountAt(int ms){
        int lo=0,hi=hits.Count;
        while(lo<hi){int mid=(lo+hi)/2;if(hits[mid].Time<=ms)lo=mid+1;else hi=mid;}
        return lo;
    }
    public (Component[] Rows,long Healed) At(int ms,int seconds){
        int start=seconds==0?-1:ms-seconds*1000;
        int first=CountAt(start);
        var rows=new Component[CountAt(ms)-first];
        hits.CopyTo(first,rows,0,rows.Length);
        return (rows,heals.Where(h=>h.Ms>start && h.Ms<=ms).Sum(h=>h.Gain));
    }
}
