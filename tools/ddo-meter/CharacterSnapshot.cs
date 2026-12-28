using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

// Transient, local input to the XML writer. No character identifiers or
// property dictionary are serialized. The writer chooses the fields to emit.
internal sealed class CharacterSnapshot
{
    public readonly Dictionary<string,double> Values=new(StringComparer.OrdinalIgnoreCase);
    public readonly List<(int Level,uint Did,string? Name)> Choices=[];
    public readonly Dictionary<string,string> Gear=new();
    public readonly Dictionary<string,uint> GearDefinitions=new();
    public readonly Dictionary<string,List<(int Position,string Name,uint Did,int? SlotId)>> Inserts=new();
    public readonly List<string> Notes=[];
    public readonly Dictionary<string,uint[]> SelectedRanks=new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string,int> TreeSpend=new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> SpentTrees=new(StringComparer.OrdinalIgnoreCase);
    public string? Race,Alignment,Subclass;
#if DH5
    internal string? ActiveName;
    internal readonly HashSet<string> IncompleteEquipment=new();
#endif
    public int Get(string name)=> (int)Values.GetValueOrDefault(name);
    public bool Has(string key)=>Get(key)>0;
    static T? Try<T>(Func<T> read) { try{return read();}catch{return default;} }

#if DH5
    public static async Task<CharacterSnapshot> ReadAsync(IDdoGameDataProvider game,Equipment.Examinations? events=null,Action<int,int>? progress=null)
#else
    public static CharacterSnapshot Read(IDdoGameDataProvider game)
#endif
    {
        var self=game.GetCurrentCharacterId();
#if DH5
        if(self is null or 0 || await game.GetEntityAsync(self.Value) is not {IsDeleted:false} player)
#else
        if(self is null or 0 || game.GetEntity(self.Value) is not {IsDeleted:false} player)
#endif
            throw new InvalidOperationException("Log in to a character before exporting.");
        var s=new CharacterSnapshot();
#if DH5
        s.ActiveName=player.Name;
#endif
        string? Definition(uint did)
        {
            var props=Try(()=>game.GetWeenieProperties(did)) ?? Try(()=>game.PropertyMaster.GetPropertyCollection(did));
            if(props==null) return null;
            foreach(var key in new[]{P.Feat_Name,P.Action_Action_m_siName,P.Name})
            {
                var name=Try(()=>props.GetProperty((uint)key) switch {
                    IStringInfoProperty text=>text.GetText(game.PropertyMaster,null,props) ?? text.Text,
                    IStringProperty text=>text.StringValue,_=>null
                });
                if(!string.IsNullOrWhiteSpace(name)) return name.Trim();
            }
            return null;
        }
        static uint Id(IProperty p)=>Try(()=>Convert.ToUInt32(DamageProbe.Number(p)));
        void ReadFields(IPropertyCollection? set)
        {
            if(set?.Properties==null)return;
#if DH5
            foreach(var p in set.Properties)
#else
            foreach(var p in set.Properties.Values)
#endif
            {
                var key=(P)p.PropertyId;
                if(key==P.FeatRespec_FeatChoicesArray && p is IArrayProperty choices && s.Choices.Count==0)
                {
                    foreach(var group in choices.Properties.OfType<IArrayProperty>())
                    {
                        var lvl=group.Properties.FirstOrDefault(x=>x.PropertyId==(uint)P.FeatRespec_CharacterLevel);
                        if(lvl==null || Id(lvl) is 0 or >40)continue;
                        foreach(var list in group.Properties.OfType<IArrayProperty>().Where(x=>x.PropertyId==(uint)P.FeatRespec_FeatList))
                            foreach(var feat in list.Properties.Where(x=>x.PropertyId==(uint)P.FeatRespec_Feat))
                                s.Choices.Add(((int)Id(lvl),Id(feat),Definition(Id(feat))));
                    }
                }
                if(key is P.WAL_DRS_Race or P.WAL_DRS_Alignment)
                {
                    var text=Try(()=>(p as IEnumProperty)?.EnumString) ?? Definition(Id(p));
                    if(key==P.WAL_DRS_Race)s.Race??=text; else s.Alignment??=text;
                }
                if(p is IArrayProperty)continue;
                var name=key.ToString();
                if(name.EndsWith("_Subclass") && Id(p)>0) s.Subclass??=Definition(Id(p));
                var number=Try(()=>p is IFloatProperty f ? (double?)f.FloatValue :
                    p is IDoubleProperty d ? d.DoubleValue : DamageProbe.Number(p) is {} value ? Convert.ToDouble(value) : (double?)null);
                if(number is double v && double.IsFinite(v) && Math.Abs(v)<int.MaxValue)
                    s.Values.TryAdd(name,v);
            }
        }
        ReadFields(Try(()=>player.InstanceProperties));
#if DH5
        ReadFields(Try(()=>player.DetailedProperties));
        IPropertyCollection? build=null;
        try {build=(await game.GetCharacterBuildDataAsync(self.Value))?.Properties;}catch { }
#else
        ReadFields(Try(()=>player.PropertyCollection));
        var build=Try(()=>game.GetCharacterBuildData(self.Value));
#endif
        ReadFields(build);
        if(build==null)s.Notes.Add("No cached character-selection data was available.");
        foreach(var trees in new[]{Try(()=>game.Enhancements),Try(()=>game.DestinyTrees),Try(()=>game.ReaperTrees)})
            if(trees!=null)foreach(var tree in trees.Where(t=>t.ActionPointSpend>0)){
                s.Notes.Add($"{tree.Name} spent {tree.ActionPointSpend} AP. Check the imported ranks.");
                if(tree.Name!=null){
                    s.SpentTrees.Add(tree.Name);
                    s.TreeSpend[tree.Name]=(int)tree.ActionPointSpend;
#if DH5
                    var ids=Try(()=>tree.SelectedEnhancements?.ToArray());
                    if(ids is {Length:>0})s.SelectedRanks[tree.Name]=ids;
#endif
                }
            }
#if DH5
        await Equipment.ReadAsync(game,player,s,events,progress);
#else
        Equipment.Read(game,player,s);
#endif
        if(game.GetCurrentCharacterId()!=self)throw new InvalidOperationException("Character changed during export.");
        return s;
    }
}