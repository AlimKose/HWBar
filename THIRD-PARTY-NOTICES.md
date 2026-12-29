# Third-party notices

HWBar bundles the following third-party components. Their licenses apply to those
components only.

## Pro build (`build.cmd` — driver-based, requires administrator)

### LibreHardwareMonitorLib 0.9.4 — MPL-2.0
Mozilla Public License 2.0 · https://github.com/LibreHardwareMonitor/LibreHardwareMonitor

Shipped as `ref/LibreHardwareMonitorLib.dll` and embedded into `HWBar.exe`, unmodified.
MPL-2.0 is file-level copyleft: using the library unmodified imposes no obligation on
HWBar's own source. If any MPL-covered file is ever modified, that file's source must be
made available under MPL-2.0. Full text: https://www.mozilla.org/MPL/2.0/

The DLL carries kernel drivers as embedded resources: **WinRing0** (`WinRing0`, `WinRing0x64`)
and **InpOut32** (`inpout32`, `inpoutx64`). The library extracts and loads its driver at
runtime. They are therefore redistributed here inside the unmodified DLL, under their own
licenses. WinRing0 has a known vulnerability, CVE-2020-14979; see the README.

### HidSharp 2.6.4 — Apache-2.0
https://www.zer7.com/software/hidsharp · https://www.apache.org/licenses/LICENSE-2.0

Shipped as `ref/HidSharp.dll` and embedded into `HWBar.exe`, unmodified. A dependency of
LibreHardwareMonitorLib.

## Store build (`build-store.cmd` — driver-free, no elevation)

The Store build bundles **no third-party libraries**. It uses only Windows APIs
(`PerformanceCounter`, `GlobalMemoryStatusEx`) and, when an NVIDIA driver is present,
`nvml.dll` — a system-installed component that is loaded, never redistributed.
