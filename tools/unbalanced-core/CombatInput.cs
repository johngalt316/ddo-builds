namespace Unbalanced;

// Sources supply monotonic milliseconds and opaque target IDs. They filter out
// other actors before sending damage. Target scales may arrive after the hit.
internal interface ICombatSink
{
    void Target(ulong id,Enemy enemy);
    void Action(long time,string name,uint did,bool spell=false,bool healing=false,ulong intended=0);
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
}
