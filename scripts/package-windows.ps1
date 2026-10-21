param(
    [Parameter(Mandatory=$true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$CertificateThumbprint=''
)
$ErrorActionPreference='Stop'
$packageRepo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$packageOutput=Join-Path $packageRepo "dist/StreamConsole-$Version-PC"
if(Test-Path -LiteralPath $packageOutput){throw "Package folder already exists: $packageOutput. Use a new version or a new explicit output directory."}
$packageStage=Join-Path $packageRepo ('.build-tools/package-'+$Version+'-'+[guid]::NewGuid().ToString('N'))
$agentStage=Join-Path $packageStage 'agent'
$saverStage=Join-Path $packageStage 'screensaver'
& dotnet publish (Join-Path $packageRepo 'agent/DeckPanel.Agent') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $agentStage
if($LASTEXITCODE){throw 'Agent publish failed'}
& dotnet publish (Join-Path $packageRepo 'agent/DeckPanel.Screensaver') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $saverStage
if($LASTEXITCODE){throw 'Screensaver publish failed'}
& (Join-Path $packageRepo 'installer/build-screensaver-launcher.cmd') (Join-Path $packageStage 'launcher')
if($LASTEXITCODE){throw 'Native launcher build failed'}
New-Item -ItemType Directory -Path $packageOutput | Out-Null
Copy-Item -Path (Join-Path $agentStage '*') -Destination $packageOutput -Recurse
# Never overlay the saver runtime onto the agent: dependencies may have different assembly versions.
$saverOutput=Join-Path $packageOutput 'screensaver'
New-Item -ItemType Directory -Path $saverOutput | Out-Null
Copy-Item -Path (Join-Path $saverStage '*') -Destination $saverOutput -Recurse
Copy-Item -LiteralPath (Join-Path $saverOutput 'DeckPanel.Screensaver.exe') -Destination (Join-Path $saverOutput 'DeckPanel.Screensaver.scr')
Copy-Item -LiteralPath (Join-Path $packageStage 'launcher/DeckPanel.scr') -Destination (Join-Path $packageOutput 'DeckPanel.scr')
# Keep an already-selected pre-0.3.17 SCR path functional after upgrading.
Copy-Item -LiteralPath (Join-Path $packageOutput 'DeckPanel.scr') -Destination (Join-Path $packageOutput 'DeckPanel.Screensaver.scr')
foreach($original in Get-ChildItem -LiteralPath $agentStage -Recurse -File)
{
    $relative=$original.FullName.Substring($agentStage.Length+1)
    $copied=Join-Path $packageOutput $relative
    if((Get-FileHash -LiteralPath $original.FullName).Hash -ne (Get-FileHash -LiteralPath $copied).Hash){throw "Agent file overwritten: $relative"}
}
& dotnet run --project (Join-Path $packageRepo 'tests/PackageMetricsProbe') -c Release -- $packageOutput
if($LASTEXITCODE){throw 'Published dependency and sensor check failed'}
if($CertificateThumbprint)
{
    $packageCertificate=Get-Item ('Cert:\CurrentUser\My\'+$CertificateThumbprint)
    foreach($executable in @('DeckPanel.Agent.exe','DeckPanel.scr','DeckPanel.Screensaver.scr','screensaver/DeckPanel.Screensaver.exe','screensaver/DeckPanel.Screensaver.scr'))
    {
        $signed=Set-AuthenticodeSignature -FilePath (Join-Path $packageOutput $executable) -Certificate $packageCertificate -HashAlgorithm SHA256
        if($signed.SignerCertificate.Thumbprint -ne $packageCertificate.Thumbprint){throw "Signature missing: $executable"}
    }
}
Write-Output "Validated package: $packageOutput"
