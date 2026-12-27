# Publishes Nax-GameBackup (win-x64) and compiles the Inno Setup 7 installer.
param(
    [string]$IsccPath = (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe')
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$appProj = Join-Path $repoRoot 'src\NaxGameBackup\NaxGameBackup.csproj'
$publishDir = Join-Path $repoRoot 'artifacts\win-x64'
$installerOut = Join-Path $repoRoot 'artifacts\installer'
$issFile = Join-Path $PSScriptRoot 'Nax-GameBackup.iss'

if (-not (Test-Path $IsccPath)) {
    throw "Inno Setup 7 not found at '$IsccPath'. Install it with: winget install JRSoftware.InnoSetup.7"
}

[xml]$projXml = Get-Content $appProj
$version = ($projXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = '0.1.0'
}

Write-Host "Publishing Nax-GameBackup v$version to $publishDir..."
if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

dotnet publish $appProj -c Release -r win-x64 --self-contained false -p:Platform=x64 -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

New-Item -ItemType Directory -Force $installerOut | Out-Null
Write-Host "Building Inno Setup 7 installer..."
& $IsccPath "/DAppVersion=$version" "/DPublishDir=$publishDir" $issFile
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE."
}

$setupExe = Join-Path $installerOut "Nax-GameBackup-$version-setup.exe"
if (-not (Test-Path $setupExe)) {
    throw "Expected installer not found at $setupExe."
}

$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $setupExe -Leaf)" | Set-Content (Join-Path $installerOut 'SHA256SUMS.txt') -Encoding ASCII
Write-Host "Built installer: $setupExe"
Write-Host "SHA-256: $hash"
