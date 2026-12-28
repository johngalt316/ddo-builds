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
