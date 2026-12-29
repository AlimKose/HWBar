# HWBar -> Microsoft Store ekran goruntuleri.
#
# GERCEK ekran yakalar. Cizim/mockup URETMEZ: politika 10.1.1 metadata'nin urunun
# islevini dogru anlatmasini sart kosuyor, uydurma gorsel hem ret hem iade sebebi.
#
# ZORUNLU: calisan ornek dist-store\HWBar.exe olmali. Pro yapida CPU SICAKLIGI gorunur
# ve Store yapisinda olmayan bir ozelligi vaat etmis olursun.
#
# Kullanim:
#   powershell -ExecutionPolicy Bypass -File packaging\make-shots.ps1
#   powershell -ExecutionPolicy Bypass -File packaging\make-shots.ps1 -Settings
#
#   -Settings  : "HWBar Settings" penceresini de arar ve ayri kare olarak yakalar.
#                Once o pencereyi ac ve onde birak.

param(
  [switch]$Settings,
  [string]$OutDir = "$PSScriptRoot\..\dist-shots"
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class Win {
  [DllImport("user32.dll")] public static extern IntPtr FindWindow(string c, string n);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(
      IntPtr h, int attr, out RECT val, int size);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
  delegate bool EnumProc(IntPtr h, IntPtr p);

  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int Left, Top, Right, Bottom; }

  // Cubugun penceresi BASLIKSIZ ve WS_EX_TOOLWINDOW: FindWindow ile bulunamaz.
  // Surecin gorunur pencereleri arasindan LAYERED+TOOLWINDOW olani secilir --
  // bu ikili tam olarak BarForm.CreateParams'in kurdugu kombinasyon.
  public static IntPtr FindBar(int wantPid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows(delegate(IntPtr h, IntPtr p) {
      int pid; GetWindowThreadProcessId(h, out pid);
      if (pid != wantPid || !IsWindowVisible(h)) return true;
      int ex = GetWindowLong(h, -20);            // GWL_EXSTYLE
      if ((ex & 0x00080000) != 0 && (ex & 0x00000080) != 0) { found = h; return false; }
      return true;
    }, IntPtr.Zero);
    return found;
  }

  // Ayar/dokum penceresi. BASLIKLA aranmaz: baslik dile gore degisiyor
  // ("HWBar Settings" / "HWBar Ayarlar") ve FindWindow bu yuzden bos donuyordu
  // (olculdu 2026-08-09). Surecin LAYERED OLMAYAN, baslikli gorunur penceresi alinir.
  public static IntPtr FindDialog(int wantPid) {
    IntPtr found = IntPtr.Zero;
    EnumWindows(delegate(IntPtr h, IntPtr p) {
      int pid; GetWindowThreadProcessId(h, out pid);
      if (pid != wantPid || !IsWindowVisible(h)) return true;
      int ex = GetWindowLong(h, -20);
      if ((ex & 0x00080000) != 0) return true;   // cubuk: atla
      if (GetWindowTextLength(h) == 0) return true;
      found = h; return false;
    }, IntPtr.Zero);
    return found;
  }
  [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
}
"@

# Store karesi en az 1366x768 olmali. Kirpilmis parcalar bu tuvale ORTALANIR;
# gercek pikselleri buyutmek yerine cevresine notr zemin koyariz -- boylece
# yakin plan kare de gecerli olcuyu tutar ve goruntu bozulmaz.
$CANVAS_W = 1920
$CANVAS_H = 1080
$BG = [System.Drawing.Color]::FromArgb(255, 22, 24, 28)

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

function Get-ScreenBitmap {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.X, $b.Y, 0, 0, $b.Size)
  $g.Dispose()
  return $bmp
}

