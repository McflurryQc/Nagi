# Compiles NagiCore\Shaders\*.fx to the .ps files the build embeds. Needs fxc.exe from the Windows SDK.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$fxc = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter fxc.exe |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName | Select-Object -Last 1
if (-not $fxc) { throw 'fxc.exe not found: install the Windows SDK' }
foreach ($source in Get-ChildItem "$root\NagiCore\Shaders" -Filter *.fx) {
    $out = [IO.Path]::ChangeExtension($source.FullName, '.ps')
    & $fxc.FullName /nologo /T ps_2_0 /E main /O3 /Fo $out $source.FullName
    if ($LASTEXITCODE -ne 0) { throw "fxc failed on $($source.Name)" }
}
