$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet build DdoMeter.csproj -c Release
    if ($LASTEXITCODE) { throw 'Build failed' }
    dotnet run --project tests -c Release
    if ($LASTEXITCODE) { throw 'Tests failed' }
    $version = ([xml](Get-Content DdoMeter.csproj -Raw)).Project.PropertyGroup.Version
    $stage = "obj/bundle-$([guid]::NewGuid())/plugins"
    $folder = "$stage/DdoMeter"
    New-Item -ItemType Directory -Path $folder,dist -Force | Out-Null
    foreach ($file in 'DdoMeter.dll','DdoMeter.deps.json') {
        Copy-Item -LiteralPath "bin/Release/net8.0-windows/$file" -Destination $folder
    }
    Compress-Archive -LiteralPath $stage -DestinationPath "dist/Unbalanced_$version.zip" -Force
    Get-FileHash "dist/Unbalanced_$version.zip"
    dotnet build DdoMeter.csproj -c Staging
    if ($LASTEXITCODE) { throw 'Dev staging build failed' }
    foreach ($file in 'DdoMeter.dll','DdoMeter.deps.json') {
        Copy-Item -LiteralPath "bin/Staging/net8.0-windows/$file" -Destination $folder -Force
    }
    Compress-Archive -LiteralPath $stage -DestinationPath "dist/Unbalanced_Dev_Staging_$version.zip" -Force
    dotnet publish Simulator/Simulator.csproj -c Release --no-self-contained -o dist/Simulator -p:DebugType=None
    if ($LASTEXITCODE) { throw 'Preview build failed' }
    Compress-Archive -LiteralPath dist/Simulator -DestinationPath "dist/UnbalancedPreview_$version.zip" -Force
    Get-FileHash "dist/UnbalancedPreview_$version.zip"
} finally { Pop-Location }
