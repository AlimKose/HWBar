@echo off
rem Microsoft Store yapisi: SURUCUSUZ, asInvoker, LibreHardwareMonitorLib YOK.
rem CPU sicakligi ve sistem fani bu yapida OKUNAMAZ (MSIX surucu tasiyamaz).
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [HATA] csc.exe bulunamadi: %CSC%
  exit /b 1
)

if not exist dist-store mkdir dist-store

set SRC=src\HWBar.cs src\HWBarUI.cs src\Alarm.cs src\History.cs src\SensorsPro.cs src\SensorsStore.cs src\AssemblyInfo.cs

set REFS=/reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll

rem --- 1) urun ---------------------------------------------------------------------
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /define:STORE /win32icon:packaging\HWBar.ico ^
  /out:dist-store\HWBar.exe ^
  /win32manifest:src\app-store.manifest ^
  %REFS% %SRC%

if errorlevel 1 (
  echo [HATA] derleme basarisiz
  exit /b 1
)

rem --- 2) tani araci: KONSOL alt sistemi (MSIX paketine GIRMEZ) --------------------
rem   make-msix.cmd yalnizca HWBar.exe'yi paketler; bu ikili yerel tani icindir.
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /warn:4 /define:STORE /win32icon:packaging\HWBar.ico ^
  /out:dist-store\HWBarDump.exe ^
  %REFS% %SRC%

if errorlevel 1 (
  echo [HATA] dump derlemesi basarisiz
  exit /b 1
)

echo [OK] dist-store\HWBar.exe      (surucusuz / yonetici gerektirmez)
echo [OK] dist-store\HWBarDump.exe  (konsol tani)
dir /b /a-d dist-store\HWBar.exe dist-store\HWBarDump.exe
endlocal
