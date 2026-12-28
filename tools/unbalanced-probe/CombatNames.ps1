# PowerShell 7.6+ and an installed English client. No live character or probe input.
param([string]$Game='C:\Program Files (x86)\StandingStoneGames\Dungeons & Dragons Online',
      [string]$Sdk="$PSScriptRoot\tests\bin\Release\net10.0-windows\VoK.Sdk.dll",
      [int]$Offset=-1,[string]$Work)
$ErrorActionPreference='Stop'
if(!(Test-Path "$Game\client_local_English.dat")){throw 'English game data missing'}
[Reflection.Assembly]::LoadFrom($Sdk)|Out-Null
$dat=[VoK.Sdk.Dat.DatFactory]::LoadDatFile("$Game\client_gamelogic.dat")
$ids=$dat.FilterFileIdMasks(0x70000000)
$ids.Sort()
$step=6500
if($Offset -ge 0){
    $master=[VoK.Sdk.Properties.PropertyMasterFactory]::GetPropertyMaster([VoK.Sdk.GameId]::DDO,$Game)
    $keys=@{abilities='Action_Action_m_siName';areas='Area_Name';quests='Quest_Name'}
    $names=[ordered]@{abilities=[ordered]@{};areas=[ordered]@{};quests=[ordered]@{}}
    for($i=$Offset;$i -lt [Math]::Min($Offset+$step,$ids.Count);$i++){
        $id=$ids[$i]
        $row=$master.GetPropertyCollection($id)
        foreach($group in $keys.Keys){
            $prop=$keys[$group]
            $field=$row.GetStringInfoProperty([uint][VoK.Sdk.Enums.DdoProperty]::$prop)
            if(!$field){continue}
            $name=$field.Text
            if(!$name){$name=$field.GetText($master,$null,$row)}
            if($name -and $name.Trim()){$names[$group]["$id"]=$name.Trim()}
        }
    }
    [IO.File]::WriteAllText("$Work\$Offset.json",($names|ConvertTo-Json -Depth 4 -Compress))
    return
}
$Work=Join-Path $PSScriptRoot ("obj\combat-"+[guid]::NewGuid().ToString('N'))
New-Item -Type Directory -Path $Work|Out-Null
$all=[ordered]@{abilities=[ordered]@{};areas=[ordered]@{};quests=[ordered]@{}}
for($start=0;$start -lt $ids.Count;$start+=$step){
    & "$PSHOME\pwsh.exe" -NoProfile -File $PSCommandPath -Game $Game -Sdk $Sdk -Offset $start -Work $Work
    if($LASTEXITCODE){throw "Scan failed at $start"}
    $batch=Get-Content "$Work\$start.json" -Raw|ConvertFrom-Json -AsHashtable
    foreach($group in $all.Keys){
        foreach($id in $batch[$group].Keys){$all[$group][$id]=$batch[$group][$id]}
    }
    "$start · $($all.abilities.Count) abilities · $($all.quests.Count) quests · $($all.areas.Count) areas"
}
if($all.quests['1879295685'] -ne 'Cold Snap' -or $all.abilities['1879048376'] -ne 'Whirlwind Attack'){throw 'English reference names missing'}
$out=Join-Path $PSScriptRoot '../../public/data/combat-names.en.json'
$all.targets=(Get-Content $out -Raw|ConvertFrom-Json -AsHashtable).targets
[IO.File]::WriteAllText($out,($all|ConvertTo-Json -Depth 4 -Compress)+"`n")
