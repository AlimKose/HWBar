# HWBar -> bu makinedeki TUM kullanici izini siler. "Sifirdan kuran bir musteri ne
# goruyor" sorusunu cevaplamak icin var; gelistirme makinesi onlarca calistirmanin
# artigini biriktirir ve gercek ilk-acilis davranisi gorunmez olur.
#
# Kullanim:
#   powershell -ExecutionPolicy Bypass -File packaging\reset-user-state.ps1          # yalniz LISTELER
#   powershell -ExecutionPolicy Bypass -File packaging\reset-user-state.ps1 -Yes     # SILER
#
# schtasks gorevini silmek YONETICI ister; yukseltilmemis kabukta o adim atlanir
# ve uyari verilir.

param(
  [switch]$Yes,
  [switch]$RestartExplorer,
  [switch]$Launch
)

$ErrorActionPreference = 'Stop'
$TRAY_ROOT = 'HKCU:\Control Panel\NotifyIconSettings'
$DATA_DIR  = Join-Path $env:LOCALAPPDATA 'HWBar'
$TASK      = 'HWBar'

function Section($t) { Write-Host ''; Write-Host "== $t" -ForegroundColor Cyan }

# --- 1) calisan ornek ---------------------------------------------------------
Section '1. Calisan ornek'
$procs = @(Get-Process HWBar -ErrorAction SilentlyContinue)
if ($procs.Count -eq 0) { Write-Host '   calismyor' }
foreach ($p in $procs) {
  if ($Yes) {
    try { Stop-Process -Id $p.Id -Force; Write-Host ("   durduruldu PID {0}" -f $p.Id) }
    catch { Write-Warning ("   PID {0} durdurulamadi (yukseltilmis olabilir): {1}" -f $p.Id, $_.Exception.Message) }
  } else { Write-Host ("   [silinecek] PID {0}  {1}" -f $p.Id, $p.Path) }
}

# --- 2) tepsi ikonu hafizasi --------------------------------------------------
# ASIL SEBEP BURASI. Windows 11 her tepsi ikonunu ExecutablePath ile hatirliyor:
# sabitlenme durumu (IsPromoted) ve SIRA burada tutuluyor. WinForms NotifyIcon
# sabit bir GUID yayinlamadigi icin her calistirmada yeni kayitlar birikiyor;
# urunden KALDIRILAN metrikler bile (ornegin FAN) burada asili kaliyor.
Section '2. Tepsi ikonu hafizasi (HKCU\Control Panel\NotifyIconSettings)'
if (Test-Path $TRAY_ROOT) {
  $hits = Get-ChildItem $TRAY_ROOT | Where-Object {
    (Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue).ExecutablePath -like '*HWBar*'
  }
  Write-Host ("   eslesen kayit: {0}" -f @($hits).Count)
  foreach ($h in $hits) {
    $pr = Get-ItemProperty $h.PSPath -ErrorAction SilentlyContinue
    $line = "   {0}  {1}" -f $pr.InitialTooltip, $pr.ExecutablePath
    if ($Yes) { Remove-Item $h.PSPath -Recurse -Force; Write-Host ("   silindi:" + $line) }
    else      { Write-Host ("   [silinecek]" + $line) }
  }
} else { Write-Host '   anahtar yok (Windows 10 olabilir)' }

# --- 3) ayar/veri klasoru -----------------------------------------------------
Section '3. Veri klasoru'
if (Test-Path $DATA_DIR) {
  if ($Yes) { Remove-Item $DATA_DIR -Recurse -Force; Write-Host "   silindi: $DATA_DIR" }
  else      { Write-Host "   [silinecek] $DATA_DIR"; Get-ChildItem $DATA_DIR | ForEach-Object { '      ' + $_.Name } }
} else { Write-Host "   yok: $DATA_DIR" }

# --- 4) acilista baslatma gorevi ---------------------------------------------
Section '4. schtasks gorevi'
$q = & schtasks /Query /TN $TASK 2>&1
if ($LASTEXITCODE -eq 0) {
  if ($Yes) {
    & schtasks /Delete /TN $TASK /F 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { Write-Host "   silindi: $TASK" }
    else { Write-Warning "   silinemedi - YONETICI kabugu gerekir" }
  } else { Write-Host "   [silinecek] $TASK" }
} else { Write-Host "   gorev yok" }

# --- 5) explorer ---------------------------------------------------------------
# Tepsi kayitlari explorer sureci tarafindan onbellege alinir; yeniden baslatilmadan
# silinen kayitlarin etkisi gorunmez.
Section '5. Explorer'
if ($Yes -and $RestartExplorer) {
  Stop-Process -Name explorer -Force
  Write-Host '   yeniden baslatildi (Windows kendisi geri acar)'
} else {
  Write-Host '   ATLANDI. Degisikligin gorunmesi icin gerekli: -RestartExplorer ekle'
  Write-Host '   (gorev cubugu bir saniyeligine kaybolur, Windows kendisi geri acar)'
}

if ($Yes -and $Launch) {
  Section '6. Yeniden baslat'
  Start-Process (Join-Path $PSScriptRoot '..\dist\HWBar.exe')
  Write-Host '   dist\HWBar.exe baslatildi - ilk acilis davranisi'
}

Write-Host ''
if (-not $Yes) { Write-Host 'ONIZLEME. Silmek icin: -Yes -RestartExplorer -Launch' -ForegroundColor Yellow }
