// Store arka ucu: SURUCUSUZ, YONETICI GEREKTIRMEZ.
//
// Neden ayri: Microsoft Store paketi (MSIX) Windows surucusu tasiyamaz ve
// yukseltme (requireAdministrator) isteyen uygulama sertifikasyondan gecmez
// (dogrulandi 2026-08-08). CPU sicakligi MSR'den okunur ve cekirdek surucusu
// ister. Bu yuzden Store yapisinda CPU sicakligi YOKTUR - "--" gosterilir,
// uydurulmaz.
//
// Fan devri urunun HICBIR yapisinda yok (2026-08-09'da kaldirildi): dizustulerde
// gomulu denetleyiciye bagli ve ureticiye ozel, NVIDIA tarafi ise yayinlamiyor.
//
// Bu yapida olculebilenler (hepsi kullanici modunda, 2026-08-08'de bu makinede dogrulandi):
//   CPU %      -> PerformanceCounter ("Processor Information" / "% Processor Utility")
//   RAM % / GB -> GlobalMemoryStatusEx
//   GPU %      -> NVML (nvidia) varsa; yoksa "GPU Engine" perf sayaclari
//   GPU sicaklik -> NVML (nvidia-ml, System32\nvml.dll)
#if STORE

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

class StoreReader : ISensorReader
{
    // ---- RAM
    [StructLayout(LayoutKind.Sequential)]
    class MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys;
        public ulong ullTotalPageFile, ullAvailPageFile;
        public ulong ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        public MemoryStatusEx() { dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx lpBuffer);

