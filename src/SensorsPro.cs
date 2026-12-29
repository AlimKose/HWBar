// Pro (site) arka ucu: LibreHardwareMonitorLib + cekirdek surucusu.
// YONETICI ister; CPU sicakligi (MSR) yalnizca buradan gelir.
// Store yapisinda bu dosya DERLENMEZ - MSIX surucu tasiyamaz.
#if !STORE

using System;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;


class UpdateVisitor : IVisitor
{
    public bool SkipNvidia;      // NVML okurken LHM'nin NVIDIA turu atlanir
    public void VisitComputer(IComputer computer) { computer.Traverse(this); }
    public void VisitHardware(IHardware hardware)
    {
        if (SkipNvidia && hardware.HardwareType == HardwareType.GpuNvidia) return;
        hardware.Update();
        foreach (IHardware sub in hardware.SubHardware) sub.Accept(this);
    }
    public void VisitSensor(ISensor sensor) { }
    public void VisitParameter(IParameter parameter) { }
}

// NVIDIA yuk + sicaklik, dogrudan surucunun kendi kitapligindan.
//
// Neden LHM degil: LHM her turda NVIDIA icin 30 sensor okuyor, urun yalniz ikisini
// kullaniyor. Olculdu (2026-12-29, GTX 1660 Ti): LHM Update 8,5 ms CPU ve arayuz is
// parcaciginda 66 ms bekleme; ayni iki deger NVML ile 0,4 ms CPU / 2,4 ms bekleme.
//
// Yalniz TEK NVIDIA karti varken acilir: NVML sirasi ile LHM sirasinin ayni oldugu
// olculmedi, iki kartta yanlis kart gosterilebilirdi. Herhangi bir hata false doner ve
// o tur LHM'den okunur; deger uydurulmaz (kisit 5).
// System32 sabit: urun yonetici calisir, exe klasorune konan bir nvml.dll YUKLENMEMELI.
static class Nvml
{
    const DllImportSearchPath SYS32 = DllImportSearchPath.System32;

    [StructLayout(LayoutKind.Sequential)]
    struct Utilization { public uint Gpu; public uint Memory; }

    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2"), DefaultDllImportSearchPaths(SYS32)]
    static extern int Init();
    [DllImport("nvml.dll", EntryPoint = "nvmlShutdown"), DefaultDllImportSearchPaths(SYS32)]
    static extern int Shutdown();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2"), DefaultDllImportSearchPaths(SYS32)]
    static extern int Count(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2"), DefaultDllImportSearchPaths(SYS32)]
    static extern int Handle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature"), DefaultDllImportSearchPaths(SYS32)]
    static extern int Temperature(IntPtr device, uint sensorType, out uint temp);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates"), DefaultDllImportSearchPaths(SYS32)]
    static extern int UtilizationRates(IntPtr device, out Utilization util);

    static IntPtr _gpu;
    static bool _open;

    public static bool Open()
    {
        try
        {
            if (Init() != 0) return false;
            _open = true;
            uint n;
            if (Count(out n) == 0 && n == 1 && Handle(0, out _gpu) == 0) return true;
        }
        catch (Exception ex) { Log.Error("nvml-init", ex); }
        Close();
        return false;
    }

    public static bool Read(out float load, out float temp)
    {
        load = 0; temp = 0;
        if (!_open) return false;
        try
        {
            uint t; Utilization u;
            int e1 = Temperature(_gpu, 0, out t);
            int e2 = UtilizationRates(_gpu, out u);
            if (e1 != 0 || e2 != 0)
            {
                Log.Error("nvml-read", "temp=" + e1 + " util=" + e2 + ", LHM'ye dusuldu");
                return false;
            }
            if (t == 0 || t >= 150 || u.Gpu > 100) return false;
            load = u.Gpu; temp = t;
            return true;
        }
        catch (Exception ex) { Log.Error("nvml-read", ex); return false; }
    }

    public static void Close()
    {
        if (!_open) return;
        _open = false;
        try { Shutdown(); } catch { }
    }
}

class ProReader : ISensorReader
{
    readonly Computer _pc;
    readonly UpdateVisitor _visitor = new UpdateVisitor();
    int _acpiTick;
    float? _acpiCache;

