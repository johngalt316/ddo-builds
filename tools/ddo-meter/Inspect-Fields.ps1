param(
    [string]$Path,
    [string]$Match = '.',
    [int]$FromMs = 0,
    [int]$ToMs = 30000,
    [switch]$ChangesOnly,
    [switch]$Timeline
)
$ErrorActionPreference='Stop'
if (!$Path) {
    $Path=(Get-ChildItem "$env:USERPROFILE\AppData\Local\DdoMeter" -File -Filter 'trace-*.json' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
$report=Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
$scan=$report.fieldScan
if (!$scan) { throw 'Select Settings > All fields 30s to record a discovery trace.' }
Write-Verbose "Samples $($scan.samples), rows $($scan.rows.Count), errors $($scan.errors), clipped $($scan.clipped)"
if ($report.truncated -or $scan.limited -or $scan.clipped -or $report.errors -or $scan.errors) {
    Write-Warning "Incomplete capture. Event limit $($report.truncated), field limit $($scan.limited), clipped $($scan.clipped), errors $($report.errors + $scan.errors)."
}
$groups=@{}
foreach ($row in $scan.rows) {
    if ($row.ms -lt $FromMs -or $row.ms -gt $ToMs -or
        ($ChangesOnly -and $row.change -eq 'baseline') -or
        ($row.field -notmatch $Match -and $row.path -notmatch $Match)) { continue }
    if ($Timeline) {
        $fx=if ($null -ne $row.eventIndex) { $report.events[$row.eventIndex].data.fx }
        [pscustomobject]@{ms=$row.ms;scope=$row.scope;fx=$fx;field=$row.field;path=$row.path;type=$row.type;change=$row.change;value=$row.value}
        continue
    }
    $key="$($row.scope)/$($row.field)"
    if (!$groups.ContainsKey($key)) {
        $groups[$key]=[pscustomobject]@{scope=$row.scope;field=$row.field;observations=0;firstMs=$row.ms;lastMs=$row.ms;first=$row.value;last=$row.value}
    }
    $g=$groups[$key]
    $g.observations++
    $g.lastMs=$row.ms
    $g.last=$row.value
}
if (!$Timeline) { $groups.Values | Sort-Object observations -Descending }
