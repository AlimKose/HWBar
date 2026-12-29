# Packaging

1. `..\build-store.cmd` builds the driver-free executable.
2. `powershell -ExecutionPolicy Bypass -File make-assets.ps1` generates the icons in `Assets\`.
3. `make-msix.cmd` creates `..\dist-msix\HWBar.msix`. It needs `makeappx.exe` and `makepri.exe` from the
   Windows SDK.

Before packaging, replace the placeholder `Identity` values in `AppxManifest.xml` with the ones from your
Partner Center product page, and set `PublisherDisplayName` to your publisher name.

The version number lives in two files that must match: `AppxManifest.xml` and `../src/AssemblyInfo.cs`.
