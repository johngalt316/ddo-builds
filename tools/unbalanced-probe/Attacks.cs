using System.Text.RegularExpressions;
using DdoMeter;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

// Classifies weapon attacks from their own game definitions, so class,
// racial and Epic Destiny attacks need no list of IDs here.
public sealed partial class Plugin
{
    internal sealed record WeaponAttack(string Name,string Style,uint Did,bool Basic);
    readonly Dictionary<uint,WeaponAttack?> attacks=new();
    readonly Dictionary<string,string> attackStyles=new();
    (uint Did,long At) lastAttack;
    static readonly Regex notWeapon=new("___Cast_|GenericSpellAction|ActivateMonkAbility|PerfectPeace|ShifterHowl|eldritchblast",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex thrownScript=new("Thrown",RegexOptions.CultureInvariant);
    static readonly Regex rangedScript=new("Ranged|BowShoot|CrossbowShoot|MissileAttack|Rally_Ranged",RegexOptions.CultureInvariant);
    static readonly Regex meleeScript=new("_attk_|Melee|Weaponcharge|Shieldcharge",RegexOptions.CultureInvariant);
    internal WeaponAttack? Attack(uint did)
    {
        if(did==0 || game==null)return null;
        lock(gate){
            if(attacks.TryGetValue(did,out var known))return known;
            WeaponAttack? found=null;
            try{
                var pm=game.PropertyMaster;
                var row=pm.GetPropertyCollection(did);
                if(row==null)return null;
                var target=(row.GetProperty((uint)P.Action_Action_m_eTargetType) as IBitFieldProperty)?.Values;
                if(target?.Any(v=>v?.ToString()=="Foe")==true){
                    string Script(P key)=>(row.GetProperty((uint)key) as IEnumProperty)?.EnumString??"";
                    var scripts=string.Join(" ",new[]{P.Action_Action_m_eChargeUpScriptID,P.Action_Action_m_eEffectMonitorScriptID,
                        P.Action_Action_m_eDeliveryScriptID,P.Action_Action_m_eActionScriptID,P.Action_Action_m_eHoldScriptID}.Select(Script));
                    var title=row.GetProperty((uint)P.Action_Action_m_siName) as IStringInfoProperty;
                    var name=title?.Text;
                    if(string.IsNullOrWhiteSpace(name))name=title?.GetText(pm,null,row);
                    if(string.IsNullOrWhiteSpace(name) || name=="N/A")name="Weapon attack";
                    bool selector=Id(row,P.Feat_AttackSelector__m_didMeleeAttack)!=0 || Id(row,P.Feat_AttackSelector__m_didUnarmedAttack)!=0;
                    // Only weapon damage uses this multiplier.
                    bool weapon=Fraction(row,P.Feat_DamageMultiplierBonus)>0 || scripts.Contains("_Monk_");
                    string? style=notWeapon.IsMatch(scripts) || name.Contains("Eldritch Blast")?null:
                        thrownScript.IsMatch(scripts)?"Thrown":rangedScript.IsMatch(scripts)?"Ranged":scripts.Contains("Unarmed")?"Unarmed":
                        selector || meleeScript.IsMatch(scripts)?"Melee":weapon?"Weapon":null;
                    if(style!=null){
                        bool basic=name is "Attack" or "Bow Attack" or "Crossbow Attack" or "Repeating Crossbow Attack" or "Thrown Attack";
                        var parent=(uint)Id(row,P.Feat_BaseFeat);
                        var skill=Skills.Find(did,"")??Skills.Find(parent,"");
                        if(!basic && skill!=null)name=skill.Name;
                        found=new(name,style,skill?.Definitions[0]??did,basic);
                        var image=(uint)Id(row,P.Action_Action_m_didIcon);
                        if(!basic && image!=0)spellIcons.TryAdd(name,new Skill(name,image,skill?.Asset,found.Did));
                    }
                }
            }catch{return null;}
            return attacks[did]=found;
        }
    }
    // Some Epic Strikes fire an ordinary shot or swing and name the ability only as its parent.
    internal WeaponAttack? NamedOr(uint action,uint parent)
    {
        var attack=Attack(action);
        return attack is not {Basic:false} && Attack(parent) is {Basic:false} named && named.Did!=MeleeModifier.Hate?named:attack;
    }
    // Many attacks work with several weapons. The equipped weapon decides.
    internal static string AttackStyle(string defined,CombatStyle held)=>held switch {
        CombatStyle.Thrown or CombatStyle.Thrown_Shield when defined!="Melee"=>"Thrown",
        CombatStyle.Bow or CombatStyle.Crossbow or CombatStyle.RepeatingCrossbow or CombatStyle.DualCrossbow when defined=="Weapon"=>"Ranged",
        CombatStyle.Unarmed or CombatStyle.Unarmed_Shield or CombatStyle.PunchWeapon when defined is "Weapon" or "Melee"=>"Unarmed",
        CombatStyle.Undef=>defined,
        _=>defined=="Weapon"?"Melee":defined
    };
    // The melee script names the attack as it resolves, on hits and misses.
    bool HitScript(long now,string fx,ulong target,IPropertyCollection? props)
    {
        var action=(uint)Id(props,P.Action_ScriptParams_m_didAction);
        // Some targets, such as other players, get no targeted script. The swing callback and the area
        // detection script also mark when an attack resolves.
        bool targeted=fx=="Combat_OnHit_Agent__Melee";
        if(targeted || fx.StartsWith("Combat_Callbacks_Player__") || fx.StartsWith("Action_Detection_Agent__MeleeAttackBothHands")){
            if(action==0 || (targeted && (target==0 || target==self)))return targeted;
            if(targeted)Engage(target);else {target=0;Engage(Id(props,P.Action_ScriptParams_m_iidTarget));}
            var attack=NamedOr(action,(uint)Id(props,P.Action_ScriptParams_m_didParentAction));
            bool basic=attack is not {Basic:false};
            var state=me?.InstanceProperties;
            var name=basic?BasicMelee((CombatStyle)Id(state,P.CL_CombatStyle),Id(state,P.Feat_IsTwoHandedFighting)>0):attack!.Name;
            var style=AttackStyle(attack?.Style??"Melee",(CombatStyle)Id(state,P.CL_CombatStyle));
            run.Confirm(now,target,action,name,attack?.Did??action,style);
            single?.Confirm(now,target,action,name,attack?.Did??action,style);
            return targeted;
        }
        if(fx=="Action_Monitor_Agent__Destiny2_Fury_Adrenaline"){
            Spell(action);
            BeginAction("Adrenaline");
            run.NextHit(now,"Adrenaline",action);single?.NextHit(now,"Adrenaline",action);
            return true;
        }
        return false;
    }
    // True when this script belongs to a named weapon attack.
    bool NamedAttack(long now,string fx,uint action,uint parent,ulong intended)
    {
        if(!(fx.StartsWith("Combat_Anim_") || fx.StartsWith("Combat_Callbacks_Player__") || fx.StartsWith("Action_Monitor_") ||
            fx.StartsWith("Action_Anim_") || fx.StartsWith("Abilities_")))return false;
        if(NamedOr(action,parent) is not {Basic:false} attack)return false;
        // Hate uses the ordinary swing and is labelled with it.
        if(attack.Did==MeleeModifier.Hate)return false;
        // One activation sends an animation, a monitor and sometimes a callback.
        bool repeat=lastAttack.Did==attack.Did && now-lastAttack.At<600;
        if(repeat)return true;
        lastAttack=(attack.Did,now);
        var style=attackStyles[attack.Name]=AttackStyle(attack.Style,(CombatStyle)Id(me?.InstanceProperties,P.CL_CombatStyle));
        Engage(intended);
        BeginAction(attack.Name);
        if(!run.Saved)run.Action(now,attack.Name,attack.Did,true,false,intended,DamageKinds.Physical,action,style);
        if(intended==0 || intended==self || intended==single?.Focus)
            single?.Action(now,attack.Name,attack.Did,true,false,intended,DamageKinds.Physical,action,style);
        return true;
    }
}
