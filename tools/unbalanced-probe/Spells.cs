using DdoMeter;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;
public sealed partial class Plugin
{
    readonly Dictionary<uint,Skill> spells=new();
    readonly HashSet<uint> healingSpells=new();
    internal bool IsHealing(uint did){
        lock(gate)return healingSpells.Contains(did);
    }
    readonly Dictionary<uint,uint> elements=new();
    // Elements of the harmful effects that have a damage formula. Buffs, crowd
    // control and unknown definitions return 0 and are never credited with damage.
    internal uint Elements(uint variant){
        if(variant==0 || game==null)return 0;
        lock(gate){
            if(elements.TryGetValue(variant,out var known))return known;
            uint found=0;
            try{
                var pm=game.PropertyMaster;
                var seen=new HashSet<uint>();
                void Visit(uint did,int depth){
                    if(did==0 || depth>5 || seen.Count>=64 || !seen.Add(did))return;
                    var row=pm.GetPropertyCollection(did);
                    if(row?.Properties==null)return;
                    if((row.GetProperty((uint)P.DamageEquation) as IArrayProperty)?.Properties?.Count>0 && Id(row,P.Effect_IsHarmful)!=0)
                        found|=(uint)Id(row,P.DamageFlags);
                    void Links(IEnumerable<IProperty> items,int level){
                        foreach(var item in items){
                            if(item is IArrayProperty a){if(level<8 && a.Properties!=null)Links(a.Properties,level+1);}
                            else if((P)item.PropertyId is P.Effect or P.Action_Action_m_didAuxiliaryAction &&
                                DamageProbe.Number(item) is {} link)Visit(Convert.ToUInt32(link),depth+1);
                        }
                    }
                    Links(row.Properties,0);
                }
                var definition=pm.GetPropertyCollection(variant);
                var master=(uint)Id(definition,P.Spell_Master);
                Visit(master!=0?master:variant,0);
            }catch{return 0;}
            return elements[variant]=found&DamageKinds.Elements;
        }
    }
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Skill> spellIcons=new();

    // The class variant can lack a display name and an icon. Follow the static
    // definition, never the animation name (Ice Flowers uses the Quench FX).
    internal Skill? Spell(uint variant){
        if(variant==0 || game==null)return null;
        lock(gate){
            if(spells.TryGetValue(variant,out var known))return known;
            try{
                var pm=game.PropertyMaster;
                var row=pm.GetPropertyCollection(variant);
                var master=(uint)Id(row,P.Spell_Master);
                var did=master!=0?master:variant;
                if(master!=0)row=pm.GetPropertyCollection(master);
                var property=row?.GetProperty((uint)P.Action_Action_m_siName) as IStringInfoProperty;
                var name=property?.Text;
                if(string.IsNullOrWhiteSpace(name))name=property?.GetText(pm,null,row);
                if(string.IsNullOrWhiteSpace(name))return null;
                if(name=="Moon Lance")name="Moonlance";
                var image=(uint)Id(row,P.Action_Action_m_didIcon);
                var skill=new Skill(name,image,Skills.Find(0,name)?.Asset,did);
                // DAT Spell_AIHintType 2 is used by Heal, Mass Heal and Cure Wounds.
                // The offensive spells in the caster capture use 16.
                if(Id(row,P.Spell_AIHintType)==2)healingSpells.Add(did);
                spellIcons[name]=skill;
                return spells[variant]=spells[did]=skill;
            }catch{return null;}
        }
    }
}
