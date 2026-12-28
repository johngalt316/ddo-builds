using System.Text.Json;
using System.Xml.Linq;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Properties;
using P=VoK.Sdk.Enums.DdoProperty;

namespace DdoMeter;

internal static class Equipment
{
    static T? Safe<T>(Func<T> get) { try { return get(); } catch { return default; } }
    static IProperty? Field(IEntity entity,P key)
    {
#if DH5
        foreach(var set in new[]{Safe(()=>entity.InstanceProperties),Safe(()=>entity.DetailedProperties)})
#else
        foreach(var set in new[]{Safe(()=>entity.InstanceProperties),Safe(()=>entity.DetailedProperties),Safe(()=>entity.PropertyCollection)})
#endif
        {
            var field=Safe(()=>set?.GetProperty((uint)key))
#if DH5
                ?? Safe(()=>set?.Properties?.FirstOrDefault(p=>p.PropertyId==(uint)key))
#else
                ?? Safe(()=>set?.Properties.GetValueOrDefault((uint)key))
#endif
                ;
            if(field!=null)return field;
        }
        return null;
    }
    static ulong Number(IEntity e,P key)=>Safe(()=>{
        var value=DamageProbe.Number(Field(e,key));
        return value is long n?unchecked((ulong)n):value is int i?unchecked((uint)i):Convert.ToUInt64(value);
    });
#if DEV && DH5
    internal static bool EquippedSlot(IEntity item,out uint slot)=>
        ContainerSlotValue.TryGetEquipment(unchecked((uint)Number(item,P.Container_Slot)),out slot);
    internal static bool InBackpack(IEntity item)=>
        ContainerSlotValue.TryGetBackpackIndex(unchecked((uint)Number(item,P.Container_Slot)),out _);
    internal static ulong BonusValue(IEntity item,P key)=>Number(item,key);
    // Summarize slot channels only. Never persist backpack names or entity IDs.
    internal static object Channels(IEnumerable<IEntity> entities,ulong owner){
        var live=entities.Where(e=>!e.IsDeleted && e.OwnerId==owner).ToArray();
        return new {owned=live.Length,named=live.Count(e=>!string.IsNullOrWhiteSpace(Safe(()=>e.Name))),
            equipped=live.Count(e=>Number(e,P.Inventory_IsEquipped)>0),
            slots=live.Select(e=>new {inventory=Number(e,P.Inventory_Slot),container=Number(e,P.Container_Slot),
                worn=Number(e,P.Inventory_IsEquipped)>0}).GroupBy(x=>x).Select(g=>new {g.Key,count=g.Count()}).Take(64).ToArray()};
    }
#endif
#if DH5
    internal sealed class Examinations
    {
        public event Action<ulong,IPropertyCollection>? Received;
        public Task Notify(ulong id,IPropertyCollection data){
            Received?.Invoke(id,data);
            return Task.CompletedTask;
        }
    }
    internal static async Task ReadAsync(IDdoGameDataProvider game,IEntity player,CharacterSnapshot snapshot,
        Examinations? events=null,Action<int,int>? progress=null)
#else
    internal static void Read(IDdoGameDataProvider game,IEntity player,CharacterSnapshot snapshot)
#endif
    {
        var candidates=new Dictionary<string,Dictionary<ulong,string>>();
#if DH5
        var sources=new Dictionary<ulong,IEntity>();
        var missing=new Dictionary<ulong,(string Slot,bool Mythic,bool Reaper,bool Cached)>();
#endif
        var cached=new Dictionary<string,ulong>();
        void Add(string slot,IEntity? item)
        {
            if(item==null || item.IsDeleted || (item.OwnerId is >0 && item.OwnerId!=player.InstanceId))return;
            var name=Safe(()=>item.Name?.Trim());
            if(string.IsNullOrWhiteSpace(name))return;
            if(!candidates.TryGetValue(slot,out var items))candidates[slot]=items=new();
            items[item.InstanceId]=name;
#if DH5
            sources[item.InstanceId]=item;
#endif
        }
        // These are 64-bit instance references. Never round-trip them through double.
        foreach(var (slot,key) in new[]{("Armor",P.Inventory_CachedSlot_Armor),("MainHand",P.Inventory_CachedSlot_Weapon1),
            ("OffHand",P.Inventory_CachedSlot_Weapon2),("Arrow",P.Inventory_CachedSlot_Ammo)})
        {
            var id=Number(player,key);
            if(id==0)continue;
            cached[slot]=id;
#if DH5
            IEntity? item=null;
            try {item=await game.GetEntityAsync(id);}catch { }
#else
            var item=Safe(()=>game.GetEntity(id));
#endif
            if(item?.InstanceId==id)Add(slot,item);
        }
#if DH5
        var owned=await game.GetEntitiesAsync();
        foreach(var item in owned)
#else
        foreach(var item in Safe(()=>game.GetEntities()?.ToArray()) ?? [])
#endif
        {
            if(item.IsDeleted || item.OwnerId!=player.InstanceId)continue;
            var raw=Number(item,P.Inventory_Slot);
#if DH5
            var equipped=Field(item,P.Inventory_IsEquipped);
            // DH5 packs the location and slot into a single unsigned value.
            // The inventory fields can both be absent on equipped items.
            var location=unchecked((uint)Number(item,P.Container_Slot));
            if(ContainerSlotValue.TryGetEquipment(location,out var slotIndex))raw=slotIndex;
            else {
                if(ContainerSlotValue.TryGetBackpackIndex(location,out _))continue;
                if(equipped!=null && Number(item,P.Inventory_IsEquipped)==0)continue;
                if((raw is <2 or >18) && equipped!=null)raw=location;
            }
#endif
            if(raw is <2 or >18)continue;
            var slot=(ContainerSlot)raw switch {
                ContainerSlot.Head=>"Helmet",ContainerSlot.Eyes=>"Goggles",ContainerSlot.Finger1=>"Ring1",
                ContainerSlot.Finger2=>"Ring2",ContainerSlot.Wrists=>"Bracers",ContainerSlot.Neck=>"Necklace",
                ContainerSlot.Hands=>"Gloves",ContainerSlot.Waist=>"Belt",ContainerSlot.Feet=>"Boots",
                ContainerSlot.Weapon1=>"MainHand",ContainerSlot.Weapon2 or ContainerSlot.Runearm=>"OffHand",
                ContainerSlot.Ammo=>"Arrow",var other=>other.ToString() };
            Add(slot,item);
        }
        foreach(var slot in cached.Keys.Union(candidates.Keys))
        {
            candidates.TryGetValue(slot,out var items);
            string? name=cached.TryGetValue(slot,out var id) ? items?.GetValueOrDefault(id)
                : items?.Count==1 ? items.Values.Single() : null;
            if(name!=null){
                snapshot.Gear[slot]=name;
#if DH5
                var source=sources[id!=0?id:items!.Keys.Single()];
                var definition=Safe(()=>Convert.ToUInt32(source.WeenieId));
                if(definition!=0)snapshot.GearDefinitions[slot]=definition;
                var mythic=Number(source,P.Effect_HasMythicBonus)>0;
                var reaper=Number(source,P.Effect_HasReaperBonus)>0;
                missing[source.InstanceId]=(slot,mythic,reaper,Field(source,P.Examination_Profile_m_aEffect)!=null);
                try{ReadInserts(game,source,slot,snapshot);}
                catch{snapshot.Notes.Add($"{slot}: unable to read socket details.");}
#endif
            }
            else snapshot.Notes.Add($"{slot} could not be uniquely identified.");
        }
        foreach(var (slot,key) in new[]{("MainHand",P.Combat_WeaponType_InMainHand),("Armor",P.Combat_ArmorType_Equipped)})
            if(!snapshot.Gear.ContainsKey(slot) && Field(player,key) is IEnumProperty prop &&
                Safe(()=>prop.EnumString) is {Length:>0} kind && kind!="Undef")
                snapshot.Notes.Add($"{slot} type observed: {kind}. Check exact item.");
#if DH5
        if(missing.Count>0)await CompleteEquipment(game,player.InstanceId,snapshot,missing,events,progress);
#endif
    }

#if DH5
    // The SDK returns point-in-time views. Refresh only the original worn IDs.
    static async Task CompleteEquipment(IDdoGameDataProvider game,ulong owner,CharacterSnapshot snapshot,
        Dictionary<ulong,(string Slot,bool Mythic,bool Reaper,bool Cached)> missing,Examinations? events,Action<int,int>? progress)
    {
        bool Has(string slot,string kind)=>snapshot.Inserts.TryGetValue(slot,out var rows) &&
            rows.Any(r=>r.Position==-1 && r.Name.Contains(kind,StringComparison.OrdinalIgnoreCase));
        bool Complete((string Slot,bool Mythic,bool Reaper,bool Cached) entry)=>
            (!entry.Mythic || Has(entry.Slot,"Mythic")) && (!entry.Reaper || Has(entry.Slot,"Reaper"));
        const int maxItems=16;
        var pending=new HashSet<ulong>();
        var incomplete=snapshot.IncompleteEquipment;
        // Subscribe before dispatch so an immediate reply cannot be missed.
        var replies=System.Threading.Channels.Channel.CreateBounded<(ulong Id,IPropertyCollection Data)>(32);
        void Receive(ulong id,IPropertyCollection data){
            if(missing.ContainsKey(id))replies.Writer.TryWrite((id,data));
        }
        if(events!=null)events.Received+=Receive;
        try{
        // Service the items whose bonus amounts require examination first.
        foreach(var (id,entry) in missing.OrderByDescending(pair=>pair.Value.Reaper).ThenByDescending(pair=>pair.Value.Mythic)){
            if(entry.Cached && Complete(entry))continue;
            incomplete.Add(entry.Slot);
            if(id==0 || pending.Count>=maxItems)continue;
            if(game.GetCurrentCharacterId()!=owner)break;
            // The SDK queues and throttles these requests. Never retry an ID in this snapshot.
            if(Safe(()=>game.ExamineObject(id))>0)pending.Add(id);
        }
        void Report()=>progress?.Invoke(missing.Count-incomplete.Count,missing.Count);
        Report();
        var pollMs=events==null?200:1200;
        // A cold cache left four of thirteen requests unfinished at five seconds.
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try{
            while(pending.Count>0){
                var ready=new Dictionary<ulong,IPropertyCollection>();
                if(events!=null){
                    // Also check the cache periodically if an event was missed.
                    using var wake=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                    wake.CancelAfter(pollMs);
                    try{await replies.Reader.WaitToReadAsync(wake.Token);}
                    catch(OperationCanceledException) when(!deadline.IsCancellationRequested){}
                    while(replies.Reader.TryRead(out var next))
                        if(pending.Contains(next.Id))ready[next.Id]=next.Data;
                }else{
                    await Task.Delay(pollMs,deadline.Token);
                    pollMs=Math.Min(600,pollMs+100);
                }
                if(game.GetCurrentCharacterId()!=owner)break;
                foreach(var id in ready.Count>0?ready.Keys.ToArray():pending.ToArray()){
                    var entry=missing[id];
                    try{
                        var fresh=await game.GetEntityAsync(id).WaitAsync(deadline.Token);
                        if(fresh==null)continue;
                        if(fresh.IsDeleted || fresh.InstanceId!=id || fresh.OwnerId!=owner){
                            pending.Remove(id);continue;
                        }
                        ready.TryGetValue(id,out var details);
                        if(details==null && Field(fresh,P.Examination_Profile_m_aEffect)==null)continue;
                        ReadInserts(game,fresh,entry.Slot,snapshot,true,details);
                        if(Complete(entry)){
                            incomplete.Remove(entry.Slot);
                            Report();
                            pending.Remove(id);
                        }
                    }catch(OperationCanceledException) when(deadline.IsCancellationRequested){throw;}
                    catch{pending.Remove(id);}
                }
            }
        }catch(OperationCanceledException) when(deadline.IsCancellationRequested){ }
        }finally{
            if(events!=null)events.Received-=Receive;
            replies.Writer.TryComplete();
        }
        if(incomplete.Count>0)snapshot.Notes.Add("Examination incomplete. Check sockets and bonuses on "+string.Join(", ",incomplete)+".");
        foreach(var entry in missing.Values){
            if(entry.Mythic && !Has(entry.Slot,"Mythic"))snapshot.Notes.Add($"{entry.Slot}: Mythic bonus detected. Value unavailable.");
            if(entry.Reaper && !Has(entry.Slot,"Reaper"))snapshot.Notes.Add($"{entry.Slot}: Reaper bonus detected. Effect unavailable.");
        }
    }
    static void ReadInserts(IDdoGameDataProvider game,IEntity item,string slot,CharacterSnapshot snapshot,bool refresh=false,IPropertyCollection? details=null)
    {
        List<(int Position,string Name,uint Did,int? SlotId)> found=[];
        void Lookup(IProperty? property,int position,int? slotId=null){
            if(property==null)return;
            if(property is IArrayProperty array){
                var code=array.Properties.FirstOrDefault(p=>p.PropertyId==(uint)P.Augment_SlotID);
                if(code!=null)slotId=Safe(()=>Convert.ToInt32(DamageProbe.Number(code)));
                foreach(var child in array.Properties)
                    if(child is IArrayProperty || child.PropertyId==(uint)(position==-1?P.Examination_Profile_m_didEffect:P.Augment_DataID))Lookup(child,position,slotId);
                return;
            }
            var did=Safe(()=>Convert.ToUInt32(DamageProbe.Number(property)));
            if(did==0)return;
            var pm=game.PropertyMaster;
            var row=Safe(()=>pm.GetPropertyCollection(did));
            var name=Safe(()=>row?.GetProperty((uint)(position==-1?P.Effect_Name:P.Name)) switch {
                IStringInfoProperty info=>info.GetText(pm,null,row)??info.Text,
                IStringProperty text=>text.StringValue,_=>null});
            if(position==-1 && name?.Contains("Reaper",StringComparison.OrdinalIgnoreCase)!=true
                && name?.Contains("Mythic",StringComparison.OrdinalIgnoreCase)!=true)return;
            found.Add((position,name??"",did,slotId));
            if(string.IsNullOrWhiteSpace(name))snapshot.Notes.Add($"{slot}: unresolved socket definition {did}.");
        }
        IProperty? Detail(P key)=>Safe(()=>details?.GetProperty((uint)key)) ??
            Safe(()=>details?.Properties?.FirstOrDefault(p=>p.PropertyId==(uint)key)) ?? Field(item,key);
        for(int i=1;i<=10;i++)
            if(Enum.TryParse<P>("Slotted_Filigree_"+i,out var key))Lookup(Detail(key),i);
        Lookup(Detail(P.SentientJewelDID),-2);
        Lookup(Detail(P.Augment_Array),0);
        Lookup(Detail(P.Examination_Profile_m_aEffect),-1);
        if(refresh && snapshot.Inserts.TryGetValue(slot,out var original)){
            // Keep previously observed sockets if the refreshed view is partial.
            foreach(var row in original)
                if(!found.Any(r=>r.Position==row.Position && r.SlotId==row.SlotId && r.Did==row.Did))
                    found.Add(row);
        }
        if(found.Count>0)snapshot.Inserts[slot]=found;
    }
#endif
    // Resolve base properties from the same by-slot records as the website.
    // A name alone cannot establish custom upgrades, filigrees or inserted augments.
    internal static XElement Export(string slot,string name,List<string> notes)
    {
        var entry=new XElement(slot,new XElement("Name",name));
        string shard=slot switch {"MainHand"=>"Weapon1","OffHand"=>"Weapon2","Ring1" or "Ring2"=>"Ring",_=>slot};
        using var source=typeof(Equipment).Assembly.GetManifestResourceStream($"Gear.{shard}.json");
        using var doc=source==null?null:JsonDocument.Parse(source);
        var matches=doc?.RootElement.EnumerateArray().Where(x=>string.Equals(x.GetProperty("name").GetString(),name,
            StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(matches is not {Length:1})
        {
            notes.Add($"{slot}: {name} has no unique catalog match. Only its name is included.");
            return entry;
        }
        var item=matches[0];
        // Keep the original item name for site-side patches.
        static void Copy(JsonElement from,XElement to,string field,string? tag=null)
        {
            if(from.TryGetProperty(field,out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                to.Add(new XElement(tag??char.ToUpperInvariant(field[0])+field[1..],value.ToString()));
        }
        foreach(var key in new[]{"icon","description","dropLocation","minLevel","weapon","attackModifier","damageModifier",
            "weaponDamage","criticalMultiplier","criticalThreatRange","material"})Copy(item,entry,key);
        if(item.TryGetProperty("armor",out var armor) && armor.ValueKind==JsonValueKind.Object)
        {
            Copy(armor,entry,"type","Armor"); Copy(armor,entry,"ac","ArmorBonus");
            Copy(armor,entry,"mdb","MaximumDexterityBonus"); Copy(armor,entry,"acp","ArmorCheckPenalty");
            Copy(armor,entry,"asf","ArcaneSpellFailure");
        }
        if(item.TryGetProperty("baseDice",out var dice))
        {
            var node=new XElement("BaseDice");
            foreach(var key in new[]{"number","sides","bonus"})Copy(dice,node,key);
            entry.Add(node);
        }
        if(item.TryGetProperty("buffs",out var buffs))foreach(var buff in buffs.EnumerateArray())
        {
            var node=new XElement("Buff");
            foreach(var key in new[]{"type","value1","value2","bonusType","item"})Copy(buff,node,key);
            Copy(buff,node,"description","Description1");
            entry.Add(node);
        }
        if(item.TryGetProperty("augmentSlots",out var sockets))foreach(var socket in sockets.EnumerateArray())
            entry.Add(new XElement("ItemAugment",new XElement("Type",socket.GetProperty("type").GetString())));
        return entry;
    }
}