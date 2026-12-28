using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P = VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

// Copy only relevant values during the callback. Never retain SDK objects or raw buffers.
internal sealed class Trace(IDdoGameDataProvider game, ulong player, ulong initialTarget, long start,bool discover=false,ProbeJournal? journal=null)
{
    internal bool Probing=>journal!=null;
    public FieldScan? Scan { get; }=discover ? new(start) : null;
    int focusNumber;
    public void ScanEntity(long now,ulong id,VoK.Sdk.IEntity entity)
    {
        if(entity.InstanceId==id && (id==player || id==target))
            Scan?.Entity(now,id==player?"self":$"target{focusNumber}",entity);
    }
    ulong target=initialTarget;
    public void ChangeTarget(long now,ulong id,int? hp)
    {
        if(target==id) return;
        target=id;
        focusNumber++;
        Add(now,"focus",new { selected=id!=0,actor=Who(id) });
        Health(now,hp,null,true);
    }
    readonly Dictionary<ulong,string> aliases = new();
    readonly HashSet<uint> abilities = new();
    readonly HashSet<uint> effects = new();
    public Dictionary<uint,uint> IconIds { get; } = new();
    public Dictionary<uint,object[]> DefinitionFields { get; } = new();
    public List<object> Events { get; } = new();
    public bool Truncated { get; private set; }
    public int Errors { get; set; }
    int? previousHp;
    long observedLoss, rawHpDecrease, secondaryRaw;
    int drops;
    public void Health(long now, int? hp, int? max, bool baseline = false)
    {
        if (journal!=null || Truncated || (!baseline && hp==previousHp)) return;
        long rawDecrease=0;
        int effectiveLoss=0;
        if (!baseline && hp is int after && previousHp is int before && before > Math.Max(0,after))
        {
            effectiveLoss=before-Math.Max(0,after);
            rawDecrease=(long)before-after;
            rawHpDecrease+=rawDecrease;
            observedLoss+=effectiveLoss;
            drops++;
        }
        previousHp = hp;
        Add(now,baseline ? "baseline" : "hp",new { hp,max,rawDecrease,effectiveLoss });
    }
    public object Window() => new { observedLoss, rawHpDecrease, drops };
    readonly Dictionary<ulong,int?> extraHp=new();
    long secondaryLoss;
    public void OtherHealth(long now,ulong id,int? hp,bool baseline)
    {
        if (journal!=null || Truncated) return;
        var before=extraHp.GetValueOrDefault(id);
        var decrease=!baseline && before is >0 && hp.HasValue
            ? Math.Max(0,before.Value-Math.Max(0,hp.Value)) : 0;
        if(!baseline && before==hp) return;
        long rawDecrease=decrease>0 ? (long)before!.Value-hp!.Value : 0;
        secondaryRaw+=rawDecrease;
        secondaryLoss+=decrease;
        extraHp[id]=hp;
        Add(now,baseline ? "otherBaseline" : "otherHp",new { target=Who(id),hp,decrease,rawDecrease });
    }
    public object MultiTargetWindow() => new { primaryLoss=observedLoss, secondaryLoss,
        totalRawHpDecrease=rawHpDecrease+secondaryRaw, totalObservedLoss=observedLoss+secondaryLoss, additionalTargets=extraHp.Count };

    readonly Dictionary<bool,(ulong Id,int Hp,int Max)> aboveCap=new();
    public void ObserveCap(long now,ulong id,int? hp,int? max)
    {
        bool self=id==player;
        if (!self && id!=target) return;
        if (hp is null || max is not >0 || hp<=max) { aboveCap.Remove(self); return; }
        var reading=(id,hp.Value,max.Value);
        if (aboveCap.GetValueOrDefault(self)==reading) return;
        aboveCap[self]=reading;
        Add(now,"aboveCap",new { recipient=Who(id),hp,max });
    }

    string Who(ulong id)
    {
        if (id == 0) return "unknown";
        if (id == player) return "self";
        if (id == target && journal==null) return "target";
        if (!aliases.TryGetValue(id, out var label)) aliases[id] = label = $"other-{aliases.Count+1}";
        return label;
    }

