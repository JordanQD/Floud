[CmdletBinding()]
param(
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\nuget"
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

[xml]$packagesProps = Get-Content -Raw -LiteralPath (Join-Path $repoRoot "Directory.Packages.props")
function Get-PinnedVersion([string]$packageId) {
    $node = $packagesProps.SelectSingleNode("//PackageVersion[@Include='$packageId']")
    if (-not $node) { throw "PackageVersion '$packageId' not found in Directory.Packages.props." }
    return $node.Version.Trim('[', ']', ' ')
}

$sdkVersion = Get-PinnedVersion "Skykeep.Windows.SDK"
$editorVersion = Get-PinnedVersion "WinUIRichEditor"

$packages = @(
    @{
        Id        = "Skykeep.Windows.SDK"
        Version   = $sdkVersion
        FileName  = "Skykeep.Windows.SDK.$sdkVersion.nupkg"
        LocalDir  = Join-Path $repoRoot "..\iCloud-Windows-SDK\artifacts\nuget"
        Url       = "https://github.com/JordanQD/iCloud-Windows-SDK/releases/download/v$sdkVersion/Skykeep.Windows.SDK.$sdkVersion.nupkg"
    },
    @{
        Id        = "WinUIRichEditor"
        Version   = $editorVersion
        FileName  = "WinUIRichEditor.$editorVersion.nupkg"
        LocalDir  = Join-Path $repoRoot "..\..\WinUI\WinUIRichEditor\artifacts\nuget"
        Url       = "https://github.com/JordanQD/WinUIRichEditor/releases/download/v$editorVersion/WinUIRichEditor.$editorVersion.nupkg"
    }
)

foreach ($pkg in $packages) {
    $dest = Join-Path $OutputDir $pkg.FileName
    if (Test-Path -LiteralPath $dest -PathType Leaf) {
        Write-Host "[OK] $($pkg.FileName) already present in $OutputDir"
        continue
    }

    $localCandidate = Join-Path $pkg.LocalDir $pkg.FileName
    if (Test-Path -LiteralPath $localCandidate -PathType Leaf) {
        Copy-Item -LiteralPath $localCandidate -Destination $dest -Force
        Write-Host "[LOCAL] Copied $($pkg.FileName) from $($pkg.LocalDir)"
        continue
    }

    Write-Host "[DOWNLOAD] Fetching $($pkg.FileName) from $($pkg.Url)..."
    Invoke-WebRequest -Uri $pkg.Url -OutFile $dest -UseBasicParsing
    if (-not (Test-Path -LiteralPath $dest -PathType Leaf)) {
        throw "Failed to download $($pkg.FileName) from $($pkg.Url)"
    }
    Write-Host "[OK] Downloaded $($pkg.FileName)"
}
