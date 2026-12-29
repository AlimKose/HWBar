# HWBar: a tiny CPU, GPU and RAM monitor for the Windows taskbar and system tray

**English** · [Türkçe](README.tr.md)

HWBar is a lightweight hardware monitor for Windows. It shows CPU load, CPU temperature, GPU load,
GPU temperature and RAM usage in a thin translucent bar, and as live number icons next to your clock.
One small executable: no installer, no .NET download, no telemetry, no network connections.

![HWBar CPU, throttling and RAM icons next to the clock on the Windows 11 taskbar](docs/taskbar.png)

## Download

Get `HWBar.exe` from the [latest release](https://github.com/AlimKose/HWBar/releases/latest) and run it.
Nothing to install, no administrator rights. This is the driver-free build, so it does not show CPU
temperature. The file is not code-signed, so Windows SmartScreen may warn on first start; the release page
lists its SHA-256.

## Features

- **On-screen bar**: drag it anywhere, snap it to a corner or edge, or place it over the taskbar.
- **System tray icons**: one live number icon per metric. The bar can be hidden so only the icons stay.
- **Alarms**: a sound when CPU temperature, GPU temperature, RAM usage or CPU throttling stays over your
  limit. Off by default.
- **CPU throttling**: shows when the processor runs below its rated speed under load.
- **History graph** of recent values. It is kept in memory and resets when HWBar restarts.
- **Appearance**: color by value or a single color, outline, background, size, one or two rows.
- English and Turkish interface, picked from your Windows language.

A sensor that cannot be read shows `--`. HWBar never fills in an estimated value.

## Two builds

| | Full build (`build.cmd`) | Driver-free build (`build-store.cmd`) |
|---|---|---|
| CPU %, GPU %, RAM % | yes | yes |
| GPU temperature | NVIDIA, AMD (AMD not tested) | NVIDIA |
| CPU temperature | yes | no, it needs a kernel driver |
| Administrator rights | required | not required |
| Sensor source | LibreHardwareMonitorLib and NVML | Windows performance counters and NVML |

The release contains the driver-free build. The full build is not distributed: build it yourself with one
command, no SDK needed.

### Security note on the full build

Reading CPU temperature needs a kernel driver. LibreHardwareMonitorLib 0.9.4 carries **WinRing0** and
installs it when the full build runs. WinRing0 has a known vulnerability,
[CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979), and security software may flag or block
it. If you do not need CPU temperature, use the driver-free build.

## Build

Windows 10 or 11, 64-bit. The scripts use the C# compiler that ships with Windows.

```
powershell -NoProfile -Command "& '.\build-store.cmd'"  # driver-free -> dist-store\HWBar.exe
powershell -NoProfile -Command "& '.\build.cmd'"        # full        -> dist\HWBar.exe
```

That compiler supports C# 5 only, so string interpolation, `?.`, `nameof` and tuples do not compile.
Keep the source files ASCII. Code comments are in Turkish.

## Use

- Double-click the bar to open the settings, right-click it for the menu.
- Settings are stored in `%LOCALAPPDATA%\HWBar\hwbar.cfg`, errors in `hwbar.log` in the same folder.
- To list every sensor on your machine: right-click, then *Show all sensors*.

## FAQ

**Why is CPU temperature `--`?** The driver did not load. Run the full build as administrator and check
whether your security software blocked it.

**Why is there no fan speed?** On many laptops it is not readable: the fan is driven by a vendor-specific
controller. HWBar only shows metrics it can read reliably.

## Source layout

| Path | Content |
|---|---|
| `src/HWBar.cs` | startup, logging, sensor contract, start with Windows |
| `src/HWBarUI.cs` | bar, settings window, tray icons |
| `src/Alarm.cs`, `src/History.cs` | alarms, history graph data |
| `src/SensorsPro.cs`, `src/SensorsStore.cs` | sensors of the full and the driver-free build |
| `packaging/` | MSIX packaging and icon scripts |

## License

[MIT](LICENSE), © 2026 Alim Kose. Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
