# Writes Nagi's interface sounds into theme\Audio: soft sine tones, the same bytes on every run. -Check only compares.
param([switch]$Check)

. "$PSScriptRoot\common.ps1"

$Rate = 44100
$Peak = 0.5

function New-Buffer([double]$Seconds) { New-Object double[] ([int][Math]::Ceiling($Seconds * $Rate)) }

# A note rises over attack seconds, then fades by exp(-t/decay); its last 8 ms ease to silence so nothing clicks.
function Add-Note([double[]]$Buffer, [double]$Frequency, [double]$Start, [double]$Length, [double]$Attack, [double]$Decay,
    [double]$Amplitude, [double]$Overtone = 0) {
    $first = [int]($Start * $Rate)
    $count = [Math]::Min([int]($Length * $Rate), $Buffer.Length - $first)
    $tail = [int](0.008 * $Rate)
    for ($i = 0; $i -lt $count; $i++) {
        $t = $i / $Rate
        $envelope = if ($t -lt $Attack) { [Math]::Pow([Math]::Sin([Math]::PI / 2 * $t / $Attack), 2) } else { [Math]::Exp(-($t - $Attack) / $Decay) }
        if ($i -gt $count - $tail) { $envelope *= ($count - $i) / $tail }
        $phase = 2 * [Math]::PI * $Frequency * $t
        $Buffer[$first + $i] += $Amplitude * $envelope * ([Math]::Sin($phase) + $Overtone * [Math]::Sin(2 * $phase))
    }
}

function ConvertTo-Wav([double[]]$Buffer) {
    $loudest = 0.0
    foreach ($sample in $Buffer) { $loudest = [Math]::Max($loudest, [Math]::Abs($sample)) }
    $scale = if ($loudest -gt 0) { $Peak / $loudest } else { 0 }
    $stream = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter $stream
    $data = $Buffer.Length * 2
    $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $writer.Write([int](36 + $data))
    $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt ')); $writer.Write([int]16)
    $writer.Write([int16]1); $writer.Write([int16]1); $writer.Write([int]$Rate); $writer.Write([int]($Rate * 2))
    $writer.Write([int16]2); $writer.Write([int16]16)
    $writer.Write([Text.Encoding]::ASCII.GetBytes('data')); $writer.Write([int]$data)
    foreach ($sample in $Buffer) { $writer.Write([int16][Math]::Round($sample * $scale * 32767)) }
    $writer.Flush()
    $stream.ToArray()
}

$sounds = [ordered]@{}

$move = New-Buffer 0.06
Add-Note $move 1320 0 0.06 0.003 0.015 1 0.2
$sounds['navigation.wav'] = $move

$select = New-Buffer 0.16
Add-Note $select 880 0 0.09 0.004 0.03 1
Add-Note $select 1320 0.04 0.12 0.004 0.035 1
$sounds['activation.wav'] = $select

$back = New-Buffer 0.16
Add-Note $back 1320 0 0.09 0.004 0.03 1
Add-Note $back 880 0.04 0.12 0.004 0.035 1
$sounds['back.wav'] = $back

$panel = New-Buffer 0.26
Add-Note $panel 660 0 0.26 0.02 0.07 1
Add-Note $panel 990 0 0.26 0.02 0.07 0.7
Add-Note $panel 1320 0 0.26 0.02 0.05 0.25
$sounds['panel.wav'] = $panel

$startup = New-Buffer 1.7
Add-Note $startup 261.63 0 1.7 0.03 0.6 0.6
$at = 0.0
foreach ($frequency in 523.25, 659.25, 783.99, 1174.66) {
    Add-Note $startup $frequency $at (1.7 - $at) 0.015 0.45 0.45
    $at += 0.12
}
$sounds['startup.wav'] = $startup

$audio = Join-Path $ThemeDir 'Audio'
$different = @()
foreach ($name in $sounds.Keys) {
    $bytes = ConvertTo-Wav $sounds[$name]
    $path = Join-Path $audio $name
    if ($Check) {
        $current = if (Test-Path $path) { [IO.File]::ReadAllBytes($path) } else { $null }
        if ($null -eq $current -or [Convert]::ToBase64String($current) -ne [Convert]::ToBase64String($bytes)) { $different += $name }
    } else {
        [IO.File]::WriteAllBytes($path, $bytes)
        Write-Host "Wrote $path ($([Math]::Round($sounds[$name].Length / $Rate * 1000)) ms)"
    }
}

if ($Check) {
    if ($different.Count -gt 0) { throw "Sounds differ from tools\sounds.ps1: $($different -join ', ')" }
    Write-Host 'Sounds match tools\sounds.ps1'
}
