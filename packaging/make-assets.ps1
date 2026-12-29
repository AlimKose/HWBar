# Store ikon setini uretir. Tek kaynak: asagidaki cizim.
# Tasarim: koyu grafit yuvarlak kare + iki satir "nabiz" cubugu (uygulamanin kendisi).
# Store zorunlu boyutlari + olcek varyantlari uretilir.
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot 'Assets'
New-Item -ItemType Directory -Force -Path $out | Out-Null

# $light: ACIK kabuk temasi varyanti. Plakasiz ikon dogrudan gorev cubugunun uzerine
# ciziliyor; acik temada camgobegi/yesil beyaza yakin bir zemine dusuyor ve kontrast
# kayboluyor. Microsoft bunun icin ayri bir niteleyici tanimliyor
# (altform-lightunplated) ve "acik zeminde kabul edilebilir kontrasti dogrula" diyor.
# Ayni cizim, yalniz cubuk renkleri koyulastirilir -- bicim degismez, silue ayni kalir.
function New-Icon([int]$w, [int]$h, [bool]$plate = $true, [bool]$light = $false) {
  $bmp = New-Object Drawing.Bitmap($w, $h, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'
  $g.Clear([Drawing.Color]::Transparent)

  $s = [Math]::Min($w, $h)
  $pad = [int]($s * 0.06)
  $rect = New-Object Drawing.Rectangle($pad, [int](($h - ($s - 2*$pad)) / 2), ($s - 2*$pad), ($s - 2*$pad))

  if ($plate) {
    $r = [int]($rect.Width * 0.22)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $br = New-Object Drawing.Drawing2D.LinearGradientBrush($rect,
      [Drawing.Color]::FromArgb(255, 38, 42, 51), [Drawing.Color]::FromArgb(255, 16, 18, 22), 90)
    $g.FillPath($br, $path)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(70, 255, 255, 255)), ([single]([Math]::Max(1, $s * 0.012)))
    $g.DrawPath($pen, $path)
    $br.Dispose(); $pen.Dispose(); $path.Dispose()
  }

  # iki satir cubuk: ustte uzun (CPU), altta kisa (GPU) + saga hizali kucuk nokta
  #
  # Cubuk kalinligi KUCUK BOYUTTA artar. %13 sabit birakilirsa 16 px'lik ikonda
  # cubuk ~2 piksele iner ve tepside/gorev cubugunda gri bir bulanikliga donusur.
  # Buyuk boyutlarda incelik zarif, kucukte okunmazlik -- olcege gore secilir.
  $barPct = if ($s -le 20) { 0.20 } elseif ($s -le 32) { 0.17 } else { 0.13 }
  $barH = [single]($rect.Height * $barPct)
  $x0 = [single]($rect.X + $rect.Width * 0.18)
  $y1 = [single]($rect.Y + $rect.Height * 0.30)
  $y2 = [single]($rect.Y + $rect.Height * 0.56)
  $rad = [single]($barH / 2)

  # 20 px ve altinda yuvarlak uc + kenar yumusatma cubugu GRI BIR BULANIKLIGA cevirir:
  # 2-3 piksellik bir sekilde antialias, pikselin yarisini zemine karistirir. O boyutta
  # piksel izgarasina oturan DUZ dikdortgen daha okunur. Ustteki $barPct ile birlikte
  # calisir: once kalinlastir, sonra keskinlestir.
  $snap = ($s -le 20)
  if ($snap) { $g.SmoothingMode = 'None' }

  function Bar($x, $y, $wid, $col) {
    $b = New-Object Drawing.SolidBrush $col
    if ($snap) {
      $g.FillRectangle($b, [int][Math]::Round($x), [int][Math]::Round($y),
                           [int][Math]::Max(2, [Math]::Round($wid)),
                           [int][Math]::Max(2, [Math]::Round($barH)))
    } else {
      $p = New-Object Drawing.Drawing2D.GraphicsPath
      $p.AddArc($x, $y, $barH, $barH, 90, 180)
      $p.AddArc(($x + $wid - $barH), $y, $barH, $barH, 270, 180)
      $p.CloseFigure()
      $g.FillPath($b, $p)
      $p.Dispose()
    }
    $b.Dispose()
  }

  # Plaka VARSA zemin her zaman koyudur, tema ne olursa olsun -- parlak renk orada
  # dogru. Plakasizda zemin kullanicinin gorev cubugudur: acik temada koyu cubuk.
  if ($light -and -not $plate) {
    $cCpu = [Drawing.Color]::FromArgb(255, 11, 105, 120)
    $cGpu = [Drawing.Color]::FromArgb(255, 22, 105, 58)
  } else {
    $cCpu = [Drawing.Color]::FromArgb(255, 94, 216, 230)
    $cGpu = [Drawing.Color]::FromArgb(255, 130, 226, 160)
  }

  Bar $x0 $y1 ([single]($rect.Width * 0.52)) $cCpu
  Bar $x0 $y2 ([single]($rect.Width * 0.34)) $cGpu

  $g.Dispose()
  return $bmp
}