    public ProReader()
    {
        _pc = new Computer();
        _pc.IsCpuEnabled = true;
        _pc.IsGpuEnabled = true;
        _pc.IsMemoryEnabled = true;
        // Anakart/denetleyici HICBIR metrigi beslemez (fan urunden kaldirildi, 2026-08-09):
        // Read() yalnizca Cpu, Memory ve Gpu* tiplerine bakiyor. Acik birakildiklarinda
        // her saniye BOSA guncelleniyorlardi -- Accept(_visitor) etkin tum donanimi gezer,
        // yani EC/SMBus/HID yoklamasi hicbir seyi beslemeden kosuyordu.
        //
        // Yine de tamamen silinmiyorlar: "Tum sensorleri goster" dokumunun bu bolumleri
        // gostermesi tani degeri tasiyor. Cozum ikisini ayirmak -- normal kullanimda
        // KAPALI, dokum kipinde ACIK.
        bool full = Boot.IsDumpMode();
        _pc.IsMotherboardEnabled = full;
        _pc.IsControllerEnabled = full;
        _pc.Open();

        int nvidia = 0;
        foreach (IHardware hw in _pc.Hardware)
            if (hw.HardwareType == HardwareType.GpuNvidia) nvidia++;
        _visitor.SkipNvidia = nvidia == 1 && Nvml.Open();
    }

    public Readings Read()
    {
        Readings r = new Readings();
        _pc.Accept(_visitor);

        foreach (IHardware hw in _pc.Hardware)
        {
            if (hw.HardwareType == HardwareType.Cpu)
            {
                r.CpuName = hw.Name;
                r.CpuLoad = Pick(hw, SensorType.Load, "CPU Total");
                r.CpuTemp = Pick(hw, SensorType.Temperature, "CPU Package");
                if (!r.CpuTemp.HasValue) r.CpuTemp = Max(hw, SensorType.Temperature);
                if (r.CpuTemp.HasValue) r.CpuTempSource = "package";
                r.CpuTjMax = TjMax(hw);
            }
            else if (hw.HardwareType == HardwareType.Memory)
            {
                r.RamPct = Pick(hw, SensorType.Load, "Memory");
                if (!r.RamPct.HasValue) r.RamPct = Max(hw, SensorType.Load);
                r.RamUsedGb = Pick(hw, SensorType.Data, "Memory Used");
                float? free = Pick(hw, SensorType.Data, "Memory Available");
                if (r.RamUsedGb.HasValue && free.HasValue) r.RamTotalGb = r.RamUsedGb + free;
            }
            else if (hw.HardwareType == HardwareType.GpuNvidia ||
                     hw.HardwareType == HardwareType.GpuAmd)
            {
                r.GpuName = hw.Name;
                if (_visitor.SkipNvidia && hw.HardwareType == HardwareType.GpuNvidia)
                {
                    float load, temp;
                    if (Nvml.Read(out load, out temp))
                    {
                        r.GpuLoad = load;
                        r.GpuTemp = temp;
                        continue;
                    }
                    hw.Update();     // NVML okuyamadi: bu tur eski yoldan
                }
                r.GpuLoad = Pick(hw, SensorType.Load, "GPU Core");
                r.GpuTemp = Pick(hw, SensorType.Temperature, "GPU Core");
                if (!r.GpuTemp.HasValue) r.GpuTemp = Max(hw, SensorType.Temperature);
            }
        }

        // Cekirdek surucusu yoksa (or. Bellek Butunlugu acik) ACPI termal bolgesine dus.
        // Bu deger CPU paketi DEGILDIR - yaklasiktir, bu yuzden ayri etiketlenir.
        if (!r.CpuTemp.HasValue)
        {
            if (_acpiTick <= 0) { _acpiCache = AcpiTemp(); _acpiTick = 5; }
            _acpiTick--;
            if (_acpiCache.HasValue) { r.CpuTemp = _acpiCache; r.CpuTempSource = "acpi"; }
        }

        Throttle.Fill(r);
        return r;
    }

