using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DdoMeter;

// Separate from rolling charts and diagnostic history. Only this capture segment is eligible.
internal sealed class UploadSegment(bool focused, Func<long>? clock=null)
{
    public uint TargetDefinition {get;set;}
    public bool FromEvents {get;set;}
    public string? Participation {get;set;}
    public bool Partial {get;set;}
    public void SetStartUtc(DateTime value)=>utc=value;
    readonly Func<long> now=clock??(()=>Environment.TickCount64);
    long start=clock?.Invoke()??Environment.TickCount64;
    DateTime utc=DateTime.UtcNow;
    public Instance? TargetRun {get; private set;}
    public bool Finished {get;private set;}
    public bool Dead=>focused && Finished;
    public bool CanSettle=>Dead && now()-end<=750 && !lethal;
    bool lethal;
    public bool QuestComplete()
    {
        if(focused || Finished) return false;
        end=now();
        Finished=true;
        return true;
    }
    public bool Waiting=>focused && TargetRun==null;
    long end;
    public void FirstAction()
    {
        if(!Waiting) return;
        start=now();
        utc=DateTime.UtcNow;
        TargetRun=new Instance(start);
    }
    public void TargetDied()
    {
        if(!focused || Waiting || Dead) return;
        end=now();
        Finished=true;
    }
    public long DurationMs=>Waiting?0:Math.Max(1,Ms);
    readonly Fight fight=new(0);
    public Guid IdKey {get;}=Guid.NewGuid();
    public int? MaxHp;
    long Gains;
    readonly Dictionary<string,int> actors=new(){{"Self",1}};
    readonly Dictionary<ulong,int> targets=new();
    readonly Dictionary<long,int> casts=new();
    readonly List<byte[]> parts=new();
    readonly MemoryStream current=new();
    int seq,partEvents;
    bool overflow;
    int? Actor(string name)
    {
        if(name=="Unknown") return null;
        if(!actors.TryGetValue(name,out int id)) actors[name]=id=actors.Count+1;
        if(id>1024) overflow=true;
        return id;
    }
    int Target(ulong id)
    {
        if(focused) return 1;
        if(!targets.TryGetValue(id,out int n)) targets[id]=n=targets.Count+1;
        if(n>50000) overflow=true;
        return n;
    }
    long Ms=>(Finished?end:now())-start;
    void Event(object value)
    {
        if(overflow) return;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        if(partEvents>=32000 || current.Length+bytes.Length+2>2*1024*1024)
        {
            parts.Add(Seal());
            current.SetLength(0);
            partEvents=0;
            if(parts.Count>=32) { overflow=true; return; }
        }
        current.WriteByte(partEvents++==0?(byte)'[':(byte)',');
        current.Write(bytes);
    }
    byte[] Seal()
    {
        var bytes=new byte[current.Length+1];
        Buffer.BlockCopy(current.GetBuffer(),0,bytes,0,(int)current.Length);
        bytes[^1]=(byte)']';
        return bytes;
    }
    internal static string? ActionKey(string label)=>label switch {
        "Whirlwind Attack"=>"whirlwind_attack","Melee + Hate"=>"melee_hate","Trip"=>"trip",
        "Two-handed melee"=>"two_handed_melee","Melee"=>"melee","Ranged"=>"ranged","Unarmed"=>"unarmed",
        "Unassigned"=>"unassigned","Sunder"=>"sunder","Moonlance"=>"moonlance","Ice Flowers"=>"ice_flowers",
        _ when label.StartsWith("ability_",StringComparison.Ordinal) && uint.TryParse(label.AsSpan(8),out var did) && did>0 && label=="ability_"+did=>label,
        _=>null
    };
    public void Signal(ulong id,string source,uint fx,uint secondaryFx,long original,string label,uint definition=0)
    {
        if(Waiting || Finished || overflow || fx==0)return;
        var ms=Ms;
        int? cast=null,actor=Actor(source);
        if(original!=0 && actor!=null && ActionKey(label) is string action)
        {
            if(!casts.TryGetValue(original,out int key))
            {
                if(casts.Count>=50000) {overflow=true;return;}
                casts[original]=key=casts.Count+1;
                Event(new {seq=++seq,ms,kind="cast",cast=key,actor,action,abilityDid=Id(definition)});
            }
            cast=key;
        }
        Event(new {seq=++seq,ms,kind="hit_signal",cast,actor,target=Target(id),fx,secondaryFx});
    }
    public void Gain(int before,int after)
    {
        if(Waiting || Finished) return;
        Gains+=after-before;
        Event(new {seq=++seq,ms=Ms,kind="hp_gain",recipient="self",before,after});
    }
    static double Round(float n)=>Math.Round(n,2);
    public void Move(uint block,int room,System.Numerics.Vector3 at,float? heading)
    {
        if(Waiting || Finished)return;
        int? facing=heading is float h?((int)MathF.Round(h)%360+360)%360:null;
        Event(new {seq=++seq,ms=Ms,kind="move",block,room,x=Round(at.X),y=Round(at.Y),z=Round(at.Z),heading=facing});
    }
    // The target number matches the damage events. It is null for a monster the player never damaged.
    public void Death(ulong id,bool damaged,uint targetDid,uint block,int room,System.Numerics.Vector3 at)
    {
        if(Waiting || Finished)return;
        Event(new {seq=++seq,ms=Ms,kind="death",target=damaged?Target(id):(int?)null,targetDid=Id(targetDid),block,room,x=Round(at.X),y=Round(at.Y),z=Round(at.Z)});
    }
    public long Damage=>fight.Loss;
    public bool Active=>fight.Drops>0;
    public void Add(Drop d,ulong id,uint targetDid=0,uint flags=0)
    {
        bool fatal=focused && d.Before>0 && d.Amount>=d.Before;
        if(Waiting || overflow || (Finished && !(CanSettle && fatal))) return;
        if(fatal) lethal=true;
        if(Dead) d=d with {Time=end};
        TargetRun?.Add(d,id);
        fight.Add(d.Time,d.Amount,d.Key,d.BelowZero,d.Definition,d.Cast);
        int? cast=casts.TryGetValue(d.Cast,out var key)?key:null;
        var action=ActionKey(d.Key.Action);
        var actor=action==null?null:Actor(d.Key.Source);
        if(FromEvents){
            Event(new {seq=++seq,ms=Ms,kind="component",target=Target(id),targetDid=Id(targetDid),
                raw=d.Amount+d.BelowZero,effective=d.Amount,flags,cast,actor,action,abilityDid=Id(d.Definition)});
            return;
        }
        Event(new {seq=++seq,ms=Ms,kind="observed_loss",target=Target(id),before=d.Before,
            after=d.Before-d.Amount-d.BelowZero,cast,actor,action,abilityDid=Id(d.Definition)});
    }

