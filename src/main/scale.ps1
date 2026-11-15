param([string]$Path, [int]$Max = 1568)
# Scales an image to at most $Max px, puts it on white, and returns PNG (or JPEG if large) as base64 JSON.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Image]::FromFile($Path)
$k = [math]::Min(1.0, $Max / [math]::Max($src.Width, $src.Height))
$w = [int][math]::Max(1, [math]::Round($src.Width * $k)); $h = [int][math]::Max(1, [math]::Round($src.Height * $k))
$bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::White)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.DrawImage($src, 0, 0, $w, $h)
$g.Dispose(); $src.Dispose()
$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$mime = 'image/png'
if ($ms.Length -ge 1500000) {
  $ms.SetLength(0)
  $enc = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
  $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
  $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]85)
  $bmp.Save($ms, $enc, $ep); $mime = 'image/jpeg'
}
$bmp.Dispose()
@{ base64 = [Convert]::ToBase64String($ms.ToArray()); mime = $mime } | ConvertTo-Json -Compress