    // Yonganin kendi termal siniri. LHM bunu DOGRUDAN yayinlamiyor; "Distance to
    // TjMax" adli sensorler var ve TjMax = cekirdek sicakligi + o mesafe.
    // OLCULDU (2026-08-13, i7-10750H): Core #4 = 95 C, mesafe 5 => TjMax 100 C.
    // Cekirdeklerin hepsi ayni TjMax'i verir; yine de en yuksegi aliniyor cunku tek
    // bir cekirdegin okumasi o an gecersiz olabilir.
    //
    // DIKKAT: Bu sensor Intel'e ozgu gorunuyor. AMD'de (Tctl/Tdie) gelip gelmedigi
    // OLCULMEDI -- gelmezse deger null kalir ve urun mutlak bir sayi UYDURMAZ.
    static float? TjMax(IHardware hw)
    {
        float? best = null;
        foreach (ISensor s in hw.Sensors)
        {
            if (s.SensorType != SensorType.Temperature || !s.Value.HasValue) continue;
            if (s.Name.IndexOf("Distance to TjMax", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            // Ayni cekirdegin sicakligini bul: "CPU Core #1 Distance to TjMax" ->
            // "CPU Core #1". Bulunamazsa bu sensor atlanir, tahmin yurutulmez.
            string core = s.Name.Substring(0,
                s.Name.IndexOf("Distance to TjMax", StringComparison.OrdinalIgnoreCase)).Trim();
            float? t = Pick(hw, SensorType.Temperature, core);
            if (!t.HasValue) continue;
            float tj = t.Value + s.Value.Value;
            if (tj < 60 || tj > 130) continue;          // akil disi deger reddedilir
            if (!best.HasValue || tj > best.Value) best = tj;
        }
        return best;
    }

    static float? AcpiTemp()
    {
        try
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
            {
                float best = 0; bool any = false;
                foreach (ManagementObject o in s.Get())
                {
                    double c = Convert.ToDouble(o["CurrentTemperature"]) / 10.0 - 273.15;
                    if (c > 5 && c < 150) { any = true; if (c > best) best = (float)c; }
                }
                if (any) return best;
            }
        }
        catch { }
        return null;
    }

    static float? Pick(IHardware hw, SensorType type, string name)
    {
        foreach (ISensor s in hw.Sensors)
            if (s.SensorType == type && s.Name == name && s.Value.HasValue) return s.Value;
        return null;
    }

    static float? Max(IHardware hw, SensorType type)
    {
        float? best = null;
        foreach (ISensor s in hw.Sensors)
            if (s.SensorType == type && s.Value.HasValue)
                if (!best.HasValue || s.Value.Value > best.Value) best = s.Value;
        return best;
    }

    public string Dump()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        _pc.Accept(new UpdateVisitor());     // dokum her seyi okur, NVIDIA dahil
        foreach (IHardware hw in _pc.Hardware) DumpHw(hw, sb, "");
        return sb.ToString();
    }

    static void DumpHw(IHardware hw, System.Text.StringBuilder sb, string pad)
    {
        sb.AppendLine(pad + "[" + hw.HardwareType + "] " + hw.Name);
        foreach (ISensor s in hw.Sensors)
            sb.AppendLine(pad + "   " + s.SensorType + " | " + s.Name + " = " +
                (s.Value.HasValue ? s.Value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "null"));
        foreach (IHardware sub in hw.SubHardware) DumpHw(sub, sb, pad + "   ");
    }

    public void Dispose()
    {
        Nvml.Close();
        try { _pc.Close(); } catch { }
    }
}

// Arayuz (cubuk, ayar penceresi, sensor dokumu): src/HWBarUI.cs

#endif
