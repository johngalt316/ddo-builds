# PowerShell 7 on .NET 10. Only explicitly listed definition IDs are resolved.
param([string]$Game="C:\Program Files (x86)\StandingStoneGames\Dungeons & Dragons Online",
      [string]$Sdk="$PSScriptRoot\tests\bin\Release\net10.0-windows\VoK.Sdk.dll",
      [uint[]]$Targets=@(),[uint[]]$Quests=@(),[uint[]]$Areas=@(),[uint[]]$Abilities=@())
$ErrorActionPreference='Stop'
[Reflection.Assembly]::LoadFrom($Sdk)|Out-Null
$master=[VoK.Sdk.Properties.PropertyMasterFactory]::GetPropertyMaster([VoK.Sdk.GameId]::DDO,$Game)
$out=Join-Path $PSScriptRoot '../../public/data/combat-names.en.json'
$names=if(Test-Path $out){Get-Content $out -Raw|ConvertFrom-Json -AsHashtable}else{[ordered]@{}}
function Resolve-Definitions($category,$property,$extraIds){
    $list=[ordered]@{}
    $ids=@($extraIds)+@($names[$category].Keys)
    foreach($id in ($ids|Where-Object {$_}|ForEach-Object {[uint]$_}|Sort-Object -Unique)){
        $collection=$master.GetPropertyCollection($id)
        $name=$collection.GetStringInfoProperty([uint][VoK.Sdk.Enums.DdoProperty]::$property).Text
        if(!$name){throw "Unresolved definition $id"}
        $list["$id"]=$name
    }
    $names[$category]=$list
}
Resolve-Definitions targets Name $Targets
Resolve-Definitions quests Quest_Name $Quests
Resolve-Definitions areas Area_Name $Areas
Resolve-Definitions abilities Action_Action_m_siName $Abilities
[IO.File]::WriteAllText($out,($names|ConvertTo-Json -Depth 4)+"`n")
