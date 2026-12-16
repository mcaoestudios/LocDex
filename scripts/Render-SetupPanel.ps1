$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
$dest=Join-Path (Split-Path -Parent $PSScriptRoot) 'Assets'
$logo=([uri](Resolve-Path -LiteralPath (Join-Path $dest 'LocDex.png')).ProviderPath).AbsoluteUri.Replace('&','&amp;')
function Write-FeatureRow([int]$y,[string]$ink,[string]$icon,[string]$name,[string]$body) {
@"
<Canvas Canvas.Left="34" Canvas.Top="$y">
  <Path Canvas.Top="1" Stroke="$ink" StrokeThickness="1.75" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Data="$icon"/>
  <TextBlock Canvas.Left="40" FontSize="16.5" FontWeight="SemiBold" Foreground="#FCFBFF" Text="$name"/>
  <TextBlock Canvas.Left="40" Canvas.Top="25" Foreground="#C3C5D2" FontSize="14.5" LineHeight="20" LineStackingStrategy="BlockLineHeight" Text="$body"/>
</Canvas>
"@
}
$features=@(
Write-FeatureRow 187 '#B59AFB' 'M2 18 V6 Q2 4 4 4 H9 L12 7 H20 Q22 7 22 9 V11 M2 18 Q2 20 4 20 H13 M2 10 H14 M14 16 H23 M19 12 L23 16 19 20' 'Bring your projects with you' 'Continue work from ChatGPT, Codex and&#10;Claude with your local AI agents.'
Write-FeatureRow 269 '#ACA1FF' 'M5 5 H19 V19 H5 Z M9 9 H15 V15 H9 Z M8.5 2 V5 M15.5 2 V5 M8.5 19 V22 M15.5 19 V22 M2 8.5 H5 M2 15.5 H5 M19 8.5 H22 M19 15.5 H22' 'Run your own models' 'Connect to Basalt or Strata and switch&#10;models without losing your place.'
Write-FeatureRow 351 '#97B7FB' 'M2 7 L12 2 22 7 12 12 Z M2 12 L12 17 22 12 M2 17 L12 22 22 17' 'Shared project memory' 'Recall saved decisions, notes and past&#10;conversations in a new chat.'
Write-FeatureRow 433 '#6DD8DB' 'M11 17 H4 Q2 17 2 15 V5 Q2 3 4 3 H20 Q22 3 22 5 V12 M10 17 V21 M6 21 H13 M14 10 L23 15 19 16 17 21 Z' 'Coding and computer use' 'Let agents edit code, search the web and&#10;use Windows apps with your approval.'
Write-FeatureRow 515 '#47DBC2' 'M8 6 H16 A6 6 0 0 1 16 18 H8 A6 6 0 0 1 8 6 Z M10.5 12 A2.5 2.5 0 1 1 5.5 12 A2.5 2.5 0 1 1 10.5 12 Z' 'Optional ESP switch' 'On supported models, ESP can reduce&#10;refusals. Answer quality may change.'
) -join [Environment]::NewLine
$lines= (0..16|ForEach-Object {
  $a=254+$_*10
  $b=27+$_*6
  $c=340+$_*6
  $f=83+$_*6
  "<Path Stroke='#A199F1' StrokeThickness='0.9' Opacity='0.18' Data='M$a,-21 C $c,$b 377,$f 450,$f'/>"
}) -join ''
[xml]$markup=@"
<Canvas xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="409" Height="620" ClipToBounds="True" TextOptions.TextRenderingMode="Grayscale" TextElement.FontFamily="Segoe UI">
  <Canvas.Background>
    <LinearGradientBrush StartPoint="0,0" EndPoint="0.6,1"><GradientStop Color="#1E1B30" Offset="0"/><GradientStop Color="#161720" Offset="0.4"/><GradientStop Color="#121B21" Offset="1"/></LinearGradientBrush>
  </Canvas.Background>
  <Rectangle Width="409" Height="222"><Rectangle.Fill><RadialGradientBrush Center="1,0" GradientOrigin="1,0" RadiusX=".61" RadiusY="1"><GradientStop Color="#6044B6" Offset="0"/><GradientStop Color="#005F41B8" Offset="1"/></RadialGradientBrush></Rectangle.Fill></Rectangle>
  $lines
  <Rectangle Canvas.Top="388" Width="409" Height="232"><Rectangle.Fill><RadialGradientBrush Center=".96,1" GradientOrigin=".96,1" RadiusX=".75" RadiusY="1"><GradientStop Color="#203F40" Offset="0"/><GradientStop Color="#001B6364" Offset="1"/></RadialGradientBrush></Rectangle.Fill></Rectangle>
  <Image Source="$logo" Canvas.Left="33" Canvas.Top="25" Width="35" Height="35" RenderOptions.BitmapScalingMode="HighQuality"/>
  <TextBlock Canvas.Left="79" Canvas.Top="26" FontSize="23" FontWeight="SemiBold" Foreground="#FFFFFF" Text="LocDex"/>
  <TextBlock Canvas.Left="33" Canvas.Top="75" FontSize="32" FontWeight="SemiBold" Foreground="#FFFFFF" Text="Break free from"/>
  <TextBlock Canvas.Left="33" Canvas.Top="112" FontSize="32" FontWeight="SemiBold" Text="AI subscriptions.">
    <TextBlock.Foreground><LinearGradientBrush StartPoint="0,0" EndPoint="1,0"><GradientStop Color="#B49AFF" Offset="0"/><GradientStop Color="#89C7F9" Offset=".51"/><GradientStop Color="#54E6CC" Offset="1"/></LinearGradientBrush></TextBlock.Foreground>
  </TextBlock>
  <Rectangle Canvas.Left="34" Canvas.Top="169" Width="341" Height="1" Fill="#383847"/>
  $features
</Canvas>
"@
$visual=[Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($markup))
$visual.Measure([Windows.Size]::new(409,620))
$visual.Arrange([Windows.Rect]::new(0,0,409,620))
$visual.UpdateLayout()
$bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new(818,1240,192,192,[Windows.Media.PixelFormats]::Pbgra32)
$bitmap.Render($visual)
$png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
$png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
$path=Join-Path $dest 'SetupPanel.png'
$stream=[System.IO.File]::Open($path,[IO.FileMode]::Create)
try{$png.Save($stream)}finally{$stream.Dispose()}
(Get-Item -LiteralPath $path).Length