    public void Add(long now, string kind, object data)
    {
        if(journal!=null) {journal.Write(kind,data);return;}
        if (Events.Count >= 10000) { Truncated = true; return; }
        Events.Add(new { ms = now - start, kind, data });
    }

    uint Ability(uint id)
    {
        if (id != 0 && abilities.Count < 256) abilities.Add(id);
        return id;
    }

    int Effect(int id)
    {
        if (id!=0 && effects.Count<128) effects.Add(unchecked((uint)id));
        return id;
    }

    // Read static effect metadata separately from observed script properties.
    // A damage flag on a definition can describe a filter, not a hit.
    public Dictionary<uint,string?> Names()
    {
        var result = new Dictionary<uint,string?>();
        var queue = new Queue<uint>(effects.Concat(abilities).Distinct());
        while (queue.TryDequeue(out var id) && result.Count < 384)
        {
            if (result.ContainsKey(id)) continue;
            result[id] = null;
            try
            {
                IPropertyCollection? def;
                try { def = game.GetWeenieProperties(id); }
                catch { def = null; }
                def ??= game.PropertyMaster?.GetPropertyCollection(id);
                if (def == null) continue;
                Scan?.Capture(start,$"definition.{id}",def.Properties?.Values);
                foreach(var key in new[]{P.Action_Action_m_didIcon,P.Effect_Icon,P.Skill_Icon})
                {
                    var value=Number(def.Properties?.GetValueOrDefault((uint)key));
                    if(value!=null && uint.TryParse(value.ToString(),out var imageId) && imageId!=0)
                    {
                        IconIds[id]=imageId;
                        break;
                    }
                }
                var fields = watched.Select(k=>def.Properties?.GetValueOrDefault((uint)k))
                    .OfType<IProperty>().Where(p=>(P)p.PropertyId is
                        P.Effect_ActionDID or P.Effect_SpellDID or P.FeatElement_FeatDID or
                        P.Magic_Damage_Type or P.DamageFlags or P.Weapon_Imbue_Type or
                        P.Action_ScriptParams_m_didAction).ToArray();
                DefinitionFields[id] = Fields(fields);
                foreach(var p in fields)
                    if ((P)p.PropertyId is P.Effect_ActionDID or P.Effect_SpellDID or P.FeatElement_FeatDID
                        or P.Action_ScriptParams_m_didAction && p.Value is int or uint)
                    {
                        var next=unchecked((uint)Convert.ToInt64(p.Value));
                        if (next!=0 && !result.ContainsKey(next)) queue.Enqueue(next);
                    }
                foreach (var key in new[] { P.Action_Action_m_siName, P.Name, P.Effect_Name })
                {
                    var name=def.GetProperty((uint)key) switch
                    {
                        IStringInfoProperty text => text.GetText(game.PropertyMaster, null, def) ?? text.Text,
                        IStringProperty plain => plain.StringValue,
                        _ => null
                    };
                    if (!string.IsNullOrWhiteSpace(name)) { result[id] = name; break; }
                }
            }
            catch { Errors++; }
        }
        return result;
    }

    // Generic Value can be a formatted string. Prefer the SDK's typed
    // accessor and never serialize arbitrary text from a game property.
    internal static object? Number(IProperty? p)=>DamageProbe.Number(p);

