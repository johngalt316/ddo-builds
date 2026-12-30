[CmdletBinding()]
param([switch]$Dev,[switch]$StageDownload,[string]$Registration="$env:LOCALAPPDATA\DdoMeter\Registration")
$ErrorActionPreference="Stop"
if($Dev -and $StageDownload){throw "Development plugins cannot be staged for distribution."}
$build=if($Dev){"bin\DEV\Release"}else{"bin\Release"}
$source=Join-Path $PSScriptRoot "$build\net10.0-windows"
$metadata=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$source\Unbalanced.dll"))
foreach($symbol in 'ProbeJournal','DrawProbe','CheckClock','OnEffectAblativeUse'){
    if($metadata.Contains($symbol) -ne $Dev.IsPresent){throw "Unexpected plugin flavor at $symbol. Rebuild before signing."}
}
foreach($symbol in 'MeterView','PlayRecording','DrawTimeline','DrawRows'){
    if($metadata.Contains($symbol)){throw "The published plugin must not contain the damage meter: $symbol"}
}
$version=[Reflection.AssemblyName]::GetAssemblyName("$source\Unbalanced.dll").Version.ToString()
$dir=Join-Path $PSScriptRoot ("bundle\"+[guid]::NewGuid()+"\Unbalanced")
$ent=Get-Content "$Registration\Unbalanced.entitlement" -Raw | ConvertFrom-Json
if($ent.pluginName -cne 'Unbalanced' -or $ent.authorName -cne 'Kemton' -or $ent.tier -ne 'community' -or
   $ent.pluginId -ne '268b61d9-e40d-43cb-b434-738bf7df2b58'){throw "Unexpected entitlement"}
$rsa=[Security.Cryptography.RSA]::Create()
$rsa.ImportFromPem([IO.File]::ReadAllText("$Registration\public.pem"))
function Get-AuthorFingerprint($key){
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($key.ExportSubjectPublicKeyInfo()))
}
if((Get-AuthorFingerprint $rsa) -ne $ent.authorKeyFingerprint){throw "Public key mismatch"}
$cert=Get-ChildItem Cert:\CurrentUser\My | Where-Object {
    $_.HasPrivateKey -and $_.Subject -eq 'CN=DDOBuilds Plugin Author' -and
    (Get-AuthorFingerprint ([Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($_))) -eq $ent.authorKeyFingerprint
} | Select-Object -First 1
if(!$cert){throw "Matching author certificate unavailable"}
New-Item -ItemType Directory -Path $dir |Out-Null
foreach($ext in 'dll','deps.json'){Copy-Item -LiteralPath "$source\Unbalanced.$ext" -Destination $dir}
# The map builder runs outside the game. It loads the SDK from Dungeon Helper's own folder.
$maps=Join-Path $PSScriptRoot "../unbalanced-maps/bin/Release/net10.0"
foreach($ext in 'exe','dll','deps.json','runtimeconfig.json'){Copy-Item -LiteralPath "$maps/UnbalancedMaps.$ext" -Destination $dir}
foreach($ext in 'entitlement','entitlement.sig'){Copy-Item -LiteralPath "$Registration\Unbalanced.$ext" -Destination $dir}
Copy-Item -LiteralPath "$Registration\public.pem" -Destination "$dir\Unbalanced.pem"
Copy-Item -LiteralPath "$PSScriptRoot\TERMS.txt" -Destination $dir
$tool=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" |Sort-Object FullName -Descending|Select-Object -First 1
foreach($name in 'UnbalancedMaps.exe','UnbalancedMaps.dll','Unbalanced.dll'){
    & $tool.FullName sign /fd SHA256 /s My /sha1 $cert.Thumbprint "$dir\$name"
    if($LASTEXITCODE){throw "Signing failed: $name"}
    $sig=Get-AuthenticodeSignature "$dir\$name"
    if($sig.SignerCertificate.Thumbprint -ne $cert.Thumbprint -or $sig.Status -eq 'HashMismatch'){throw "Unexpected signer or hash mismatch: $name"}
}
"Authenticode: $($sig.Status) ($($sig.SignerCertificate.Subject))"
$entries=@(Get-ChildItem -LiteralPath $dir -File |Sort-Object Name|ForEach-Object {
    [ordered]@{path=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
})
$manifest=[ordered]@{formatVersion=1;pluginName="Unbalanced";entries=$entries}|ConvertTo-Json -Depth 5 -Compress
$bytes=[Text.Encoding]::UTF8.GetBytes($manifest)
$key=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
$hash=[Security.Cryptography.HashAlgorithmName]::SHA256
$pad=[Security.Cryptography.RSASignaturePadding]::Pkcs1
try{$signature=$key.SignData($bytes,$hash,$pad)}finally{$key.Dispose()}
if(!$rsa.VerifyData($bytes,$signature,$hash,$pad)){throw "Manifest failed verification"}
$rsa.Dispose()
[IO.File]::WriteAllBytes("$dir\Unbalanced.manifest",$bytes)
[IO.File]::WriteAllBytes("$dir\Unbalanced.manifest.sig",$signature)
$flavor=if($Dev){"DEV_"}else{""}
$archive=Join-Path $PSScriptRoot "Unbalanced_$flavor$version.zip"
Compress-Archive -LiteralPath $dir -DestinationPath $archive -Force
"Bundle: $dir"
"Archive: $archive"
if($StageDownload){
    $file=Split-Path -Leaf $archive
    $sha=(Get-FileHash -Algorithm SHA256 -LiteralPath $archive).Hash.ToLowerInvariant()
    $out=Join-Path $PSScriptRoot "../../public/downloads/unbalanced"
    New-Item -ItemType Directory -Force -Path $out|Out-Null
    $dest=Join-Path $out $file
    if((Test-Path -LiteralPath $dest) -and (Get-FileHash -LiteralPath $dest).Hash -ne $sha){throw "Pick a new version before changing a staged download."}
    Copy-Item -LiteralPath $archive -Destination $dest
    [IO.File]::WriteAllText("$dest.sha256","$sha  $file"+[Environment]::NewLine)
    [IO.File]::WriteAllText("$out\latest.json",([ordered]@{
        version=$version;url="/downloads/unbalanced/$file";bytes=(Get-Item $dest).Length;sha256=$sha
    }|ConvertTo-Json))
    "Staged for next website build: $dest"
}
