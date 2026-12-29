@echo off
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [HATA] csc.exe bulunamadi: %CSC%
  exit /b 1
)

if not exist dist mkdir dist

set SRC=src\HWBar.cs src\HWBarUI.cs src\Alarm.cs src\History.cs src\SensorsPro.cs src\SensorsStore.cs src\AssemblyInfo.cs

set REFS=/reference:ref\LibreHardwareMonitorLib.dll ^
 /reference:ref\HidSharp.dll ^
 /reference:System.dll /reference:System.Core.dll /reference:System.Management.dll ^
 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll

set EMBED=/resource:ref\LibreHardwareMonitorLib.dll,LibreHardwareMonitorLib.dll ^
 /resource:ref\HidSharp.dll,HidSharp.dll

rem --- 1) urun: pencere alt sistemi + requireAdministrator manifesti ---------------
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /win32icon:packaging\HWBar.ico ^
  /out:dist\HWBar.exe ^
  /win32manifest:src\app.manifest ^
  %REFS% %EMBED% %SRC%

if errorlevel 1 (
  echo [HATA] derleme basarisiz
  exit /b 1
)

rem --- 2) tani araci: KONSOL alt sistemi, manifest YOK -----------------------------
rem   /target:exe  -> subsystem=3, cikti ayni pencerede akar (winexe'de akmaz).
rem   manifest yok -> yukseltilmis bir terminalden calistirilir; UAC ile kendi
rem   penceresini acip hemen kapanmasi konsol tanisini kullanilamaz hale getirirdi.
rem   Yukseltilmis olcum icin: set HWBAR_DUMP=1 & dist\HWBar.exe  (urun exe'si)
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /warn:4 /win32icon:packaging\HWBar.ico ^
  /out:dist\HWBarDump.exe ^
  %REFS% %EMBED% %SRC%

if errorlevel 1 (
  echo [HATA] dump derlemesi basarisiz
  exit /b 1
)

echo [OK] dist\HWBar.exe
echo [OK] dist\HWBarDump.exe
dir /b /a-d dist\HWBar.exe dist\HWBarDump.exe
endlocal
