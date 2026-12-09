[CmdletBinding()]
param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$SelfContained = $true,
    [switch]$StoreUpload,
    [string]$CertPath = "",
    [string]$CertPassword = "password",
    [switch]$GenerateCert,
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\Floud\Floud.csproj"
$manifestPath = Join-Path $repoRoot "src\Floud\Package.appxmanifest"

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\packages"
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

# Read unified version from Package.appxmanifest
[xml]$manifest = Get-Content -Path $manifestPath -Raw
$version = $manifest.Package.Identity.Version
$packageName = "Floud_${version}_x64"
$outputMsix = Join-Path $OutputDir "$packageName.msix"

Write-Host "Packaging $packageName ($Configuration | x64)..." -ForegroundColor Cyan

# Ensure Floud.Host is built first so BundleFloudHost copies up-to-date binaries
$hostProj = Join-Path $repoRoot "src\Floud.Host\Floud.Host.csproj"
$hostArgs = @("build", $hostProj, "-c", $Configuration, "-v", "minimal")
if ($SelfContained) {
    $hostArgs += "-p:FloudSelfContained=true"
}
& dotnet @hostArgs
if ($LASTEXITCODE -ne 0) {
    throw "Floud.Host build failed (exit code $LASTEXITCODE)."
}

$argsList = @(
    "package",
    $projectPath,
    "-c", $Configuration,
    "--arch", "x64",
    "--output", $outputMsix
)

if ($SelfContained) {
    $argsList += "-p:FloudSelfContained=true"
}

if ($StoreUpload) {
    $argsList += "--no-sign"
} elseif (-not [string]::IsNullOrWhiteSpace($CertPath)) {
    $argsList += @("--cert", $CertPath, "--cert-password", $CertPassword)
} elseif ($GenerateCert) {
    $devCert = Join-Path $OutputDir "FloudDevCert.pfx"
    if (-not (Test-Path $devCert)) {
        & winapp cert generate --manifest $manifestPath --output $devCert --password $CertPassword --if-exists skip
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to generate development certificate."
        }
    }
    $argsList += @("--cert", $devCert, "--cert-password", $CertPassword)
} else {
    $argsList += "--no-sign"
}

& winapp @argsList
if ($LASTEXITCODE -ne 0) {
    throw "winapp package failed (exit code $LASTEXITCODE)."
}

if (Test-Path $outputMsix) {
    $file = Get-Item $outputMsix
    $hash = (Get-FileHash -Path $outputMsix -Algorithm SHA256).Hash
    Write-Host ""
    Write-Host "Package created successfully:" -ForegroundColor Green
    Write-Host "  Path   : $($file.FullName)"
    Write-Host "  Size   : $([math]::Round($file.Length / 1MB, 2)) MB"
    Write-Host "  SHA256 : $hash"
}
