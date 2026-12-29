# HWBar: Windows görev çubuğu için küçük CPU, GPU ve RAM göstergesi

[English](README.md) · **Türkçe**

HWBar, Windows için hafif bir donanım göstergesidir. CPU yükü, CPU sıcaklığı, GPU yükü, GPU sıcaklığı ve
RAM kullanımını ince, saydam bir çubukta ve saatin yanında canlı sayı ikonları olarak gösterir.
Tek küçük exe: kurulum yok, .NET indirmesi yok, veri toplama yok, ağ bağlantısı yok.

![Windows 11 görev çubuğunda saatin yanındaki HWBar CPU, kısılma ve RAM ikonları](docs/taskbar.png)

## İndirme

`HWBar.exe` dosyasını [son sürümden](https://github.com/AlimKose/HWBar/releases/latest) indir ve çalıştır.
Kurulum ve yönetici hakkı gerekmez. Bu, sürücüsüz yapıdır; CPU sıcaklığını göstermez. Dosya kod imzalı
değil, Windows SmartScreen ilk açılışta uyarabilir; SHA-256 değeri sürüm sayfasında yazar.

## Özellikler

- **Ekran çubuğu**: istediğin yere sürükle, köşeye ya da kenara sabitle, görev çubuğunun üzerine koy.
- **Tepsi ikonları**: her değer için bir canlı sayı ikonu. Çubuğu gizleyip yalnız ikonları bırakabilirsin.
- **Alarm**: CPU sıcaklığı, GPU sıcaklığı, RAM ya da kısılma sınırın üstünde kalırsa ses verir.
  Varsayılan kapalı.
- **CPU kısılması**: işlemci yük altında nominal hızının altına düşünce gösterir.
- **Geçmiş grafiği**: bellekte tutulur, HWBar yeniden başlayınca sıfırlanır.
- **Görünüm**: değere göre renk ya da tek renk, kontur, arka plan, boyut, tek ya da iki satır.

Okunamayan sensör `--` gösterir. HWBar tahmini değer yazmaz.

## İki yapı

| | Tam yapı (`build.cmd`) | Sürücüsüz yapı (`build-store.cmd`) |
|---|---|---|
| CPU %, GPU %, RAM % | var | var |
| GPU sıcaklığı | NVIDIA, AMD (AMD denenmedi) | NVIDIA |
| CPU sıcaklığı | var | yok, çekirdek sürücüsü ister |
| Yönetici hakkı | gerekir | gerekmez |

Sürümde yalnız sürücüsüz yapı var. Tam yapı dağıtılmıyor; tek komutla kendin derlersin, SDK gerekmez.

**Güvenlik notu:** Tam yapı, LibreHardwareMonitorLib 0.9.4 içindeki **WinRing0** sürücüsünü kurar. Bu
sürücünün bilinen bir açığı var ([CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979)) ve
güvenlik yazılımı onu engelleyebilir. CPU sıcaklığı gerekmiyorsa sürücüsüz yapıyı kullan.

## Derleme

Windows 10 ya da 11, 64 bit.

```
powershell -NoProfile -Command "& '.\build-store.cmd'"  # sürücüsüz -> dist-store\HWBar.exe
powershell -NoProfile -Command "& '.\build.cmd'"        # tam       -> dist\HWBar.exe
```

## Kullanım

- Çubuğa çift tıkla: ayarlar. Sağ tıkla: menü.
- Ayarlar `%LOCALAPPDATA%\HWBar\hwbar.cfg` dosyasında, hatalar aynı klasördeki `hwbar.log` dosyasında durur.

## Lisans

[MIT](LICENSE), © 2026 Alim Kose. Üçüncü taraf bileşenler: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
