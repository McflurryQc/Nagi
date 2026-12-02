param([switch]$NoStart)

. "$PSScriptRoot\common.ps1"

& "$PSScriptRoot\build.ps1"

$theme = Read-Manifest (Join-Path $ThemeDir 'theme.yaml')
$core = Read-Manifest (Join-Path $RepoRoot 'NagiCore\extension.yaml')
$themeTarget = Join-Path $PlayniteData "Themes\Fullscreen\$($theme.Id)"
$coreTarget = Join-Path $PlayniteData "Extensions\$($core.Id)"

# Playnite locks the add-on DLL and writes its config on exit, so it has to be fully closed first.
$running = Get-Process Playnite.FullscreenApp, Playnite.DesktopApp -ErrorAction SilentlyContinue
foreach ($process in $running) { $process.CloseMainWindow() | Out-Null }
foreach ($process in $running) {
    if (-not $process.WaitForExit(20000)) { Stop-Process -Id $process.Id -Force }
}

function Copy-Mirror([string]$From, [string]$To, [string[]]$ExcludeFiles, [string[]]$ExcludeDirs) {
    $arguments = @($From, $To, '/MIR', '/NFL', '/NDL', '/NJH', '/NJS', '/NP')
    if ($ExcludeFiles) { $arguments += '/XF'; $arguments += $ExcludeFiles }
    if ($ExcludeDirs) { $arguments += '/XD'; $arguments += $ExcludeDirs }
    robocopy @arguments | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed copying $From" }
    $global:LASTEXITCODE = 0
}

Copy-Mirror $ThemeDir $themeTarget -ExcludeFiles 'Theme.csproj', 'Theme.sln' -ExcludeDirs 'bin', 'obj', '.vs'
Copy-Mirror $CoreBin $coreTarget -ExcludeFiles 'Playnite.SDK.dll'
Write-Host "Theme -> $themeTarget"
Write-Host "Nagi Core -> $coreTarget"

$configPath = Join-Path $PlayniteData 'fullscreenConfig.json'
$config = [IO.File]::ReadAllText($configPath)
$updated = $config -replace '"Theme":\s*"[^"]*"', ('"Theme": "' + $theme.Id + '"')
if ($updated -ne $config) {
    [IO.File]::WriteAllText($configPath, $updated)
    Write-Host "Fullscreen theme set to $($theme.Name)"
}

if (-not $NoStart) {
    Start-Process (Join-Path $PlayniteDir 'Playnite.FullscreenApp.exe')
    Write-Host 'Playnite started in fullscreen'
}
