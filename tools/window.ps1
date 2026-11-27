# Drives one application window for UI tests: capture it, click in it, send keys to it.
#   window.ps1 <process> shot <out.png>            capture only that window (PrintWindow; works when covered)
#   window.ps1 <process> click <x> <y> [right]     click at window-client coordinates
#   window.ps1 <process> key <keys>                send keys (SendKeys syntax, e.g. {ESC}, ^o)
#   window.ps1 <process> wheel <x> <y> <delta>     mouse wheel at client coordinates (120 = one notch up)
#   window.ps1 <process> move <x> <y>              move the mouse there (hover: cursors, tooltips)
#   window.ps1 <process> dblclick <x> <y>          double-click at window-client coordinates
#   window.ps1 <process> drag <x1> <y1> <x2> <y2>   left-drag between client coordinates (in steps)
#   <process> may be "title:<text>" to target the visible top-level window whose title contains <text> (dialogs).
# click/key/wheel take over the user's real mouse and keyboard: only use them when the user has agreed and isn't using the machine.
param([Parameter(Mandatory)][string]$Process, [string]$Command, [string]$A, [string]$B, [string]$C, [string]$D)
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  public static IntPtr FindByTitle(string part) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => { var s = new System.Text.StringBuilder(256); GetWindowText(h, s, 256);
      if (IsWindowVisible(h) && s.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; } return true; }, IntPtr.Zero);
    return found;
  }
  public struct RECT { public int L, T, R, B; }
  public struct POINT { public int X, Y; }
}
"@
if ($Process.StartsWith('title:')) {
  $h = [W]::FindByTitle($Process.Substring(6)); $title = $Process.Substring(6)
  if ($h -eq [IntPtr]::Zero) { Write-Error "No window titled '$title'"; exit 1 }
} else {
  $proc = Get-Process -Name $Process -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
  if (-not $proc) { Write-Error "No window for process '$Process'"; exit 1 }
  $h = $proc.MainWindowHandle; $title = $proc.MainWindowTitle
}
$origin = New-Object W+POINT; [void][W]::ClientToScreen($h, [ref]$origin)
function Focus { [void][W]::SetForegroundWindow($h); Start-Sleep -Milliseconds 200 }
function MoveTo($x, $y) { [void][W]::SetCursorPos($origin.X + [int]$x, $origin.Y + [int]$y); Start-Sleep -Milliseconds 120 }
switch ($Command) {
  'shot' {
    $wr = New-Object W+RECT; [void][W]::GetWindowRect($h, [ref]$wr)
    $bmp = New-Object System.Drawing.Bitmap ($wr.R - $wr.L), ($wr.B - $wr.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][W]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc)
    $bmp.Save($A, [System.Drawing.Imaging.ImageFormat]::Png)
    "window '$title' $($bmp.Width)x$($bmp.Height); client origin offset $($origin.X - $wr.L),$($origin.Y - $wr.T)"
  }
  'click' {
    Focus; MoveTo $A $B
    if ($C -eq 'right') { [W]::mouse_event(0x8, 0, 0, 0, 0); Start-Sleep -Milliseconds 60; [W]::mouse_event(0x10, 0, 0, 0, 0) }
    else { [W]::mouse_event(0x2, 0, 0, 0, 0); Start-Sleep -Milliseconds 60; [W]::mouse_event(0x4, 0, 0, 0, 0) }
  }
  'drag' {
    Focus; MoveTo $A $B; [W]::mouse_event(0x2, 0, 0, 0, 0); Start-Sleep -Milliseconds 80
    for ($i = 1; $i -le 20; $i++) { MoveTo ([int]$A + ([int]$C - [int]$A) * $i / 20) ([int]$B + ([int]$D - [int]$B) * $i / 20) }
    Start-Sleep -Milliseconds 80; [W]::mouse_event(0x4, 0, 0, 0, 0)
  }
  'dblclick' {
    Focus; MoveTo $A $B
    for ($i = 0; $i -lt 2; $i++) { [W]::mouse_event(0x2, 0, 0, 0, 0); Start-Sleep -Milliseconds 30; [W]::mouse_event(0x4, 0, 0, 0, 0); Start-Sleep -Milliseconds 60 }
  }
  'wheel' { Focus; MoveTo $A $B; [W]::mouse_event(0x800, 0, 0, [int]$C, 0) }
  'move' { Focus; MoveTo $A $B }
  'key' { Focus; [System.Windows.Forms.SendKeys]::SendWait($A) }
}
