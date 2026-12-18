[CmdletBinding()]
param(
    [string]$IconsDir = (Join-Path $PSScriptRoot '..\assets\icons'),
    [string]$AssetsRoot = (Join-Path $PSScriptRoot '..\src\Floud\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$resolvedIconsDir = (Resolve-Path -LiteralPath $IconsDir).Path
$resolvedAssetsRoot = (Resolve-Path -LiteralPath $AssetsRoot).Path

if (-not (Get-Command winapp -ErrorAction SilentlyContinue)) {
    throw 'winapp CLI was not found on PATH. Install Microsoft.WinAppCli first.'
}

function Invoke-WinAppAssetGeneration {
    param(
        [Parameter(Mandatory)] [string]$SourceSvg,
        [Parameter(Mandatory)] [string]$DestinationDir,
        [switch]$StoreLogoOnly
    )

    if (-not (Test-Path -LiteralPath $SourceSvg)) {
        throw "Source SVG not found: $SourceSvg"
    }

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("floud-icons-" + [System.Guid]::NewGuid().ToString('N'))
    $tempAssets = Join-Path $tempRoot 'Assets'
    New-Item -ItemType Directory -Path $tempAssets -Force | Out-Null

    try {
        $manifestPath = Join-Path $tempRoot 'Package.appxmanifest'
        $manifestXml = @'
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  IgnorableNamespaces="uap">
  <Identity Name="FloudIconGen" Publisher="CN=Floud" Version="1.0.0.0" />
  <Properties>
    <DisplayName>Floud</DisplayName>
    <PublisherDisplayName>Floud</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Resources>
    <Resource Language="en-US" />
  </Resources>
  <Applications>
    <Application Id="App" Executable="Floud.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements
        DisplayName="Floud"
        Description="Floud"
        BackgroundColor="transparent"
        Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png" />
    </Application>
  </Applications>
</Package>
'@
        Set-Content -LiteralPath $manifestPath -Value $manifestXml -Encoding utf8NoBOM

        Write-Host "Generating assets from $(Split-Path -Leaf $SourceSvg) -> $DestinationDir"
        & winapp manifest update-assets $SourceSvg --manifest $manifestPath
        if ($LASTEXITCODE -ne 0) {
            throw "winapp manifest update-assets failed for $SourceSvg with exit code $LASTEXITCODE"
        }

        New-Item -ItemType Directory -Path $DestinationDir -Force | Out-Null

        # Copy multi-resolution ICO as AppIcon.ico
        $generatedIco = Get-ChildItem -LiteralPath $tempAssets -Filter '*.ico' -File | Select-Object -First 1
        if (-not $generatedIco) {
            throw "No .ico file was generated for $SourceSvg"
        }
        Copy-Item -LiteralPath $generatedIco.FullName -Destination (Join-Path $DestinationDir 'AppIcon.ico') -Force

        # Copy PNG variants
        $pngFilter = if ($StoreLogoOnly) { 'StoreLogo*.png' } else { '*.png' }
        $generatedPngs = Get-ChildItem -LiteralPath $tempAssets -Filter $pngFilter -File
        if ($generatedPngs.Count -eq 0) {
            throw "No PNG files matched '$pngFilter' for $SourceSvg"
        }
        foreach ($png in $generatedPngs) {
            Copy-Item -LiteralPath $png.FullName -Destination (Join-Path $DestinationDir $png.Name) -Force
        }

        Write-Host "  Updated AppIcon.ico + $($generatedPngs.Count) PNG files."
    }
    finally {
        if (Test-Path -LiteralPath $tempRoot) {
            Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$targets = @(
    @{
        Svg = Join-Path $resolvedIconsDir 'Floud.svg'
        Dest = $resolvedAssetsRoot
        StoreLogoOnly = $true
    },
    @{
        Svg = Join-Path $resolvedIconsDir 'Floud_Notes.svg'
        Dest = Join-Path $resolvedAssetsRoot 'Notes'
        StoreLogoOnly = $false
    },
    @{
        Svg = Join-Path $resolvedIconsDir 'Floud_Reminder.svg'
        Dest = Join-Path $resolvedAssetsRoot 'Reminders'
        StoreLogoOnly = $false
    }
)

foreach ($target in $targets) {
    Invoke-WinAppAssetGeneration -SourceSvg $target.Svg -DestinationDir $target.Dest -StoreLogoOnly:$target.StoreLogoOnly
}

Write-Host 'All Floud icons updated successfully.'