    // ---- NVML (surucu ile birlikte gelir, kullanici modunda cagrilir)
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int NvmlInit();
    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] static extern int NvmlShutdown();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
    static extern int NvmlHandle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
    static extern int NvmlTemp(IntPtr device, uint sensorType, out uint temp);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")]
    static extern int NvmlUtil(IntPtr device, out NvmlUtilization util);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")]
    static extern int NvmlName(IntPtr device, StringBuilder name, uint length);

    [StructLayout(LayoutKind.Sequential)]
    struct NvmlUtilization { public uint Gpu; public uint Memory; }

    PerformanceCounter _cpu;
    PerformanceCounterCategory _gpuEngine;
    bool _nvml;
    IntPtr _gpu = IntPtr.Zero;
    string _gpuName = "GPU";
    string _cpuName = "CPU";
    string _lastError = "";

    public StoreReader()
    {
        // CPU yuku: "% Processor Utility" turbo'yu da yansitir; yoksa klasik sayaca duser.
        try { _cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total"); }
        catch
        {
            try { _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); }
            catch (Exception ex) { _lastError = ex.Message; }
        }
        if (_cpu != null) { try { _cpu.NextValue(); } catch { } }   // ilk okuma daima 0

        try { _cpuName = CpuNameFromRegistry(); }
        catch { }

        try
        {
            if (NvmlInit() == 0 && NvmlHandle(0, out _gpu) == 0)
            {
                _nvml = true;
                StringBuilder sb = new StringBuilder(96);
                if (NvmlName(_gpu, sb, 96) == 0 && sb.Length > 0) _gpuName = sb.ToString();
            }
        }
        catch { _nvml = false; }

        if (!_nvml)
        {
            try
            {
                if (PerformanceCounterCategory.Exists("GPU Engine"))
                    _gpuEngine = new PerformanceCounterCategory("GPU Engine");
            }
            catch { }
        }
    }

    static string CpuNameFromRegistry()
    {
        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            if (k == null) return "CPU";
            object v = k.GetValue("ProcessorNameString");
            return v == null ? "CPU" : v.ToString().Trim();
        }
    }

    public Readings Read()
    {
        Readings r = new Readings();
        r.CpuName = _cpuName;
        r.GpuName = _gpuName;
        r.CpuTempSource = "none";     // surucu yok -> CPU sicakligi yok

        if (_cpu != null)
        {
            try
            {
                float v = _cpu.NextValue();
                if (v < 0) v = 0; if (v > 100) v = 100;   // "% Processor Utility" 100'u asabilir
                r.CpuLoad = v;
            }
            catch { }
        }

        MemoryStatusEx m = new MemoryStatusEx();
        if (GlobalMemoryStatusEx(m) && m.ullTotalPhys > 0)
        {
            const double GB = 1024.0 * 1024.0 * 1024.0;
            r.RamTotalGb = (float)(m.ullTotalPhys / GB);
            r.RamUsedGb = (float)((m.ullTotalPhys - m.ullAvailPhys) / GB);
            r.RamPct = m.dwMemoryLoad;
        }

        if (_nvml)
        {
            uint t;
            if (NvmlTemp(_gpu, 0, out t) == 0 && t > 0 && t < 150) r.GpuTemp = t;
            NvmlUtilization u;
            if (NvmlUtil(_gpu, out u) == 0 && u.Gpu <= 100) r.GpuLoad = u.Gpu;
        }
        else if (_gpuEngine != null)
        {
            r.GpuLoad = GpuLoadFromCounters();
        }

        // Kisilma: bu yapida da CALISIR. "% Processor Performance" surucu istemez,
        // yani Store'da CPU sicakligi olmasa bile kullanicinin asil merak ettigi
        // sey ("yavasliyor mu") olculebiliyor. CpuTjMax burada null kalir.
        Throttle.Fill(r);
        return r;
    }

    // "GPU Engine" kategorisinde her surec + motor icin ayri ornek var. Ayni motorun
    // surecleri TOPLANIR, sonra en dolu 3D motoru alinir (iki kart varsa toplanmaz).
    //
    // Sayac Timer100Ns'dir: RawValue yuzde DEGIL, birikmis sure. Yuzde ancak iki ornegin
    // farkindan cikar. Eskiden RawValue toplaniyordu ve NVIDIA'siz makinede GPU surekli
    // %100 gorunurdu (olculdu 2026-12-29: ham toplam 122203187109, dogru deger %1,3).
    // Ilk turda onceki ornek yok -> null.
    Dictionary<string, CounterSample> _gpuPrev;

    float? GpuLoadFromCounters()
    {
        try
        {
            InstanceDataCollection util = _gpuEngine.ReadCategory()["Utilization Percentage"];
            if (util == null) return null;
            Dictionary<string, CounterSample> now = new Dictionary<string, CounterSample>();
            Dictionary<string, float> engines = new Dictionary<string, float>();
            foreach (System.Collections.DictionaryEntry e in util)
            {
                string name = (string)e.Key;
                int luid = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                if (luid < 0 || name.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) < 0) continue;
                CounterSample cur = ((InstanceData)e.Value).Sample;
                now[name] = cur;
                CounterSample prev;
                if (_gpuPrev == null || !_gpuPrev.TryGetValue(name, out prev)) continue;
                float v = CounterSample.Calculate(prev, cur);
                if (!(v > 0)) continue;
                string engine = name.Substring(luid);
                float sum;
                engines.TryGetValue(engine, out sum);
                engines[engine] = sum + v;
            }
            bool first = _gpuPrev == null;
            _gpuPrev = now;
            if (first) return null;
            float best = 0;
            foreach (float v in engines.Values) if (v > best) best = v;
            return best > 100 ? 100 : best;
        }
        catch (Exception ex) { Log.Error("gpu-engine", ex); return null; }
    }

    public string Dump()
    {
        StringBuilder sb = new StringBuilder();
        Readings r = Read();
        sb.AppendLine("[build] Microsoft Store (driver-free, no elevation)");
        sb.AppendLine("[cpu]   " + _cpuName);
        sb.AppendLine("   Load          = " + Fmt(r.CpuLoad));
        sb.AppendLine("   Temperature   = not available in the Store build "
                    + "(needs a kernel driver; MSIX cannot ship one)");
        sb.AppendLine("[gpu]   " + _gpuName + (_nvml ? "   (NVML)" : "   (GPU Engine counters)"));
        sb.AppendLine("   Load          = " + Fmt(r.GpuLoad));
        sb.AppendLine("   Temperature   = " + Fmt(r.GpuTemp));
        sb.AppendLine("[ram]");
        sb.AppendLine("   Used / Total  = " + Fmt(r.RamUsedGb) + " / " + Fmt(r.RamTotalGb) + " GB");
        sb.AppendLine("   Load          = " + Fmt(r.RamPct));
        if (_lastError.Length > 0) sb.AppendLine("[warn]  " + _lastError);
        return sb.ToString();
    }

    static string Fmt(float? v)
    {
        return v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : "--";
    }

    public void Dispose()
    {
        try { if (_cpu != null) _cpu.Dispose(); }
        catch { }
        try { if (_nvml) NvmlShutdown(); }
        catch { }
    }
}

#endif
