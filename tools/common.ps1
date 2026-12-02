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

function Invoke-Checked([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE" }
}