# Kirpilan parcayi tuvale ortalar. scale=2 yakin planlarda okunurluk icin;
# NearestNeighbor secilir cunku bu goruntuler METIN ve keskin kenar tasiyor,
# bikubik olceklemede tepsi rakamlari bulaniklasir.
function Save-Framed([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$crop,
                     [int]$scale, [string]$path) {
  $crop = [System.Drawing.Rectangle]::Intersect(
            $crop, (New-Object System.Drawing.Rectangle 0, 0, $src.Width, $src.Height))
  if ($crop.Width -le 0 -or $crop.Height -le 0) { throw "bos kirpma alani: $path" }

  $piece = $src.Clone($crop, $src.PixelFormat)
  $w = [Math]::Min($piece.Width * $scale, $CANVAS_W)
  $h = [Math]::Min($piece.Height * $scale, $CANVAS_H)

  $out = New-Object System.Drawing.Bitmap $CANVAS_W, $CANVAS_H
  $g = [System.Drawing.Graphics]::FromImage($out)
  $g.Clear($BG)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
  $g.PixelOffsetMode  = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
  $g.DrawImage($piece, [int](($CANVAS_W - $w) / 2), [int](($CANVAS_H - $h) / 2), $w, $h)
  $g.Dispose()
  $out.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $out.Dispose(); $piece.Dispose()
  Write-Host ("[OK] {0}  ({1}x{2})" -f (Split-Path $path -Leaf), $CANVAS_W, $CANVAS_H)
}

Write-Host "3 saniye: pencereleri toparla, HWBar gorunur olsun..."
Start-Sleep -Seconds 3

$screen = Get-ScreenBitmap
$sw = $screen.Width; $sh = $screen.Height

# 1) Tam masaustu -- urunun BAGLAMI. Store'da "bu nedir" sorusunu tek kare cevaplar.
$p1 = Join-Path $OutDir "01-desktop.png"
$screen.Save($p1, [System.Drawing.Imaging.ImageFormat]::Png)
Write-Host ("[OK] 01-desktop.png  ({0}x{1})" -f $sw, $sh)

# 2) Cubugun YAKIN PLANI. Kirpma alani tahmin edilmez, pencerenin gercek dikdortgeni
#    sorulur: olcek/duzen ayarlari cubugun boyunu degistiriyor, sabit bir kutu bir
#    ayarda dogru bir digerinde yanlis olurdu.
$proc = Get-Process -Name HWBar -ErrorAction SilentlyContinue | Select-Object -First 1
if ($proc) {
  $bh = [Win]::FindBar($proc.Id)
  if ($bh -ne [IntPtr]::Zero) {
    $r = New-Object Win+RECT
    [void][Win]::GetWindowRect($bh, [ref]$r)
    $pad = 12
    $rect = New-Object System.Drawing.Rectangle ($r.Left-$pad), ($r.Top-$pad),
              (($r.Right-$r.Left)+2*$pad), (($r.Bottom-$r.Top)+2*$pad)
    Save-Framed $screen $rect 3 (Join-Path $OutDir "02-bar-closeup.png")
  } else {
    Write-Warning "Cubuk penceresi bulunamadi - gizli kipte olabilir (sag tik > Cubugu gizle)."
  }
} else {
  Write-Warning "HWBar calismiyor - once dist-store\HWBar.exe baslat."
}

# 3) Tepsi seridi -- rakam ikonlarinin yakin plani.
#    UYARI: Windows YENI tepsi ikonlarini varsayilan olarak TASMA PANELINE koyar.
#    Ikonlar orada durdugu surece bu kare bos cikar; once saatin yanina SURUKLE.
Save-Framed $screen (New-Object System.Drawing.Rectangle ([int]($sw-520)), ([int]($sh-48)), 520, 48) 3 (Join-Path $OutDir "03-tray-icons.png")

if ($Settings) {
  $h = [IntPtr]::Zero
  if ($proc) { $h = [Win]::FindDialog($proc.Id) }
  if ($h -eq [IntPtr]::Zero) {
    Write-Warning "Ayar penceresi bulunamadi - once Ayarlar'i ac."
  }
  if ($h -ne [IntPtr]::Zero) {
    [void][Win]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 600
    $r = New-Object Win+RECT
    # Golge/kenarlik dahil edilmesin: DWM'in GERCEK cerceve sinirini sor (attr 9).
    if ([Win]::DwmGetWindowAttribute($h, 9, [ref]$r, 16) -ne 0) {
      [void][Win]::GetWindowRect($h, [ref]$r)
    }
    $fresh = Get-ScreenBitmap
    $rect = New-Object System.Drawing.Rectangle $r.Left, $r.Top, ($r.Right-$r.Left), ($r.Bottom-$r.Top)
    Save-Framed $fresh $rect 1 (Join-Path $OutDir "04-settings.png")
    $fresh.Dispose()
  }
}

$screen.Dispose()
Write-Host ""
Write-Host "Cikti: $OutDir"
Write-Host "GOZDEN GECIR: 01-desktop.png tum masaustunu tasir - kisisel bir sey"
Write-Host "gorunuyorsa yuklemeden once sil ya da yeniden al."
