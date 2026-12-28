using VoK.Sdk.Properties;
using P = VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

// Local callback diagnostics only. No SDK references survive the callback.
// A typed getter can return a default on an absent field. Keep each channel
// separate and never interpret these values as damage for scoring.
internal static class DamageProbe
{
    internal static object? Number(IProperty? p)
    {
        object? typed=p switch {
            IBitFieldProperty bits=>bits.RawValue,
            IUInt32Property u=>u.UInt32Value,
            IInt32Property i=>i.Int32Value,
#if !NET10_0_OR_GREATER
            IUInt64Property u=>u.UInt64Value,
#endif
            IInt64Property i=>i.Int64Value,
            IByteProperty b=>b.ByteValue,
            _=>null
        };
        if(typed!=null) return typed;
        var value=p?.Value;
        if(value is int or uint or byte or short or ushort or bool or Enum or long or ulong) return value;
        if(value is string text && long.TryParse(text,out var parsed)) return parsed;
        return null;
    }

#if !DH5 || DEV
    static readonly P[] Keys=[P.DamageValue,P.DamageFlags,P.Magic_Damage_Type,P.vfxDamageType];

    internal static object Inspect(IPropertyCollection? collection,IReadOnlyDictionary<uint,IProperty>? map,bool failed)
    {
        string state=collection==null?"no_collection":failed?"dictionary_error":map==null?"no_dictionary":
            map.Count==0?"empty":"populated";
        if(collection==null)return new {state};
        var errors=new List<string>();
        T? Read<T>(string operation,Func<T> read)
        {
            try { return read(); } catch { errors.Add(operation); return default; }
        }
        object? Describe(IProperty? value,P key)
        {
            if(value==null)return null;
            if(value.PropertyId!=(uint)key)return new { mismatched=true };
            return new { type=value.Type, number=Number(value),
                scalar=value switch {IFloatProperty f=>(double?)f.FloatValue, IDoubleProperty d=>d.DoubleValue,_=>null} };
        }
        var checks=new Dictionary<string,object>();
        foreach(var key in Keys)
        {
            uint id=(uint)key;
            var enumerated=Read(key+".enumerated",()=>Describe(map?.GetValueOrDefault(id),key));
            var direct=Read(key+".direct",()=>Describe(collection.GetProperty(id),key));
            var unsigned=Read(key+".uint",()=>collection.GetUInt32PropertyValue(id));
            var signed=Read(key+".int",()=>collection.GetInt32PropertyValue(id));
            var scalar=Read(key+".float",()=>collection.GetFloatPropertyValue(id));
            if(enumerated!=null || direct!=null || unsigned!=null || signed!=null || scalar!=null)
                checks[key.ToString()]=new {enumerated,direct,unsigned,signed,scalar};
        }
        return new {state,count=map?.Count,checks,errors};
    }
#endif
}