    object? Value(IProperty p, int depth)
    {
        var key = (P)p.PropertyId;
        if(journal!=null && key is P.Action_ScriptParams_m_siText or P.Action_Agent_m_siCurrentText)return null;
        if (p is IArrayProperty array && depth < 2) return Fields(array.Properties, depth + 1);
        if (key is P.Combat_LastEnemyHitIID_Script or P.Effect_Originator or P.Damage_Originator or P.Effect_ScriptParam_Originator or P.Effect_ScriptParam_Source
            or P.ScriptParam_TargetIID or P.Action_ScriptParams_m_iidTarget)
            return Who(Convert.ToUInt64(Number(p)));
        if (key is P.Combat_ActiveFeat or P.CL_CurrentlySelectedFeat or P.Action_Agent_m_didCurrentAction or P.Action_Agent_m_didCurrentParentAction or P.Action_Agent_m_didLastAction
            or P.ScriptParam_SpellDID or P.Effect_SpellDID or P.Effect_ActionDID or P.FeatElement_FeatDID or P.Action_ScriptParams_m_didAction
            or P.Action_ScriptParams_m_didParentAction or P.Action_ScriptParams_m_didChoiceSpell)
            return Ability(unchecked((uint)Convert.ToInt64(Number(p))));
        if (attackKeys.Contains(key))
        {
            if(p is IDoubleProperty d && d.DoubleValue is double dv && double.IsFinite(dv)) return d.DoubleValue;
            if(p is IFloatProperty f && f.FloatValue is float fv && float.IsFinite(fv)) return f.FloatValue;
            return Number(p);
        }
        if (key is P.Combat_AttackType or P.Combat_InnateAttackID or P.Weapon_Imbue_Type or P.Combat_Player_m_nAttackID or P.DamageValue or P.DamageFlags or P.Effect_IsCriticalHit or P.Magic_Damage_Type
            or P.vfxDamageType or P.Action_ScriptParams_m_nQuantity or P.DamageReductionValue)
            return Number(p);
        if ((key == P.Action_ScriptParams_m_siText || key == P.Action_Agent_m_siCurrentText) && p is IStringInfoProperty s)
            return new { s.Table, s.Key, s.NumInsertions, number = int.TryParse(s.Text, out var n) ? n : (int?)null };
        return null;
    }

    object[] Fields(IEnumerable<IProperty>? fields, int depth = 0) =>
        fields?.Take(journal==null?48:128).Select(p => {
            object? value = null;
            try { value = Value(p, depth); } catch { Errors++; }
            string? decoded=null;
            try
            {
                if ((P)p.PropertyId is P.DamageFlags or P.Magic_Damage_Type or P.vfxDamageType or P.Combat_AttackType)
                    decoded=p switch {
                        IEnumProperty e=>e.EnumString,
                        IBitFieldProperty b when b.Values!=null=>string.Join(", ",b.Values),
                        _=>null
                    };
            }
            catch { Errors++; }
            return (object)new { field = ((P)p.PropertyId).ToString(), value, decoded };
        }).ToArray() ?? [];

    // A property is a state sample, never a new hit. Preserve empty baselines
    // so a missing field is distinguishable from a probe that didn't run.
    static readonly P[] attackKeys = [
        P.Combat_ActiveFeat, P.CL_CurrentlySelectedFeat, P.Combat_Player_m_nAttackID, P.Combat_Player_m_nAttackCounter, P.Combat_Agent_m_nDamageCounter,
        P.Action_Agent_m_didCurrentAction, P.Action_Agent_m_didCurrentParentAction, P.Action_Agent_m_didLastAction,
        P.Feat_Barbarian_Hate_Agent_m_ttCooldownTimer, P.Feat_SpecialAttack_Agent__m_eAttackHistory,
        P.Combat_Player_m_bAutoAttack, P.Combat_Player_m_bHeldAttack, P.Combat_AttackNumber, P.Combat_AttackSlot,
        P.Action_Attack_Action__m_nAttackNumber, P.Action_Attack_Action__m_bAttackDelivered,
        P.Combat_Agent__m_fDamageMultiplierBonus_Effect, P.Combat_AttackModPercent,
        P.Action_ScriptParams_m_didParentAction, P.Action_ScriptParams_m_eActionType
    ];
    static readonly P[] watched = [..attackKeys, P.DamageValue, P.DamageFlags, P.Damage_Originator,
        P.Magic_Damage_Type, P.Effect_IsCriticalHit, P.Effect_SpellDID, P.ScriptParam_SpellDID,
        P.Action_ScriptParams_m_didAction, P.Action_Agent_m_siCurrentText,
        P.Effect_ActionDID, P.Combat_AttackType, P.Combat_InnateAttackID, P.Weapon_Imbue_Type, P.FeatElement_FeatDID, P.Combat_LastEnemyHitIID_Script, P.vfxDamageType];
    readonly Dictionary<ulong,string> snapshots = new();
    public void Snapshot(long now, ulong id, IReadOnlyDictionary<uint,IProperty>? props)
    {
        if (id != player && id != target) return;
        var fields = Fields(watched.Select(key => props?.GetValueOrDefault((uint)key)).OfType<IProperty>());
        var state = System.Text.Json.JsonSerializer.Serialize(fields);
        if (snapshots.GetValueOrDefault(id) == state) return;
        snapshots[id] = state;
        Add(now,"entityState",new { actor = Who(id), fields });
    }

