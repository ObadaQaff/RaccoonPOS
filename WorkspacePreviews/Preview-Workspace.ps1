param([switch]$RenderOnly)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$designs = [ordered]@{
    '1 - Daily' = '01-Daily.xaml'
    '2 - Manager' = '02-Manager.xaml'
    '3 - Team' = '03-Team.xaml'
}

function Read-Preview([string]$name) {
    $path = Join-Path $PSScriptRoot $name
    [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText($path))
}

if ($RenderOnly) {
    foreach ($name in $designs.Values) {
        $view = Read-Preview $name
        $view.Measure([Windows.Size]::new($view.Width, $view.Height))
        $view.Arrange([Windows.Rect]::new(0, 0, $view.Width, $view.Height))
        $view.UpdateLayout()
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(
            [int]$view.Width, [int]$view.Height, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($view)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $path = Join-Path $PSScriptRoot ([IO.Path]::ChangeExtension($name, 'png'))
        $stream = [IO.File]::Create($path)
        try { $encoder.Save($stream) }
        finally { $stream.Dispose() }
        Write-Output $path
    }
    exit
}

$window = [Windows.Window]::new()
$window.Title = 'ROCCOPOS | Workspace previews'
$window.Width = 1320
$window.Height = 870
$window.WindowStartupLocation = 'CenterScreen'
$tabs = [Windows.Controls.TabControl]::new()
foreach ($design in $designs.GetEnumerator()) {
    $tab = [Windows.Controls.TabItem]::new()
    $tab.Header = $design.Key
    $scale = [Windows.Controls.Viewbox]::new()
    $scale.Child = Read-Preview $design.Value
    $tab.Content = $scale
    [void]$tabs.Items.Add($tab)
}
$window.Content = $tabs
[void]$window.ShowDialog()
