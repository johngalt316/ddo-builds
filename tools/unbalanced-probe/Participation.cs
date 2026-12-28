using VoK.Sdk.Ddo;
using VoK.Sdk.Events;
using P=VoK.Sdk.Enums.DdoProperty;

namespace Unbalanced;

// Keep a single classification. No roster, player names or other players' hits
// are copied into the recording. A confirmed party can never revert to solo.
internal sealed class Participation
{
    public string Value {get;private set;}="unknown";
    public void Observe(ulong self,uint instance,IReadOnlyList<IPartyMember>? roster,ulong contributor=0){
        if(Value=="party" || self==0 || roster==null)return;
        bool uncertain=false;
        foreach(var member in roster){
            if(member.Id==self)continue;
            if(member.Id==0){uncertain=true;continue;}
            if(member.Id==contributor){Value="party";return;}
            var other=member.Location?.InstanceId??0;
            if(instance==0 || other==0){uncertain=true;continue;}
            if(other==instance){Value="party";return;}
        }
        Value=uncertain?"unknown":"solo";
    }
}

public sealed partial class Plugin
{
    long partyCheck;
    void CheckParty(ScriptEventArgs? hit=null){
        if(game==null || zone.IsExplorer || zone.QuestId==0 || timer.Waiting || timer.Loading ||
            run.Saved || run.End!=null || run.Group.Value=="party")return;
        if(hit==null && Now<partyCheck)return;
        try{
            ulong source=0;
            if(hit!=null){
                source=Id(hit.Properties,P.Damage_Originator);
                if(source==0)source=hit.ScriptSourceIid;
                if(source==0 || source==self || hit.ScriptTargetIid==self)return;
            }
            var party=game.Party;
            if(party==null)return;
            if(party.Type==PartyType.None && hit!=null)return;
            var roster=party.Type==PartyType.None?Array.Empty<IPartyMember>():party.GetMembers();
            if(roster==null || (roster.Count==0 && party.Type!=PartyType.None))return;
            run.Group.Observe(self,me?.Location?.InstanceId??0,roster,source);
            partyCheck=Now+500;
        }catch{ /* Missing roster data is not evidence of solo play. */ }
    }
}
