param([string] $Path)
$ErrorActionPreference = 'Stop'
if (!$Path) {
    $Path = (Get-ChildItem -LiteralPath "$env:USERPROFILE\AppData\Local\DdoMeter" -File -Filter 'trace-*.json' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (!$Path) { throw 'Save JSON in DdoMeter first.' }
$report = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
if ($report.schema -ne 'ddobuilds.target.v1' -or !$report.events) {
    throw 'Expected an event trace. Click Trace 30s before saving.'
}
"Source $Path"
if ($report.meterVersion) { "Meter version $($report.meterVersion)" }
else { "Legacy capture without meter version" }
"Truncated = $($report.truncated), field errors = $($report.errors)"
if ($report.scriptDelivery) { $report.scriptDelivery | Format-List }
$report.events | Group-Object kind | Select-Object Name,Count | Format-Table
'Encounter history (may include activity outside the trace)'
$report.fights | Format-Table seconds,hpLoss,decreases,dps
'Observed loss in this trace only'
$prior = $null
$total = 0
$rawTotal = 0
$electricAt = $null
foreach ($event in $report.events) {
    if ($event.kind -eq 'script' -and $event.data.target -eq 'target' -and $event.data.fx -eq 'Combat_OnHit_Agent__ElectricSpell') {
        $electricAt=$event.ms
    }
    if ($event.kind -eq 'baseline') { $electricAt=$null }
    if ($event.kind -notin 'baseline','hp') { continue }
    $hp = $event.data.hp
    if ($event.kind -eq 'hp' -and $null -ne $hp -and $prior -gt 0 -and $hp -lt $prior) {
        $loss = $prior - [Math]::Max(0,[int]$hp)
        $total += $loss
        $rawTotal += [long]$prior-$hp
        "$($event.ms) ms    $prior -> $hp    -$loss HP effective, $([long]$prior-$hp) raw"
        if ($null -ne $electricAt -and ($event.ms-$electricAt) -in (0..450)) {
            "    ElectricSpell FX on target $($event.ms-$electricAt) ms earlier. Elemental amount unverified."
        }
        $electricAt=$null
    }
    $prior = $hp
}
"Primary target loss = $total HP, raw decrease = $rawTotal HP"
if ($report.instances) { $report.instances[0].hpGains | Format-List }
if ($report.multiTargetWindow) { $report.multiTargetWindow | Format-List }
'Cast candidates from the isolated caster test. HP changes are observations, attribution is inferred.'
$cast = $null
$healAt = $null
$signals = @()
$castRows = foreach ($e in $report.events) {
    $d = $e.data
    if ($e.kind -in 'focus','baseline') { $cast = $null }
    if ($e.kind -eq 'script') {
        if ($d.source -eq 'self' -and $d.target -eq 'self' -and $d.fx -like 'Spell_*_Agent__EffectMonitor') {
            $cast = $e
            $signals = @()
            $healAt = $null
        }
        if ($d.target -eq 'self' -and $d.fx -eq 'Combat_OnHit_Agent__HealSpell') { $healAt = $e.ms }
        if ($cast -and $d.target -eq 'target') {
            switch ($d.fx) {
                'Combat_OnHit_Agent__ColdSpell' { $signals += 'ColdSpell' }
                'Death_Agent__FatalityCold' { $signals += 'FatalityCold' }
                'OnPhysicalDamage' { $signals += 'Physical' }
            }
        }
    }
    if ($e.kind -eq 'hpGain' -and $d.recipient -eq 'self' -and $null -ne $healAt -and ($e.ms-$healAt) -in (0..450)) {
        [pscustomobject]@{ ms=$healAt; candidate='Self heal'; evidence='HealSpell'; effective="+$($d.amount)"; raw=$null; delayMs=$e.ms-$healAt }
        $healAt = $null
    }
    if ($e.kind -ne 'hp' -or !$cast -or $d.effectiveLoss -le 0 -or $e.ms-$cast.ms -gt 1800) { continue }
    $name = switch ($cast.data.fx) {
        'Spell_Moonlance_Agent__EffectMonitor' { if ($signals -contains 'FatalityCold' -or $signals -contains 'ColdSpell') { 'Moonlance' } }
        'Spell_Quench_Agent__EffectMonitor' { if ($signals -contains 'ColdSpell' -and $signals -contains 'Physical') { 'Ice Flowers (Quench FX)' } }
    }
    if ($name) {
        [pscustomobject]@{ ms=$cast.ms; candidate=$name; evidence=($signals | Select-Object -Unique) -join ', '; effective="-$($d.effectiveLoss)"; raw=$d.rawDecrease; delayMs=$e.ms-$cast.ms }
    }
    $cast = $null
}
$castRows | Format-Table -Wrap
if ($report.abilities) {
    'Static definitions only. These describe potential effects, not measured damage.'
    $report.abilities.PSObject.Properties | ForEach-Object {
        $id = $_.Name
        $entries = @($report.definitionFields.$id | Where-Object { $null -ne $_.value })
        [pscustomobject]@{
            definition = ('0x{0:X8}' -f [uint32]$id)
            name = $_.Value
            metadata = ($entries | ForEach-Object { "$($_.field)=$($_.value)" }) -join ', '
        }
    } | Format-Table -Wrap
}

function Expand-CombatField($Fields) {
    foreach ($item in $Fields) {
        if ($item.value -is [array]) { Expand-CombatField $item.value }
        else { $item }
    }
}

$rows = foreach ($event in $report.events) {
    $data = $event.data
    $fields = @(Expand-CombatField $data.fields)
    $names = @($fields | Where-Object { $null -ne $_.value } | ForEach-Object { $_.field })
    $hasType = @($names -match '^(DamageFlags|Magic_Damage_Type)$').Count -gt 0
    $hasAction = @($fields | Where-Object { $_.field -match 'SpellDID$|Effect_ActionDID|didAction$|didChoiceSpell$|FeatElement_FeatDID' -and $_.value -gt 0 }).Count -gt 0
    $hasAmount = @($fields | Where-Object { $_.field -eq 'DamageValue' -and $_.value -gt 0 }).Count -gt 0
    # Don't combine damage, type and action from unrelated nested property groups.
    $sameGroup = $false
    $pending = [Collections.Queue]::new()
    if ($data.fields) { $pending.Enqueue($data.fields) }
    while ($pending.Count) {
        $group = $pending.Dequeue()
        $amount = $type = $action = $false
        foreach ($entry in $group) {
            if ($entry.value -is [array]) { $pending.Enqueue($entry.value); continue }
            if ($null -eq $entry.value -or $entry.value -is [pscustomobject]) { continue }
            if ($entry.field -eq 'DamageValue' -and $entry.value -gt 0) { $amount = $true }
            if ($entry.field -match '^(DamageFlags|Magic_Damage_Type)$' -and $entry.value -gt 0) { $type = $true }
            if ($entry.field -match 'SpellDID$|Effect_ActionDID|didAction$|didChoiceSpell$|FeatElement_FeatDID' -and $entry.value -gt 0) { $action = $true }
        }
        if ($amount -and $type -and $action) { $sameGroup = $true; break }
    }
    [pscustomobject]@{
        ms = $event.ms
        kind = $event.kind
        source = $data.source
        target = $data.target
        fx = $data.fx
        hp = $data.hp
        damageValue = ($fields | Where-Object field -eq DamageValue).value
        types = ($names -match 'DamageFlags|Magic_Damage_Type|vfxDamageType') -join ','
        spell = ($names -match 'SpellDID|didAction') -join ','
        properties = $fields.field -join ','
        amountPresent = $hasAmount
        typePresent = $hasType
        actionPresent = $hasAction
        candidate = $sameGroup
    }
}
$samples = foreach ($event in $report.events) {
    if ($event.kind -notin 'attackSample','modifierCandidate') { continue }
    $d=$event.data
    $state=@{}
    foreach ($p in $d.fields) { if ($p.field) { $state[$p.field]=$p.value } }
    $actions=foreach ($k in 'CurrentAction','CurrentParentAction','LastAction') {
        $id=$state["Action_Agent_m_did$k"]
        if ($id) { "$k=$id $($report.abilities.([string]$id))" }
    }
    [pscustomobject]@{
        ms=$event.ms
        signal=if ($d.modifier) { "Possible $($d.modifier)" } else { $d.reason }
        target=$d.target
        attack=$state.Combat_Player_m_nAttackID
        counter=$state.Combat_Player_m_nAttackCounter
        hateTimer=$state.Feat_Barbarian_Hate_Agent_m_ttCooldownTimer
        actions=$actions -join ', '
    }
}
if ($samples) {
    'Attack state sampled during callbacks. A sampled ID can lag a swing.'
    $samples | Format-Table -Wrap
}
$hits = @($rows | Where-Object { $_.kind -eq 'script' -and $_.target -eq 'target' -and $_.fx -like 'Combat_OnHit_Agent__*' })
'Event timeline. Hotbar references are requests, not proof that a skill hit.'
$lastHp = $null
$timeline = foreach ($entry in $report.events) {
    $d = $entry.data
    $ref = $null
    $description = switch ($entry.kind) {
        'meleeModifier' { "$($d.modifier) swing on $($d.target) (parent $($d.parent))" }
        'modifierCandidate' { "Possible $($d.modifier) modifier on $($d.target)" }
        'hotbar' { $ref = $d.reference; 'hotbar request' }
        'effect' { $ref = $d.effectDid; 'effect dialog' }
        'express' { $ref = $d.effectDid; 'effect applied' }
        'absorption' { "absorbed $($d.DamageAmount)" }
        'entityState' {
            $changes = @($d.fields | Where-Object { $null -ne $_.value } | ForEach-Object { "$($_.field)=$($_.value)" })
            if ($changes.Count) { "$($d.actor) $($changes -join ', ')" }
        }
        'script' {
            if ($d.target -eq 'target' -or $d.secondaryFx -match 'DisplayOverheadCombatText' -or $d.fx -match 'HateTrigger|Damage_Feedback|DisplayOverheadCombatText|HealSpell|^On(Physical)?Damage$|^Spell_.*EffectMonitor$') {
                "$($d.source) -> $($d.target) $($d.fx) $($d.secondaryFx)"
            }
        }
        'baseline' { $lastHp=$d.hp }
        'hp' { if ($lastHp -ne $d.hp) { "HP $($d.hp)" }; $lastHp=$d.hp }
        'hpGain' {
            if ($d.max) { "$($d.recipient) +$($d.amount) HP ($($d.before) -> $($d.hp)/$($d.max), reached cap = $($d.reachedCap))" }
            else { "$($d.recipient) +$($d.amount) HP" }
        }
        'aboveCap' { "$($d.recipient) above cap $($d.hp)/$($d.max), cause unknown" }
        'otherHp' { "$($d.target) HP $($d.hp) (-$($d.decrease))" }
    }
    if ($description) {
        $resolved = if ($ref) { $report.abilities.([string]$ref) }
        [pscustomobject]@{ ms=$entry.ms; signal=$description; definition=$ref; name=$resolved }
    }
}
$timeline | Select-Object -First 80 | Format-Table -Wrap
'Target on-hit signals only. Excludes state samples, visual types and hotbar intent.'
[pscustomobject]@{
    signals = $hits.Count
    withAmount = @($hits | Where-Object amountPresent).Count
    withDamageType = @($hits | Where-Object typePresent).Count
    withAction = @($hits | Where-Object actionPresent).Count
    allThree = @($hits | Where-Object candidate).Count
} | Format-Table
$rows | Group-Object fx,properties | Sort-Object Count -Descending |
    Select-Object -First 30 Count,Name | Format-Table -Wrap
$rows | Where-Object { $_.kind -eq 'hpGain' -or $null -ne $_.damageValue -or $_.spell -or $_.types } |
    Select-Object -First 60 ms,kind,source,target,hp,damageValue,types,spell,fx | Format-Table -Wrap
'DamageValue is a candidate field only. Verify against combat messages before counting hits.'
