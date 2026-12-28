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
    $type=[uint][VoK.Sdk.Enums.DdoProperty]::WeenieType
    $monster=[uint][VoK.Sdk.Ddo.Enums.MajorWeenieType]::Monster
    $list=[ordered]@{}
    $empty=0
    $unreadable=0
    for($i=$Offset;$i -lt [Math]::Min($Offset+$step,$ids.Count);$i++){
        $id=$ids[$i]
        $row=$master.GetPropertyCollection($id)
        if(!$row){$unreadable++;continue}
        if($row.GetProperty($type).UInt32Value -ne $monster){continue}
        $name=$null
        foreach($key in 'Name','Name_Qualified'){
            $field=$row.GetStringInfoProperty([uint][VoK.Sdk.Enums.DdoProperty]::$key)
            if(!$field){continue}
            $name=$field.Text
            if(!$name){$name=$field.GetText($master,$null,$row)}
            if($name){break}
        }
        if([string]::IsNullOrWhiteSpace($name)){$empty++;continue}
        $list["$id"]=$name.Trim()
    }
    [IO.File]::WriteAllText("$Work\$Offset.json",([ordered]@{names=$list;empty=$empty;unreadable=$unreadable}|ConvertTo-Json -Depth 4 -Compress))
    return
}
$Work=Join-Path $PSScriptRoot ("obj\monsters-"+[guid]::NewGuid().ToString('N'))
New-Item -Type Directory -Path $Work|Out-Null
$all=[ordered]@{}
$empty=0
$unreadable=0
# A fresh SDK object cache per batch bounds the memory used during a full scan.
for($start=0;$start -lt $ids.Count;$start+=$step){
    & "$PSHOME\pwsh.exe" -NoProfile -File $PSCommandPath -Game $Game -Sdk $Sdk -Offset $start -Work $Work
    if($LASTEXITCODE){throw "Scan failed at $start"}
    $batch=Get-Content "$Work\$start.json" -Raw|ConvertFrom-Json -AsHashtable
    $empty+=$batch.empty
    $unreadable+=$batch.unreadable
    foreach($key in $batch.names.Keys){$all[$key]=$batch.names[$key]}
    "Read $([Math]::Min($start+$step,$ids.Count)) / $($ids.Count), named monsters $($all.Count)"
}
if($all['1879296729'] -ne 'Lamordia Sea Lion' -or $all['1879297825'] -ne 'Ettin Flesh Golem'){throw 'English reference names not found'}
$out=Join-Path $PSScriptRoot '../../public/data/monsters.en.json'
[IO.File]::WriteAllText($out,($all|ConvertTo-Json -Compress)+"`n")
"Definitions $($ids.Count), named $($all.Count), unnamed monsters $empty, unreadable definitions $unreadable"