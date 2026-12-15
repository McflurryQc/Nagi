<#
Release Nagi and Nagi Core together under one version.

  .\tools\release.ps1 -Version 0.2.0                      # bump, test, package, commit and tag locally
  .\tools\release.ps1 -Version 0.2.0 -Publish             # ...then push and create the GitHub release
  .\tools\release.ps1 -Version 0.2.0 -Changelog 'Fix A', 'Add B'

Without -Changelog, the notes are the commit subjects since the last v* tag.
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string[]]$Changelog,
    [switch]$Publish,
    [switch]$AllowAnyBranch
)

. "$PSScriptRoot\common.ps1"

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, got '$Version'" }
$tag = "v$Version"
$date = Get-Date -Format 'yyyy-MM-dd'

$themeManifest = Join-Path $ThemeDir 'theme.yaml'
$coreManifest = Join-Path $RepoRoot 'NagiCore\extension.yaml'
$themeInstaller = Join-Path $RepoRoot 'manifests\theme-installer.yaml'
$coreInstaller = Join-Path $RepoRoot 'manifests\core-installer.yaml'
$changed = @($themeManifest, $coreManifest, $CoreProject, $themeInstaller, $coreInstaller)

function Get-Git([string[]]$Arguments) {
    $output = & git -C $RepoRoot @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed" }
    $output
}

function Update-File([string]$Path, [string]$Pattern, [scriptblock]$Replace) {
    $text = [IO.File]::ReadAllText($Path)
    if (-not [regex]::IsMatch($text, $Pattern, 'Multiline')) { throw "Pattern '$Pattern' not found in $Path" }
    $updated = [regex]::Replace($text, $Pattern, { param($m) & $Replace $m }, 'Multiline')
    [IO.File]::WriteAllText($Path, $updated, (New-Object Text.UTF8Encoding $false))
}

function Add-InstallerPackage([string]$Path, [string]$ApiVersion, [string]$Url) {
    $text = [IO.File]::ReadAllText($Path)
    if ($text -match "(?m)^\s*- Version: '?$([regex]::Escape($Version))'?\s*$") { throw "$Path already lists $Version" }
    $newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $lines = @(
        'Packages:',
        "  - Version: $Version",
        "    RequiredApiVersion: $ApiVersion",
        "    ReleaseDate: $date",
        "    PackageUrl: $Url",
        '    Changelog:'
    ) + ($Changelog | ForEach-Object { "      - '" + ($_ -replace "'", "''") + "'" })
    $block = $lines -join $newline
    # 'Packages: []' before the first release, 'Packages:' after; the newest entry goes first.
    Update-File $Path '^Packages:[^\r\n]*' { param($m) $block }
}

# Preconditions
if (Get-Git @('status', '--porcelain')) { throw 'The working tree has changes. Commit or set them aside first.' }
$branch = Get-Git @('rev-parse', '--abbrev-ref', 'HEAD')
if ($branch -ne 'main' -and -not $AllowAnyBranch) { throw "Releases come from main (on '$branch'). Pass -AllowAnyBranch to override." }
if (Get-Git @('tag', '--list', $tag)) { throw "Tag $tag already exists" }

$repoUrl = (Get-Git @('remote', 'get-url', 'origin')) -replace '\.git$', ''
if ($repoUrl -notmatch '^https://github\.com/') { throw "origin is not a GitHub HTTPS URL: $repoUrl" }

if (-not $Changelog) {
    $last = Get-Git @('tag', '--list', 'v*', '--sort=-v:refname') | Select-Object -First 1
    if (-not $last) { throw 'No earlier v* tag to collect notes from. Pass -Changelog for the first release.' }
    $Changelog = @(Get-Git @('log', '--format=%s', '--no-merges', "$last..HEAD") | Where-Object { $_ -notmatch '^Release v' })
    if (-not $Changelog) { throw "No commits since $last" }
}

$coreSdk = [regex]::Match([IO.File]::ReadAllText($CoreProject), 'Include="PlayniteSDK" Version="([^"]+)"').Groups[1].Value
if (-not $coreSdk) { throw 'PlayniteSDK version not found in NagiCore.csproj' }
$themeApi = (Read-Manifest $themeManifest).ThemeApiVersion
if (-not $themeApi) { throw 'ThemeApiVersion not found in theme.yaml' }

Write-Host "Releasing $tag from $branch"
$Changelog | ForEach-Object { Write-Host "  - $_" }

try {
    Update-File $themeManifest '^Version:[^\r\n]*' { param($m) "Version: $Version" }
    Update-File $coreManifest '^Version:[^\r\n]*' { param($m) "Version: $Version" }
    Update-File $CoreProject '<Version>[^<]*</Version>' { param($m) "<Version>$Version</Version>" }

    & "$PSScriptRoot\test.ps1"
    & "$PSScriptRoot\package.ps1"

    $dist = Join-Path $RepoRoot 'dist'
    $themePackage = Join-Path $dist "Nagi_$Version.pthm"
    $corePackage = Join-Path $dist "NagiCore_$Version.pext"
    foreach ($file in $themePackage, $corePackage) { if (-not (Test-Path $file)) { throw "Missing $file" } }

    Add-InstallerPackage $themeInstaller $themeApi "$repoUrl/releases/download/$tag/Nagi_$Version.pthm"
    Add-InstallerPackage $coreInstaller $coreSdk "$repoUrl/releases/download/$tag/NagiCore_$Version.pext"

    Get-Git (@('add', '--') + $changed) | Out-Null
    Get-Git @('commit', '-q', '-m', "Release $tag") | Out-Null
    Get-Git @('tag', '-a', $tag, '-m', "Nagi $Version") | Out-Null
}
catch {
    # Nothing is committed yet: put the version files and manifests back as they were.
    & git -C $RepoRoot checkout -- @changed
    throw
}

$notes = Join-Path $dist "notes_$Version.md"
[IO.File]::WriteAllText($notes, (($Changelog | ForEach-Object { "- $_" }) -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))

if (-not $Publish) {
    Write-Host ''
    Write-Host "Committed and tagged $tag locally. To publish:"
    Write-Host "  git push origin $tag"
    Write-Host "  gh release create $tag `"$themePackage`" `"$corePackage`" --verify-tag --title `"Nagi $Version`" --notes-file `"$notes`""
    Write-Host "  git push origin $branch"
    Write-Host "Undo instead: git tag -d $tag; git reset --hard HEAD~1"
    return
}

# Push the tag and upload the packages before main, so the installer manifests
# served from main never point at a release that doesn't exist yet.
Invoke-Checked { git -C $RepoRoot push origin $tag }
Invoke-Checked { gh release create $tag $themePackage $corePackage --repo $repoUrl --verify-tag --title "Nagi $Version" --notes-file $notes }
Invoke-Checked { git -C $RepoRoot push origin $branch }
Write-Host "Released $tag"