    public UploadSnapshot Snapshot(Zone zone,string version,string? gameBuild)
    {
        if(overflow) throw new InvalidOperationException("Replay exceeds upload limits. Start a shorter recording.");
        if(focused && !Dead) throw new InvalidOperationException("Wait for the focused target to die before uploading.");
        if(!Active) throw new InvalidOperationException("Record damage before uploading.");
        if(!focused && zone.QuestId==0) throw new InvalidOperationException("Enter a quest or enable Focus Target before recording damage.");
        int level=zone.Level??0;
        if(level is <1 or >40 || zone.Classes.Count is <1 or >3 || zone.Classes.Values.Sum()!=Math.Min(20,level))
            throw new InvalidOperationException("Waiting for a complete class split and level.");
        var durationMs=DurationMs;
        if(durationMs>86400000) throw new InvalidOperationException("Recording exceeds 24 hours.");
        var classes=zone.Classes.Select(c=>new {
            @base=c.Key switch {"Dragon Lord"=>"fighter","FavoredSoul"=>"favored_soul",_=>c.Key.ToLowerInvariant()},
            archetype=c.Key=="Dragon Lord"?"dragon_lord":null,levels=c.Value
        }).ToArray();
        var diff=zone.Difficulty.ToLowerInvariant().Split(' ');
        string? tier=diff[0] is "heroic" or "epic" or "legendary" ? diff[0]:null;
        var name=diff[tier!=null && diff.Length>1?1:0];
        int? skulls=name.StartsWith('r') && int.TryParse(name[1..],out int n) && n is >=1 and <=10?n:null;
        string? difficulty=skulls.HasValue?"reaper":name is "solo" or "casual" or "normal" or "hard" or "elite" or "reaper"?name:null;
        var type=focused?"target":"instance";
        var header=new Dictionary<string,object?>{
            ["schema"]="ddobuilds.run.v1",["type"]=type,["runId"]=IdKey,["origin"]="live",
            ["meterVersion"]=version,["gameBuild"]=gameBuild,["startedAt"]=utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",System.Globalization.CultureInfo.InvariantCulture),
            ["durationMs"]=durationMs,["endReason"]=Dead?"target_lost":Finished?"completed":"manual",
            ["quest"]=new {did=Id(zone.QuestId),areaDid=Id(zone.AreaId),tier,difficulty,skulls},
            ["character"]=new {level,classes,buildSnapshotId=(string?)null},
            ["capture"]=new {complete=Finished && !Partial,gaps=Array.Empty<object>(),truncated=false,errors=0,
                measurement=FromEvents?"damage_fraction_v1":"target_hp_delta",attribution=FromEvents?"originator_v1":"single_cast_450ms_v1"}
        };
        if(!string.IsNullOrWhiteSpace(zone.World))header["world"]=zone.World;
        if(!focused && Participation!=null)header["participation"]=Participation;
        if(focused) header["target"]=new {id=1,did=Id(TargetDefinition)};

        var abilities=new List<object>();
        long self=0,other=0;
        foreach(var (key,row) in fight.Rows)
        {
            var action=ActionKey(key.Action);
            if(action==null || (key.Source!="Self" && !key.Source.StartsWith("Other ",StringComparison.Ordinal))) continue;
            if(!actors.TryGetValue(key.Source,out int actor)) actors[key.Source]=actor=actors.Count+1;
            if(actor==1)self+=row.Loss;else other+=row.Loss;
            abilities.Add(new {actor,action,did=Id(row.Definition),amount=row.Loss,drops=row.Drops,casts=row.Casts});
        }
        if(abilities.Count>64) throw new InvalidOperationException("Too many source and ability combinations.");
        var summary=new {revision="hp-v1",total=fight.Loss,self,other,unknown=fight.Loss-self-other,gains=Gains,
            hits=fight.Drops,targetMaxHp=focused && MaxHp>0?MaxHp:null,abilities};
        var chunks=parts.Append(Seal()).ToArray();
        var sha256=chunks.Select(p=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(p)).ToLowerInvariant()).ToArray();
        var json=JsonSerializer.Serialize(new {header,summary,sha256});
        return new(IdKey,json,chunks,$"{type} · {zone.Place} · {durationMs/1000d:N1}s · {self*1000d/durationMs:N0} personal DPS");
    }
    static uint? Id(uint value)=>value==0?null:value;
}

