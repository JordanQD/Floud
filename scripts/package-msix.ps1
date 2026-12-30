[CmdletBinding()]
param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [ValidateSet("x64", "ARM64")]
    [string]$Architecture = "x64",
    [switch]$SelfContained = $true,
    [switch]$StoreUpload,
    [string]$CertPath = "",
    [string]$CertPassword = "password",
    [switch]$GenerateCert,
    [switch]$Unsigned,
    [switch]$ReleaseFileName,
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\Floud\Floud.csproj"
$manifestPath = Join-Path (Split-Path -Parent $projectPath) "Package.appxmanifest"
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\packages"
}
$OutputDir = (New-Item -ItemType Directory -Force -Path $OutputDir).FullName

$publisher = "CN=Jordan_QD"
$thumbprint = "85ED171C2C9371C9E8A40B32FF616B3F62F74ACF"
$skipSigning = $Unsigned -or $StoreUpload
$useSharedCertificate = -not ($skipSigning -or $GenerateCert -or $CertPath)
if ($useSharedCertificate) {
    $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$thumbprint" -ErrorAction SilentlyContinue
    $now = Get-Date
    if (-not $certificate -or -not $certificate.HasPrivateKey -or $certificate.Subject -ne $publisher -or
        $certificate.NotBefore -gt $now -or $certificate.NotAfter -le $now) {
        throw "A valid $publisher signing certificate with thumbprint $thumbprint is required in CurrentUser\My. Use -CertPath to select another certificate."
    }
} elseif (-not $skipSigning -and $GenerateCert -and -not $CertPath) {
    $CertPath = Join-Path $OutputDir "Floud-QD-Test.pfx"
    & winapp cert generate --publisher $publisher --output $CertPath --password $CertPassword --if-exists skip --export-cer
    if ($LASTEXITCODE -ne 0) {
        throw "winapp cert generate failed (exit code $LASTEXITCODE)."
    }
}

[xml]$manifest = Get-Content -Raw -LiteralPath $manifestPath
$version = $manifest.Package.Identity.Version
$signatureLabel = if ($useSharedCertificate) { "Jordan_QD" } elseif ($skipSigning) { "unsigned" } else { "custom" }
$archFileTag = $Architecture.ToLowerInvariant()
$variantSuffix = if ($SelfContained.IsPresent) { "" } else { "_Lite" }
$outputMsix = if ($ReleaseFileName) {
    Join-Path $OutputDir ("Floud_{0}_{1}{2}.msix" -f $version, $archFileTag, $variantSuffix)
} else {
    Join-Path $OutputDir ("Floud_{0}_{1}_{2}_{3}{4}.msix" -f $version, $Configuration, $Architecture, $signatureLabel, $variantSuffix)
}
$buildArgs = @(
    "build", $projectPath, "-c", $Configuration, "--nologo", "-v:minimal",
    "-p:Platform=$Architecture",
    "-p:RuntimeIdentifier=win-$archFileTag",
    "-p:UseProductionPackageIdentity=true",
    "-p:GenerateAppxPackageOnBuild=true",
    "-p:UapAppxPackageBuildMode=SideloadOnly",
    "-p:AppxBundle=Never",
    "-p:AppxPackageDir=$OutputDir/",
    "-p:AppxPackageOutput=$outputMsix",
    "-p:GenerateTemporaryStoreCertificate=false"
)
$buildArgs += "-p:FloudSelfContained=$($SelfContained.IsPresent.ToString().ToLowerInvariant())"
$originalPassword = $env:PackageCertificatePassword
$importedThumbprint = $null
try {
    if ($skipSigning) {
        $buildArgs += "-p:AppxPackageSigningEnabled=false"
    } elseif ($useSharedCertificate) {
        $buildArgs += @("-p:AppxPackageSigningEnabled=true", "-p:PackageCertificateThumbprint=$thumbprint")
    } else {
        $CertPath = (Resolve-Path -LiteralPath $CertPath).Path
        $securePwd = ConvertTo-SecureString -String $CertPassword -Force -AsPlainText
        $importedCert = Import-PfxCertificate -FilePath $CertPath -CertStoreLocation "Cert:\CurrentUser\My" -Password $securePwd
        $importedThumbprint = $importedCert.Thumbprint
        Write-Output "Imported signing certificate: $($importedCert.Subject) (Thumbprint: $importedThumbprint)"
        $buildArgs += @("-p:AppxPackageSigningEnabled=true", "-p:PackageCertificateThumbprint=$importedThumbprint", "-p:PackageCertificateKeyFile=")
    }

    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "MSIX packaging failed (exit code $LASTEXITCODE)."
    }
} finally {
    $env:PackageCertificatePassword = $originalPassword
    if ($importedThumbprint) {
        Remove-Item -LiteralPath "Cert:\CurrentUser\My\$importedThumbprint" -ErrorAction SilentlyContinue
    }
}

$package = Get-Item -LiteralPath $outputMsix
if ($useSharedCertificate) {
    $signature = Get-AuthenticodeSignature -LiteralPath $package.FullName
    if ($signature.SignerCertificate.Thumbprint -ne $thumbprint -or $signature.Status -ne "Valid") {
        throw "The finished MSIX did not verify with the shared $publisher certificate: $($signature.StatusMessage)"
    }
} elseif (-not $skipSigning) {
    $signature = Get-AuthenticodeSignature -LiteralPath $package.FullName
    if (-not $signature.SignerCertificate) {
        throw "The finished MSIX is not signed: $($signature.StatusMessage)"
    }
    Write-Output "Signer: $($signature.SignerCertificate.Subject) (Thumbprint: $($signature.SignerCertificate.Thumbprint), Status: $($signature.Status))"
}

$sizeMiB = [Math]::Round($package.Length / 1MB, 2)
Write-Output "Package: $($package.FullName)"
Write-Output "Size: $sizeMiB MiB ($($package.Length) bytes)"
Write-Output "SHA256: $((Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash)"
