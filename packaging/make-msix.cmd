@echo off
rem HWBar -> MSIX paketi (Microsoft Store icin).
rem Gereken: Windows SDK (makeappx.exe). Store'a yuklerken imza GEREKMEZ; imzayi
rem Store kendi yapar. Yerel test icin imzalamak istersen asagidaki signtool blogunu ac.
setlocal
cd /d "%~dp0"

rem Sahne klasoru cikti klasorunun ALTINDA: .msix paketlenen agacin icine dusmemeli.
set OUT=..\dist-msix
set STAGE=..\dist-msix\stage
set SRC=..\dist-store

if not exist "%SRC%\HWBar.exe" (
  echo [HATA] once ..\build-store.cmd calistir - %SRC%\HWBar.exe yok
  exit /b 1
)

rem makeappx / makepri'yi SDK klasorlerinde ara (ikisi ayni klasorde durur)
set MAKEAPPX=
set MAKEPRI=
for /f "delims=" %%D in ('dir /b /o-n "%ProgramFiles(x86)%\Windows Kits\10\bin\10.*" 2^>nul') do (
  if not defined MAKEAPPX if exist "%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\makeappx.exe" (
    set "MAKEAPPX=%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\makeappx.exe"
    set "MAKEPRI=%ProgramFiles(x86)%\Windows Kits\10\bin\%%D\x64\makepri.exe"
  )
)
if not defined MAKEAPPX (
  echo [HATA] makeappx.exe bulunamadi. Windows SDK kur:
  echo        https://developer.microsoft.com/windows/downloads/windows-sdk/
  exit /b 1
)

if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"
mkdir "%STAGE%"
mkdir "%STAGE%\Assets"

copy /y "%SRC%\HWBar.exe" "%STAGE%\" >nul
copy /y "AppxManifest.xml" "%STAGE%\" >nul
copy /y "Assets\*.png" "%STAGE%\Assets\" >nul

rem Bildirimde olcek-eki olmayan adlar geciyor; MSIX kaynak indeksi olmadan
rem calisabilmesi icin scale-100 kopyalarini duz adla da birak.
for %%N in (Square150x150Logo Square44x44Logo Wide310x150Logo Square310x310Logo Square71x71Logo StoreLogo SplashScreen) do (
  if exist "%STAGE%\Assets\%%N.scale-100.png" copy /y "%STAGE%\Assets\%%N.scale-100.png" "%STAGE%\Assets\%%N.png" >nul
)

rem Kaynak indeksi (resources.pri). AppxManifest en-US bildiriyor; PRI'siz paket
rem bu bildirimi karsilamaz. makeappx PRI URETMEZ, ayri adimdir.
rem /dq MANIFESTTEKI <Resource Language> LISTESIYLE AYNI OLMALI - tr-TR 2026-08-09'da
rem ikisinden de dusuruldu (tek dil Ingilizce karari, gerekcesi AppxManifest.xml icinde).
if defined MAKEPRI if exist "%MAKEPRI%" (
  "%MAKEPRI%" createconfig /cf "%OUT%\priconfig.raw.xml" /dq en-US /o
  rem autoResourcePackage satirlari ATILIR: bunlar kaynagi ayri kaynak PAKETLERINE boler
  rem (resources.scale-200.pri ...). Tek paketli uygulamada o dosyalar bosuna tasinir.
  findstr /v /c:"autoResourcePackage" "%OUT%\priconfig.raw.xml" > "%OUT%\priconfig.xml"
  "%MAKEPRI%" new /pr "%STAGE%" /cf "%OUT%\priconfig.xml" /of "%STAGE%\resources.pri" /o
  if errorlevel 1 echo [UYARI] makepri basarisiz - paket resources.pri'siz uretilecek
)
if not exist "%STAGE%\resources.pri" echo [UYARI] resources.pri YOK - Store dogrulamasi uyarabilir

"%MAKEAPPX%" pack /d "%STAGE%" /p "%OUT%\HWBar.msix" /o
if errorlevel 1 (
  echo [HATA] makeappx basarisiz
  exit /b 1
)

echo [OK] %OUT%\HWBar.msix
echo      Partner Center'a bu dosya yuklenir. Identity/Publisher alanlari
echo      AppxManifest.xml icinde Partner Center degerleriyle DOLDURULMUS olmali.
endlocal
