# Renders the add-on icon and the theme preview from the theme's own mark and wordmark styles, in the Nagi palette.
. "$PSScriptRoot\common.ps1"
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase, System.Xaml

$constants = Join-Path $ThemeDir 'Constants.xaml'
$context = New-Object Windows.Markup.ParserContext
$context.BaseUri = New-Object Uri $constants
$resources = [Windows.Markup.XamlReader]::Load([IO.File]::OpenRead($constants), $context)

function Add-ImageMask([string]$Key, [string]$File) {
    $image = New-Object Windows.Media.Imaging.BitmapImage ([Uri](Join-Path $ThemeDir $File))
    $mask = New-Object Windows.Media.ImageBrush $image
    $mask.Stretch = 'Uniform'
    $resources[$Key] = $mask.PSObject.BaseObject
}

Add-ImageMask 'NagiBrushMarkMask' 'Images\nagi-brush-mark.png'
Add-ImageMask 'NagiCursiveMask' 'Images\nagi-wordmark.png'

function Save-Png([Windows.FrameworkElement]$Element, [double]$Width, [double]$Height, [double]$Scale, [string]$Path) {
    $Element.Resources.MergedDictionaries.Add($resources)
    $Element.Width = $Width
    $Element.Height = $Height
    $Element.Measure((New-Object Windows.Size $Width, $Height))
    $Element.Arrange((New-Object Windows.Rect 0, 0, $Width, $Height))
    $Element.UpdateLayout()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap ([int]($Width * $Scale)), ([int]($Height * $Scale)), (96 * $Scale), (96 * $Scale), ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($Element)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create($Path)
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    Write-Host "Wrote $Path"
}

function New-Mark([double]$Size) {
    $mark = New-Object Windows.Controls.Control
    $mark.SetResourceReference([Windows.FrameworkElement]::StyleProperty, 'NagiMarkStyle')
    $mark.Width = $Size
    $mark.Height = $Size
    $mark
}

$icon = New-Object Windows.Controls.Grid
$icon.Children.Add((New-Mark 256)) | Out-Null
Save-Png $icon 256 256 1 (Join-Path $RepoRoot 'NagiCore\icon.png')

# The lockup from the brand board, laid out at 960 x 540 and rendered at 1920 x 1080.
$preview = New-Object Windows.Controls.Grid
$background = New-Object Windows.Media.RadialGradientBrush
$background.Center = New-Object Windows.Point 0.3, 0.2
$background.GradientOrigin = $background.Center
$background.RadiusX = 0.8
$background.RadiusY = 0.9
$background.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.Color]::FromRgb(0x16, 0x20, 0x3A)), 0))
$background.GradientStops.Add((New-Object Windows.Media.GradientStop ([Windows.Media.Color]::FromRgb(0x05, 0x07, 0x0B)), 1))
$preview.Background = $background
$lockup = New-Object Windows.Controls.StackPanel
$lockup.Orientation = 'Horizontal'
$lockup.HorizontalAlignment = 'Center'
$lockup.VerticalAlignment = 'Center'
$mark = New-Mark 120
$mark.Margin = New-Object Windows.Thickness 0, 0, 28, 0
$lockup.Children.Add($mark) | Out-Null
$wordmark = New-Object Windows.Controls.ContentControl
$wordmark.SetResourceReference([Windows.FrameworkElement]::StyleProperty, 'NagiWordmarkStyle')
$wordmark.Content = 'FULLSCREEN FOR PLAYNITE'
$wordmark.VerticalAlignment = 'Center'
$lockup.Children.Add($wordmark) | Out-Null
$preview.Children.Add($lockup) | Out-Null
Save-Png $preview 960 540 2 (Join-Path $RepoRoot 'docs\preview.png')
