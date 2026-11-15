param([string]$Path, [switch]$Check)
# Reads text from an image with Windows' built-in on-device OCR (Windows.Media.Ocr).
# Prints JSON: { lines: [ { text, words: [ { t, x, y, w, h } ] } ], width, height, lang }
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]

$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if (-not $engine) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('en-US')) }
if ($Check) {
  if ($engine) { @{ ok = $true; lang = $engine.RecognizerLanguage.LanguageTag } | ConvertTo-Json -Compress } else { @{ ok = $false } | ConvertTo-Json -Compress }
  exit 0
}
if (-not $engine) { throw 'No Windows OCR language is installed.' }

$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
  $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, $type) {
  $task = $asTask.MakeGenericMethod($type).Invoke($null, @($op))
  $null = $task.Wait()
  $task.Result
}

$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$w = [int]$decoder.PixelWidth; $h = [int]$decoder.PixelHeight
$max = [Windows.Media.Ocr.OcrEngine]::MaxImageDimension
if ($w -gt $max -or $h -gt $max) { throw "Image is larger than the OCR limit ($max px)." }
$bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])

$lines = @()
foreach ($line in $result.Lines) {
  $words = @()
  foreach ($word in $line.Words) {
    $r = $word.BoundingRect
    $words += @{ t = $word.Text; x = [math]::Round($r.X, 1); y = [math]::Round($r.Y, 1); w = [math]::Round($r.Width, 1); h = [math]::Round($r.Height, 1) }
  }
  $lines += @{ text = $line.Text; words = $words }
}
@{ lines = $lines; width = $w; height = $h; lang = $engine.RecognizerLanguage.LanguageTag } | ConvertTo-Json -Depth 6 -Compress
