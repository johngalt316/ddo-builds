namespace Unbalanced;

// Sources supply monotonic milliseconds and opaque target IDs. They filter out
// other actors before sending damage. Target scales may arrive after the hit.
internal interface ICombatSink
{
    void Target(ulong id,Enemy enemy);
    void Action(long time,string name,uint did,bool spell=false,bool healing=false,ulong intended=0,uint elements=0,uint variant=0,string? style=null);
    void ConfirmPunch(long time,ulong target);
    void Damage(Pending hit);
    void Death(ulong id,long now);
    void Flush(long now,bool finish=false);
}

internal static class DamageKinds
{
    // Each position is one bit of the existing 32-bit trace field. The
    // integration test checks this vocabulary against the installed SDK.
    internal static readonly string[] Names=[
        "Slash","Pierce","Bludgeon","Acid","Sonic","Fire","Electric","Cold",
        "Good","Evil","Lawful","Chaotic","Silver","Adamantine","Mithril","ColdIron",
        "Poison","Epic","Magic","Force","Suffocation","Light","Positive","Negative",
        "Repair","Bane","Strength","Constitution","Dexterity","Intelligence","Wisdom","Charisma"
    ];
    // SDK damage types above the 32-bit trace field, starting at bit 32.
    internal static readonly string[] Extra=["SpellPoint","PositiveSpellPoint","Unknown","Byeshk","Ki","PositiveKi","Crystal","Rust"];
    // Spell point and Ki changes are not hit point damage.
    internal const ulong Resources=0x3300000000,Rust=1UL<<39;
    // Bits that say what kind of damage it is, without materials or Magic.
    internal const uint Physical=7,Elements=0x03F90FFF;
    internal static string Element(ulong type)=>Describe(type&(Elements|Rust));
    internal static string Describe(ulong type)=>type==0?"Unknown":string.Join(" + ",Enumerable.Range(0,64)
        .Where(i=>(type&(1UL<<i))!=0).Select(i=>i<32?Names[i]:i<40?Extra[i-32]:"Type "+(i+1)));
}