# Store'un istedigi setler (olcek varyantlari dahil)
$targets = @(
  @{ name = 'Square44x44Logo';        base = 44 },
  @{ name = 'Square150x150Logo';      base = 150 },
  @{ name = 'Wide310x150Logo';        base = 0; w = 310; h = 150 },
  @{ name = 'Square310x310Logo';      base = 310 },
  @{ name = 'Square71x71Logo';        base = 71 },
  @{ name = 'StoreLogo';              base = 50 },
  @{ name = 'SplashScreen';           base = 0; w = 620; h = 300 }
)
$scales = @(100, 125, 150, 200, 400)

foreach ($t in $targets) {
  foreach ($sc in $scales) {
    if ($t.base -gt 0) {
      $w = [int][Math]::Round($t.base * $sc / 100.0); $h = $w
    } else {
      $w = [int][Math]::Round($t.w * $sc / 100.0); $h = [int][Math]::Round($t.h * $sc / 100.0)
    }
    $bmp = New-Icon $w $h $true
    $bmp.Save((Join-Path $out ("{0}.scale-{1}.png" -f $t.name, $sc)), [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
  }
}

# 44x44 icin hedef boyutlu varyantlar - gorev cubugu / baslat listesi.
# Uc dosya uretilir:
#   .targetsize-N                        -> plakali (baslat listesi vb.)
#   .targetsize-N_altform-unplated       -> KOYU kabuk temasi, plakasiz
#   .targetsize-N_altform-lightunplated  -> ACIK kabuk temasi, plakasiz
# Ucuncusu 2026-08-09'da eklendi; yoktu ve acik gorev cubugunda parlak cubuklar
# dusuk kontrastta kaliyordu. NOT: theme-light niteleyicisi altform-unplated ile
# BIRLIKTE kullanilmaz (Microsoft eski surumlerde ongorulemez davranis diyor);
# dogru olan bu ayri niteleyicidir.
foreach ($sz in @(16, 24, 32, 48, 256)) {
  $bmp = New-Icon $sz $sz ($sz -ge 32)
  $bmp.Save((Join-Path $out ("Square44x44Logo.targetsize-{0}.png" -f $sz)), [Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  $bmp2 = New-Icon $sz $sz $false $false
  $bmp2.Save((Join-Path $out ("Square44x44Logo.targetsize-{0}_altform-unplated.png" -f $sz)), [Drawing.Imaging.ImageFormat]::Png)
  $bmp2.Dispose()
  $bmp3 = New-Icon $sz $sz $false $true
  $bmp3.Save((Join-Path $out ("Square44x44Logo.targetsize-{0}_altform-lightunplated.png" -f $sz)), [Drawing.Imaging.ImageFormat]::Png)
  $bmp3.Dispose()
}

# --- exe ikonu (.ico) --------------------------------------------------------
# MSIX kutuciklari manifestten gelir ama EXE'nin kendi ikonu ayri bir sey:
# Explorer, Alt+Tab, Gorev Yoneticisi ve ayar penceresinin baslik cubugu onu
# gosterir. Yoksa jenerik Windows ikonu cikar (2026-08-09'a kadar oyleydi).
#
# ICO elle yazilir; .NET'te cok boyutlu ico yazan bir kodlayici yok. Bicim:
#   ICONDIR(6) + N x ICONDIRENTRY(16) + N x goruntu
# Kucuk boyutlar klasik DIB olarak konur (en genis uyum), 256 PNG olarak
# (Vista+ standardi; DIB olsa dosya ~256 KB sisecekti).
# ICO'nun kendisi packaging\HWBar.ico'ya yazilir ve depoya GIRER: derleme ona
# /win32icon ile bagli, her derlemeden once bu script'i kosmak gerekmesin.
$icoPath = Join-Path $PSScriptRoot 'HWBar.ico'
# Yalniz Windows'un gercekten istedigi dort boyut. Olculdu (2026-08-09): 24/64/128
# eklenince ico 108 KB oluyordu ve bunun 67 KB'si TEK BASINA 128'in DIB'iydi --
# 73 KB'lik Store exe'sini uce katliyordu. Windows ara boyutlari 256 PNG'den
# olcekliyor; dort boyutla ico ~21 KB'ye iniyor.
$sizes = @(16, 32, 48, 256)

$blobs = @()
foreach ($sz in $sizes) {
  $bmp = New-Icon $sz $sz ($sz -ge 32)
  if ($sz -eq 256) {
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,@($sz, $ms.ToArray())
    $ms.Dispose()
  } else {
    # DIB: BITMAPINFOHEADER + XOR (BGRA, ALTTAN USTE) + AND maskesi (1bpp, sifir).
    $stride = $sz * 4
    $andRow = [int][Math]::Floor(($sz + 31) / 32) * 4
    $buf = New-Object byte[] (40 + $stride * $sz + $andRow * $sz)
    [BitConverter]::GetBytes([int]40).CopyTo($buf, 0)      # biSize
    [BitConverter]::GetBytes([int]$sz).CopyTo($buf, 4)     # biWidth
    [BitConverter]::GetBytes([int]($sz * 2)).CopyTo($buf, 8)  # biHeight = XOR+AND
    [BitConverter]::GetBytes([int16]1).CopyTo($buf, 12)    # biPlanes
    [BitConverter]::GetBytes([int16]32).CopyTo($buf, 14)   # biBitCount
    $o = 40
    for ($row = $sz - 1; $row -ge 0; $row--) {
      for ($col = 0; $col -lt $sz; $col++) {
        $c = $bmp.GetPixel($col, $row)
        $buf[$o++] = $c.B; $buf[$o++] = $c.G; $buf[$o++] = $c.R; $buf[$o++] = $c.A
      }
    }
    $blobs += ,@($sz, $buf)
  }
  $bmp.Dispose()
}

$fs = [IO.File]::Create($icoPath)
$bw = New-Object IO.BinaryWriter($fs)
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$blobs.Count)
$offset = 6 + 16 * $blobs.Count
foreach ($b in $blobs) {
  $sz = $b[0]; $data = $b[1]
  $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))   # 0 = 256
  $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
  $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([int16]1); $bw.Write([int16]32)
  $bw.Write([int]$data.Length); $bw.Write([int]$offset)
  $offset += $data.Length
}
foreach ($b in $blobs) { $bw.Write($b[1]) }
$bw.Flush(); $bw.Close(); $fs.Close()
Write-Host ("[OK] {0}  ({1} boyut, {2} bayt)" -f $icoPath, $blobs.Count, (Get-Item $icoPath).Length)

"uretildi: {0} dosya -> {1}" -f (Get-ChildItem $out -Filter *.png).Count, $out