internal record GearDetail(string slot,uint item,int position,uint did,int? socket,string label);
internal record RunBuild(string CharacterName,string Source,DateTime CapturedAt,string Xml,GearDetail[]? GearDetails=null);
internal record UploadSnapshot(Guid Id,string Json,byte[][] Parts,string Description)
{
    public RunBuild? Build {get;init;}
    public string Manifest(){
        if(Build is not {} b)return Json;
        using var doc=JsonDocument.Parse(Json);
        var m=doc.RootElement;
        return JsonSerializer.Serialize(new {
            header=m.GetProperty("header"),summary=m.GetProperty("summary"),sha256=m.GetProperty("sha256"),
            publication="public",build=new {characterName=b.CharacterName,source=b.Source,capturedAt=b.CapturedAt,ddobuild=b.Xml,gearDetails=b.GearDetails??Array.Empty<GearDetail>()}
        });
    }
}

internal sealed class MeterLoginRequired():InvalidOperationException("Log in to DDO Builds via Discord again.") {}

internal static class RunUpload
{
    static readonly HttpClient Http=new(new HttpClientHandler {AllowAutoRedirect=false}) {Timeout=TimeSpan.FromSeconds(30)};
    public static bool ValidSite(string url)=>url==MeterConnection.Origin;
    public static async Task Send(string site,string token,UploadSnapshot snapshot)
    {
        if(!ValidSite(site) || !Regex.IsMatch(token,@"\A[a-f0-9]{64}\z")) throw new InvalidOperationException("Reconnect Discord before uploading.");
        var endpoint=site+"/api/runs/uploads";
        async Task<JsonElement> Call(HttpMethod method,string path,byte[]? bytes=null)
        {
            using var request=new HttpRequestMessage(method,endpoint+path);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            if(bytes!=null)
            {
                request.Content=new ByteArrayContent(bytes);
                request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json");
            }
            using var response=await Http.SendAsync(request);
            if((int)response.StatusCode==401)throw new MeterLoginRequired();
            if(!response.IsSuccessStatusCode) throw new InvalidOperationException((int)response.StatusCode switch {
                429=>"Upload limit reached. Try again later.",
                413=>"Compressed upload exceeds the size limit. The local trace is unchanged.",409=>"Upload conflict. Resume the pending recording first.",422=>"Server rejected the recording.",
                _=>"Upload failed (HTTP "+(int)response.StatusCode+")."
            });
            return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        }
        var init=await Call(HttpMethod.Post,"",Encoding.UTF8.GetBytes(snapshot.Manifest()));
        if(init.TryGetProperty("id",out var existing) && existing.TryGetGuid(out _)) return;
        var path="/"+init.GetProperty("uploadId").GetGuid();
        var progress=await Call(HttpMethod.Get,path);
        foreach(var index in progress.GetProperty("missing").EnumerateArray())
        {
            var i=index.GetInt32();
            await Call(HttpMethod.Put,path+"/"+i,snapshot.Parts[i]);
        }
        var done=await Call(HttpMethod.Post,path+"/complete");
        if(!done.GetProperty("id").TryGetGuid(out _)) throw new InvalidOperationException("Unconfirmed upload.");
    }
}
