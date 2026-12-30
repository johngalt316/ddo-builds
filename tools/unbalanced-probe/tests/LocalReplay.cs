using DdoMeter;

namespace Unbalanced;

// Reads a saved run back, to check that recordings hold what the shared combat core expects.
internal sealed class LocalReplay(UploadSnapshot data,Func<uint,string?>? resolve=null,Func<uint,string?>? spell=null)
    : CombatReplay(data.Json,data.Parts,resolve,spell,ability=>Skills.Find(ability,"")?.Name);