    readonly Dictionary<(ulong,string),Dictionary<P,object>> prior=new();
    readonly Dictionary<ulong,(int? hp,int? max)> vitals=new();
    static readonly P[] probeKeys=[..watched,P.DamageReductionValue,P.Dungeon_DifficultyLevel,
        P.CachedDungeonDifficulty,P.Dungeon_ReaperLevel,P.Dungeon_CachedReaperLevel];

    // Changes are evidence of SDK state, not damage events. Never read free-form text.
    public void SampleEntity(long now,ulong id,VoK.Sdk.IEntity entity,string reason)
    {
        if(journal==null || journal.Done || entity.IsDeleted || entity.InstanceId!=id)return;
        var actor=Who(id);
        var hp=entity.HitPoints_Current;
        var max=entity.HitPoints_Max;
        if(!vitals.TryGetValue(id,out var old) || old!=(hp,max))
        {
            vitals[id]=(hp,max);
            Add(now,"vitals",new {actor,hp,max,previous=old.hp,previousMax=old.max,reason});
        }
        void Sample(string scope,IReadOnlyDictionary<uint,IProperty>? map)
        {
            if(map==null)return;
            var state=new Dictionary<P,object>();
            foreach(var key in probeKeys)
            {
                if(key==P.Action_Agent_m_siCurrentText || !map.TryGetValue((uint)key,out var property) || property==null)continue;
                try {
                    if(property.PropertyId!=(uint)key)continue;
                    object? value=key is P.Damage_Originator or P.Combat_LastEnemyHitIID_Script
                        ? Value(property,0) : property switch {
                            IFloatProperty f=>f.FloatValue, IDoubleProperty d=>d.DoubleValue, _=>Number(property)
                        };
                    if(value!=null)state[key]=value;
                } catch { Errors++; }
            }
            var previous=prior.GetValueOrDefault((id,scope));
            if(previous!=null && previous.Count==state.Count && state.All(p=>Equals(p.Value,previous.GetValueOrDefault(p.Key))))return;
            var changes=new List<object>();
            foreach(var key in probeKeys)
            {
                var before=previous?.GetValueOrDefault(key);
                var after=state.GetValueOrDefault(key);
                if(!Equals(before,after))changes.Add(new {field=key.ToString(),before,after});
            }
            prior[(id,scope)]=state;
            Add(now,"properties",new {actor,scope,reason,baseline=previous==null,changes});
        }
        try {Sample("instance",entity.InstanceProperties?.Properties);} catch {Errors++;}
        if(id==player || id==target)
            try {Sample("combined",entity.PropertyCollection?.Properties);} catch {Errors++;}
    }

    public void ProbeFocus(long now,ulong id)
    {
        if(journal==null || target==id)return;
        target=id;
        Add(now,"focus",new {selected=id!=0,actor=Who(id)});
    }

    // Sample player state at the callback. IDs can lag or lead a specific hit.
    public void AttackSample(long now,string reason,ulong receiver)
    {
        var actor=game.GetEntity(player);
        if(actor==null || actor.IsDeleted || actor.InstanceId!=player) return;
        Scan?.Entity(now,"self",actor,true);
        if(journal!=null) {
            SampleEntity(now,player,actor,"callback");
            if(receiver!=0 && receiver!=player && game.GetEntity(receiver) is {} victim)
                SampleEntity(now,receiver,victim,"callback");
        }
        var local=actor.InstanceProperties?.Properties;
        var sample=new List<IProperty>();
        foreach(var key in attackKeys)
        {
            var p=local?.GetValueOrDefault((uint)key);
            if(p==null && key is P.Action_Agent_m_didCurrentAction or P.Action_Agent_m_didCurrentParentAction
                or P.Action_Agent_m_didLastAction or P.Feat_Barbarian_Hate_Agent_m_ttCooldownTimer)
                p=actor.GetProperty((uint)key);
            if(p!=null && p.PropertyId==(uint)key) sample.Add(p);
        }
        Add(now,"attackSample",new { reason,target=Who(receiver),fields=Fields(sample) });
    }

