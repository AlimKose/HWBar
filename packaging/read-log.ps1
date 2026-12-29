# HWBar hata gunlugu ozeti.
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\read-log.ps1
#
# Gunluk yalniz HATA + oturum isareti tutar; saglikli bir kurulumda icinde
# sadece "start"/"exit" ciftleri olur. Aranacak sey:
#   * "start" var ama ardindan "exit" YOK  -> surec duzgun kapanmamis (cokme /
#     Gorev Yoneticisi). Devralmada "takeover" satiri onunde durur, kirli sayilmaz.
#     Tum gecmis sayilir ama UYARI yalniz son 30 gun icin verilir: eski bir test
#     kosusu bugunku bir sorun gibi okunmasin.
#   * [session] disi her satir -> yakalanmis ama sessiz kalan bir hata.

$log = Join-Path $env:LOCALAPPDATA 'HWBar\hwbar.log'
if (-not (Test-Path $log)) {
    Write-Host "Gunluk yok: $log"
    Write-Host "(HWBar hic calismadiysa ya da hicbir sey yazilmadiysa normal.)"
    exit
}

$fi = Get-Item $log
$lines = Get-Content $log
Write-Host ("Dosya   : {0}" -f $log)
Write-Host ("Boyut   : {0:N0} bayt / 262.144 tavan" -f $fi.Length)
Write-Host ("Satir   : {0}" -f $lines.Count)
Write-Host ("Son yazim: {0}" -f $fi.LastWriteTime)
Write-Host ""

# Bosluk SART: "start" tek basina "startup-task" satirini da yakaliyordu.
$starts = @($lines | Where-Object { $_ -match '\[session\] start ' })
$exits = @($lines | Where-Object { $_ -match '\[session\] exit' })
$takeovers = @($lines | Where-Object { $_ -match '\[session\] takeover' })
Write-Host ("Oturum  : {0} baslangic / {1} duzgun kapanis / {2} devralma" -f `
    $starts.Count, $exits.Count, $takeovers.Count)

# Kirli oturum = "start" satirindan once, alarm satirlari atlaninca, "exit" ya da
# "takeover" DEGIL baska bir "start" geliyor. Sayilarin farki bu isi goremez:
# devralmada iki surec ic ice girer ve fark gercek sayiyi vermez.
$prev = $null
$dirty = @()
foreach ($l in $lines) {
    if ($l -notmatch '^(\S+ \S+) \[session\] (start |exit|takeover)') { continue }
    $when = $matches[1]; $kind = $matches[2]
    if ($kind -eq 'start ' -and $prev -eq 'start ') { $dirty += $when }
    $prev = $kind
}
$cutoff = (Get-Date).AddDays(-30).ToString('yyyy-MM-dd HH:mm:ss')
$recent = @($dirty | Where-Object { $_ -ge $cutoff })
if ($dirty.Count -gt 0) {
    Write-Host ("Kirli   : {0} oturum, son kayit {1}" -f $dirty.Count, $dirty[-1])
}
if ($recent.Count -gt 0) {
    Write-Host ("  !! son 30 gunde {0} oturum DUZGUN KAPANMAMIS (cokme suphesi)" -f $recent.Count) `
        -ForegroundColor Yellow
}
Write-Host ""

$errors = @($lines | Where-Object { $_ -notmatch '\[session\]' })
if ($errors.Count -eq 0) {
    Write-Host "Hata satiri YOK." -ForegroundColor Green
} else {
    Write-Host ("--- {0} hata satiri, kategoriye gore ---" -f $errors.Count)
    $errors |
        ForEach-Object { if ($_ -match '\[([a-z0-9\-]+)\]') { $matches[1] } else { 'bilinmiyor' } } |
        Group-Object | Sort-Object Count -Descending |
        Format-Table Count, Name -AutoSize | Out-String | Write-Host
    Write-Host "--- son 20 hata ---"
    $errors | Select-Object -Last 20 | ForEach-Object { Write-Host $_ }
}
