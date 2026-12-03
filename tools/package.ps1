. "$PSScriptRoot\common.ps1"

& "$PSScriptRoot\build.ps1"

$toolbox = Join-Path $PlayniteDir 'Toolbox.exe'
$dist = Join-Path $RepoRoot 'dist'
$staging = Join-Path $dist 'staging'
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $staging | Out-Null

function New-Package([string]$Source, [string]$Name, [string]$Version, [string]$Extension) {
    $out = Join-Path $staging $Name
    New-Item -ItemType Directory -Force $out | Out-Null
    Invoke-Checked { & $toolbox pack $Source $out }
    $packed = Get-ChildItem $out -Filter "*.$Extension" | Select-Object -First 1
    if (-not $packed) { throw "Toolbox produced no .$Extension for $Name" }
    $target = Join-Path $dist "${Name}_$Version.$Extension"
    Move-Item $packed.FullName $target -Force
    Write-Host $target
}

$themeStage = Join-Path $staging 'theme-src'
robocopy $ThemeDir $themeStage /MIR /NFL /NDL /NJH /NJS /NP /XF Theme.csproj Theme.sln /XD bin obj .vs | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'robocopy failed staging the theme' }
$coreStage = Join-Path $staging 'core-src'
robocopy $CoreBin $coreStage /MIR /NFL /NDL /NJH /NJS /NP /XF *.pdb | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'robocopy failed staging Nagi Core' }
foreach ($stage in $themeStage, $coreStage) {
    Copy-Item (Join-Path $RepoRoot 'LICENSE'), (Join-Path $RepoRoot 'NOTICE.md') $stage
}
$global:LASTEXITCODE = 0

function Add-MissingFiles([string]$Archive, [string]$Source, [string]$Folder) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open($Archive, 'Update')
    try {
        $present = @($zip.Entries | ForEach-Object { $_.FullName })
        foreach ($file in Get-ChildItem (Join-Path $Source $Folder) -File -Recurse) {
            $name = $file.FullName.Substring($Source.Length + 1)
            if ($present -notcontains $name) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $name) | Out-Null
            }
        }
    }
    finally {
        $zip.Dispose()
    }
}

$theme = Read-Manifest (Join-Path $ThemeDir 'theme.yaml')
$core = Read-Manifest (Join-Path $RepoRoot 'NagiCore\extension.yaml')
New-Package $themeStage 'Nagi' $theme.Version 'pthm'
# Toolbox leaves a theme's Fonts folder out, and Playnite's Default theme has none to fall back on.
Add-MissingFiles (Join-Path $dist "Nagi_$($theme.Version).pthm") $themeStage 'Fonts'
New-Package $coreStage 'NagiCore' $core.Version 'pext'

Remove-Item $staging -Recurse -Force