    const uint overheadId=(uint)FX.Action_Text_Agent__DisplayOverheadCombatText;
    int starts,stops,overheadPrimary,overheadSecondary,overheadSaved,filtered;
    public object Delivery()=>new { overheadId,starts,stops,overheadPrimary,overheadSecondary,overheadSaved,filtered };

    public void Script(long now, ScriptEventArgs e, bool ended = false)
    {
        // Count SDK deliveries before actor filtering and property decoding.
        if(ended) stops++; else starts++;
        bool primary=e.FxId==overheadId, secondary=e.SecondaryFxId==overheadId;
        if(primary) overheadPrimary++;
        if(secondary) overheadSecondary++;
        if (Scan==null && e.ScriptSourceIid != player && e.ScriptTargetIid != player &&
            (target==0 || (e.ScriptSourceIid != target && e.ScriptTargetIid != target)) &&
            !primary && !secondary && e.FxId!=(uint)FX.Abilities_Barbarian_Player__HateTrigger &&
            e.SecondaryFxId!=(uint)FX.Abilities_Barbarian_Player__HateTrigger &&
            ((FX)e.FxId).ToString() is not ("OnDamage" or "OnPhysicalDamage" or "Combat_OnHit_Agent__HealSpell")) { filtered++; return; }
        if(Truncated)return;
        var fxName=((FX)e.FxId).ToString();
        var collection=e.Properties;
        IReadOnlyDictionary<uint,IProperty>? map=null;
        bool failed=false;
        try { map=collection?.Properties; } catch { failed=true; Errors++; }
        var fields=journal==null?map?.Values.ToArray():map?.Values.Take(128).ToArray();
        Scan?.Capture(now,ended?"scriptEnd":"script",fields,Events.Count);
        bool combat=primary || secondary || fxName is "OnDamage" or "OnPhysicalDamage" ||
            fxName.StartsWith("Combat_OnHit_Agent__",StringComparison.OrdinalIgnoreCase);
        var damageProbe=(combat || (journal!=null && (fxName.Contains("Damage") || fxName.Contains("Heal")))) ? DamageProbe.Inspect(collection,map,failed) : null;
        Add(now, ended ? "scriptEnd" : "script", new { source = Who(e.ScriptSourceIid), target = Who(e.ScriptTargetIid),
            sourcePresent=e.ScriptSourceIid!=0,propertiesPresent=collection!=null,
            fx = fxName, e.FxId, e.SecondaryFxId, secondaryFx = ((FX)e.SecondaryFxId).ToString(), fields = Fields(fields), damageProbe });
        if((primary || secondary) && !Truncated) overheadSaved++;
    }

    public void Dialog(long now, IEffectDialog e)
    {
        Scan?.Capture(now,"effect",e.Properties,Events.Count);
        Add(now, "effect", new { source = Who(e.EffectSource), originator = Who(e.EffectOriginator),
            spell = Ability(unchecked((uint)e.EffectSpellDid)), effectDid = Effect(e.EffectDid), e.EffectId, fields = Fields(e.Properties) });
        if(Scan!=null || journal!=null) Add(now,"effectTiming",new { e.EffectId,e.Duration,e.ApplicationTimestamp });
    }
    public void Express(long now, IEffectExpress e)
    {
        Scan?.Capture(now,"express",e.Properties,Events.Count);
        Add(now, "express", new { effectDid = Effect(e.EffectDid), e.EffectId, fields = Fields(e.Properties) });
        if(Scan!=null || journal!=null) Add(now,"expressTiming",new { e.EffectId,e.StackSize,e.Duration,e.AblativeReduction,e.AblativeResistance,e.ApplicationTimestamp });
    }
    public void Hotbar(long now, IHotbarSlot e)
    {
        Add(now,"hotbar",new { reference=Ability(e.ReferenceDid) });
        if(Scan!=null || journal!=null) Add(now,"hotbarDetail",new { e.ShortcutType,e.WeaponSet,e.MetamagicsOn,e.MetamagicsOff,e.Bar,e.Slot });
    }
}
