param(
  [Parameter(Mandatory = $true)][ValidateSet('list', 'foreground', 'capture')][string]$Mode,
  [long]$Hwnd = 0,
  [string]$Out = '',
  [switch]$Menus
)
# Window enumeration and clean per-window capture for CopyVista (Win32 + GDI, no extra downloads).
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
  [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
  public static List<IntPtr> All() {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Text(IntPtr h) {
    int n = GetWindowTextLength(h);
    var sb = new StringBuilder(n + 2);
    GetWindowText(h, sb, sb.Capacity);
    return sb.ToString();
  }
  public static string Class(IntPtr h) {
    var sb = new StringBuilder(256);
    GetClassName(h, sb, 256);
    return sb.ToString();
  }
  public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
  // The visible frame: GetWindowRect includes the invisible resize borders on Windows 10/11.
  public static RECT Frame(IntPtr h) {
    RECT r;
    if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(h, out r);
    return r;
  }
  public static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }
}
'@
[void][W]::SetProcessDPIAware()

function Get-Meta([uint32]$procId) {
  $name = ''; $desc = ''
  try {
    $p = [System.Diagnostics.Process]::GetProcessById($procId)
    $name = $p.ProcessName
    try { $desc = $p.MainModule.FileVersionInfo.FileDescription } catch { }
  } catch { }
  if (-not $desc) { $desc = $name }
  @{ process = $name; app = $desc }
}

function Test-Normal([IntPtr]$h) {
  if (-not [W]::IsWindowVisible($h) -and -not [W]::IsIconic($h)) { return $false }
  if ([W]::Cloaked($h)) { return $false }
  if ([W]::GetAncestor($h, 2) -ne $h) { return $false }
  $ex = [W]::GetWindowLong($h, -20)
  if (($ex -band 0x80) -ne 0 -and ($ex -band 0x40000) -eq 0) { return $false }   # tool window
  $f = [W]::Frame($h)
  if (($f.R - $f.L) -lt 80 -or ($f.B - $f.T) -lt 60) { return $false }
  $true
}

if ($Mode -eq 'foreground') {
  $h = [W]::GetForegroundWindow()
  $meta = Get-Meta ([W]::Pid($h))
  @{ app = $meta.app; process = $meta.process; title = [W]::Text($h); hwnd = [int64]$h } | ConvertTo-Json -Compress
  exit 0
}

if ($Mode -eq 'list') {
  $fg = [W]::GetForegroundWindow()
  $items = @()
  foreach ($h in [W]::All()) {
    if (-not (Test-Normal $h)) { continue }
    $title = [W]::Text($h)
    if (-not $title) { continue }
    $f = [W]::Frame($h)
    $meta = Get-Meta ([W]::Pid($h))
    if ($meta.process -eq 'CopyVista') { continue }
    $items += @{
      id = [int64]$h; app = $meta.app; process = $meta.process; title = $title
      width = $f.R - $f.L; height = $f.B - $f.T
      visible = (-not [W]::IsIconic($h)); frontmost = ($h -eq $fg); maximized = [W]::IsZoomed($h)
    }
  }
  ConvertTo-Json -InputObject @($items) -Depth 4 -Compress
  exit 0
}

# capture: the window's own pixels via PrintWindow (works when partly covered), or, with -Menus, the screen
# region covering the window plus the same app's open menus and popups.
$h = [IntPtr]$Hwnd
if (-not [W]::IsWindowVisible($h)) { throw 'That window is not visible (minimized or closed).' }
$frame = [W]::Frame($h)
$included = 1
if ($Menus) {
  $pid0 = [W]::Pid($h)
  $area = $frame
  foreach ($o in [W]::All()) {
    if ($o -eq $h -or -not [W]::IsWindowVisible($o) -or [W]::Pid($o) -ne $pid0) { continue }
    $r = [W]::Frame($o)
    if (($r.R - $r.L) -lt 4 -or ($r.B - $r.T) -lt 4) { continue }
    if ($r.R -le $frame.L -or $r.L -ge $frame.R -or $r.B -le $frame.T -or $r.T -ge $frame.B) { continue }
    $cls = [W]::Class($o)
    $small = (($r.R - $r.L) -lt (0.6 * ($frame.R - $frame.L)))
    $isPopup = ($cls -eq '#32768') -or ($cls -like 'tooltips_class32*') -or ($cls -like '*Popup*') -or (($cls -like 'Chrome_WidgetWin*') -and $small)
    if (-not $isPopup) { continue }
    $included++
    if ($r.L -lt $area.L) { $area.L = $r.L }; if ($r.T -lt $area.T) { $area.T = $r.T }
    if ($r.R -gt $area.R) { $area.R = $r.R }; if ($r.B -gt $area.B) { $area.B = $r.B }
  }
  $w = $area.R - $area.L; $hh = $area.B - $area.T
  $bmp = New-Object System.Drawing.Bitmap($w, $hh, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($area.L, $area.T, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
  $g.Dispose()
} else {
  $win = New-Object W+RECT
  [void][W]::GetWindowRect($h, [ref]$win)
  $ww = $win.R - $win.L; $wh = $win.B - $win.T
  $full = New-Object System.Drawing.Bitmap($ww, $wh, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($full)
  $dc = $g.GetHdc()
  $ok = [W]::PrintWindow($h, $dc, 2)   # PW_RENDERFULLCONTENT
  $g.ReleaseHdc($dc); $g.Dispose()
  if (-not $ok) { throw 'Windows could not draw that window (PrintWindow failed).' }
  $x = $frame.L - $win.L; $y = $frame.T - $win.T
  $w = $frame.R - $frame.L; $hh = $frame.B - $frame.T
  $bmp = $full.Clone((New-Object System.Drawing.Rectangle($x, $y, $w, $hh)), $full.PixelFormat)
  $full.Dispose()
}
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
@{ width = $w; height = $hh; included = $included; maximized = [W]::IsZoomed($h) } | ConvertTo-Json -Compress
