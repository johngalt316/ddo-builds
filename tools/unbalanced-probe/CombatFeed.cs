using System.Buffers.Binary;
using System.Collections;
using System.Reflection;

namespace Unbalanced;

// Dungeon Helper decodes the server's combat feedback but has no SDK event for
// it. It does keep a bounded list of recent messages with a method that copies
// the list. This only calls that copy method: no hooks, patches or writes.
// The host's names are obfuscated, so match the shape and stay off unless
// exactly one type fits.
internal sealed class CombatFeed
{
    // GWM_CombatSystem::PostCEvt_UI_OnCombatResult and its CombatResult package.
    internal const ushort System=1304,Event=16,Result=1743;
    const uint Inline=0x10000000;
    internal sealed record Part(uint[] Values,ulong[] Ids);
    internal sealed record Hit(DateTime Time,int Length,ushort List,Part[]? Results,ulong Id,int[]? Offsets);

    readonly Action<object> copy;
    readonly IList rows;
    readonly FieldInfo sequence,time,system,message,payload;
    long last=-1;
    bool primed;
    internal long Missed {get;private set;}

    CombatFeed(MethodInfo method,Type row)
    {
        rows=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(row))!;
        copy=list=>method.Invoke(null,[list]);
        var fields=Fields(row);
        FieldInfo Only(Type t)=>fields.Single(f=>f.FieldType==t);
        sequence=Only(typeof(long));time=Only(typeof(DateTime));payload=Only(typeof(byte[]));
        // The host declares the package before the message number.
        var ids=fields.Where(f=>f.FieldType==typeof(ushort)).OrderBy(f=>f.MetadataToken).ToArray();
        system=ids[0];message=ids[1];
    }
    static FieldInfo[] Fields(Type t)=>t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
    static bool IsRow(Type t)
    {
        if(!t.IsClass || t.IsGenericType)return false;
        var fields=Fields(t);
        int Count(Type kind)=>fields.Count(f=>f.FieldType==kind);
        return Count(typeof(long))==1 && Count(typeof(DateTime))==1 && Count(typeof(byte[]))==1 && Count(typeof(ushort))==2;
    }
    internal static Type[] Types(Assembly host)
    {
        try{return host.GetTypes();}
        catch(ReflectionTypeLoadException e){return e.Types.OfType<Type>().ToArray();}
    }
    internal static CombatFeed? Open(IEnumerable<Type> types)
    {
        var found=new List<(MethodInfo method,Type row)>();
        foreach(var type in types.Where(t=>t.IsAbstract && t.IsSealed && !t.IsGenericType))
            foreach(var method in type.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)){
                if(method.ReturnType!=typeof(void) || method.IsGenericMethod)continue;
                var args=method.GetParameters();
                if(args.Length!=1 || !args[0].ParameterType.IsGenericType ||
                   args[0].ParameterType.GetGenericTypeDefinition()!=typeof(List<>))continue;
                var row=args[0].ParameterType.GetGenericArguments()[0];
                if(IsRow(row))found.Add((method,row));
            }
        return found.Count==1?new(found[0].method,found[0].row):null;
    }
    // The first read only marks the current position, so nothing from before
    // the recording is returned. Other message types are never returned.
    internal List<Hit> Read()
    {
        var hits=new List<Hit>();
        rows.Clear();
        copy(rows);
        try{
            if(rows.Count==0){primed=true;return hits;}
            var newest=(long)sequence.GetValue(rows[rows.Count-1])!;
            if(!primed){primed=true;last=newest;return hits;}
            if(newest<last)last=-1; // The host cleared its list.
            var oldest=(long)sequence.GetValue(rows[0])!;
            if(oldest>last+1)Missed+=oldest-last-1;
            for(int i=rows.Count-1;i>=0;i--){
                var row=rows[i];
                if(row==null)continue;
                if((long)sequence.GetValue(row)!<=last)break;
                if((ushort)system.GetValue(row)! !=System || (ushort)message.GetValue(row)! !=Event)continue;
                hits.Add(Parse((DateTime)time.GetValue(row)!,payload.GetValue(row) as byte[]??[]));
            }
            last=newest;
            hits.Reverse();
            return hits;
        }finally{rows.Clear();}
    }
    internal static Hit Parse(DateTime time,byte[] data)
    {
        // A list of results: u8 object count (the list and its k results), that
        // many u32 references, u32 marker, u16 list package, u32 length, k u32
        // references, k results of 42 bytes, then the message's own u64.
        // A result is u32 marker, u16 package, five u32 and two u64.
        int k=data.Length>0?data[0]-1:0;
        if(k<1 || data.Length!=23+50*k)return Unknown();
        int start=15+8*k;
        uint U32(int at)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
        ulong U64(int at)=>BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at));
        ushort U16(int at)=>BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
        if(U16(11+4*k)!=k)return Unknown();
        var results=new Part[k];
        for(int i=0;i<k;i++){
            int at=start+42*i;
            if(U32(at) is not (0 or Inline) || U16(at+4)!=Result)return Unknown();
            results[i]=new(Enumerable.Range(0,5).Select(n=>U32(at+6+4*n)).ToArray(),[U64(at+26),U64(at+34)]);
        }
        return new(time,data.Length,U16(9+4*k),results,U64(data.Length-8),null);
        // Offsets of the result package only, to show how the layout differs.
        Hit Unknown()=>new(time,data.Length,0,null,0,
            Enumerable.Range(0,Math.Max(0,data.Length-1)).Where(i=>BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i))==Result).ToArray());
    }
}
