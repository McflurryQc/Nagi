$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path $PSScriptRoot -Parent
$ThemeDir = Join-Path $RepoRoot 'theme'
$CoreProject = Join-Path $RepoRoot 'NagiCore\NagiCore.csproj'
$CoreBin = Join-Path $RepoRoot 'NagiCore\bin'
$Solution = Join-Path $RepoRoot 'Nagi.slnx'
$PlayniteDir = Join-Path $env:LOCALAPPDATA 'Playnite'
$PlayniteData = Join-Path $env:APPDATA 'Playnite'

function Read-Manifest([string]$Path) {
    $values = @{}
    foreach ($line in Get-Content $Path) {
        if ($line -match '^(\w+):\s*(.*)$') { $values[$Matches[1]] = $Matches[2].Trim() }
    }
    $values
}

# Playnite loads only the theme files it knows, so generated resources live in marked blocks inside Media.xaml.
function Set-MediaBlock([string]$Begin, [string]$End, [string[]]$Lines) {
    $target = Join-Path $ThemeDir 'Media.xaml'
    $text = [IO.File]::ReadAllText($target)
    $newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $block = $Lines -join $newline
    $pattern = [regex]::Escape($Begin) + '.*?' + [regex]::Escape($End)
    if ([regex]::IsMatch($text, $pattern, 'Singleline')) {
        $text = [regex]::Replace($text, $pattern, { param($m) $block }, 'Singleline')
    } else {
        $text = $text -replace '\s*</ResourceDictionary>\s*$', "$newline$newline$block$newline</ResourceDictionary>$newline"
    }
    [IO.File]::WriteAllText($target, $text, (New-Object Text.UTF8Encoding $false))
    Write-Host "Updated $target"
}

function Invoke-Checked([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE" }
}
