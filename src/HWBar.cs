// HWBar - hafif Windows donanim cubugu (CPU/GPU/RAM yuk + sicaklik)
// Derleme: build.cmd  (yalnizca Windows'un kendi .NET Framework 4.x csc.exe'si gerekir)
// Sensor katmani: LibreHardwareMonitorLib 0.9.4 (MPL-2.0)
//
// Pencere: WS_EX_LAYERED + UpdateLayeredWindow => piksel-basina alfa.
// Arka plan tamamen saydam olabilir; yazi kenarlari yine de puruzsuz kalir.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Boot
{
    static string _dir;

    [STAThread]
    static void Main()
    {
        _dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HWBar");
        Directory.CreateDirectory(_dir);
        Extract("LibreHardwareMonitorLib.dll");
        Extract("HidSharp.dll");
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;

        // Tani modu tek-ornek kilidine takilmaz: cubuk acikken de dokum alinabilmeli.
        // HWBAR_NOLOCK=1 ayni amacla arayuz testi icin kilidi atlar.
        if (IsDumpMode() || Environment.GetEnvironmentVariable("HWBAR_NOLOCK") == "1")
        { Run(); return; }

        // Tek ornek - ama SESSIZCE cikmaz: eski surumu devralir.
        // (Sessiz cikis 2026-08-08'de "yeni exe'yi actim, hicbir sey olmadi"ya yol acti.)
        bool isNew;
        Mutex m = new Mutex(true, "HWBar_SingleInstance_5F2A", out isNew);
        if (!isNew)
        {
            TakeOver();
            m.Close();
            m = new Mutex(true, "HWBar_SingleInstance_5F2A", out isNew);
            if (!isNew) { m.Close(); return; }
        }
        using (m) { Run(); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);

    static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

    // Devralma sinyali. BarForm.WndProc bunu gorunce Close() cagirir; boylece
    // OnFormClosing kosar (tepsi ikonlari NIM_DELETE ile kaldirilir, cfg yazilir).
    public static readonly int MSG_SHUTDOWN = RegisterWindowMessage("HWBar_Shutdown_5F2A");

    // Ayni adli diger ornekleri kapatir. Yonetici olarak calisan yeni surum, yonetici olarak
    // calisan eskisini de kapatabilir; yetki yetmezse sessizce vazgecer.
    //
    // ONCE DUZGUN KAPANIS istenir, ancak sonra Kill.
    // Sebep olculdu (2026-08-09): dogrudan Kill OnFormClosing'i kosturmaz, dolayisiyla
    // tepsi ikonlari kaldirilmaz ve saatin yaninda HAYALET olarak kalir (kullanici
    // uzerine gelene kadar Windows onlari silmez).
    //
    // Process.CloseMainWindow KULLANILAMAZ -- 2026-08-10'da olculdu: cubuk penceresinin
    // bir OWNER'i var (WinForms'un gizli parking penceresi) ve .NET MainWindowHandle
    // yalniz OWNER'SIZ gorunur pencereleri sayar => deger her zaman 0, kosul hic tutmuyor,
    // kod dogrudan Kill'e dusuyordu. Yani "duzgun kapanis" yolu yazildigi gunden beri
    // OLU KODDU. Pencere aramak da yetmez: yalniz-tepsi kipinde cubuk hic gorunmez.
    // Bu yuzden yayin mesaji -- gizli top-level pencereler de HWND_BROADCAST alir.
    static void TakeOver()
    {
        try
        {
            Process self = Process.GetCurrentProcess();
            Process[] others = Process.GetProcessesByName(self.ProcessName);
            bool any = false;
            foreach (Process p in others) if (p.Id != self.Id) any = true;
            if (!any) return;

            if (MSG_SHUTDOWN != 0)
                PostMessage(HWND_BROADCAST, MSG_SHUTDOWN, IntPtr.Zero, IntPtr.Zero);

            foreach (Process p in others)
            {
                if (p.Id == self.Id) continue;
                try { p.WaitForExit(2500); }
                catch { }
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } }
                catch { }
            }
        }
        catch { }
    }

    public static string DataDir { get { return _dir; } }

    // Sensor katmani da soruyor: dokum kipinde LHM'nin TUM bolumleri acilir,
    // normal kullanimda yalnizca ekrana cizilenler (bkz. ProReader).
    public static bool IsDumpMode()
    {
        if (Environment.GetEnvironmentVariable("HWBAR_DUMP") == "1") return true;
        return Path.GetFileNameWithoutExtension(Application.ExecutablePath)
                   .IndexOf("dump", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Gomulu DLL'leri diske acar. LHM cekirdek surucusunu kendi dosya konumundan cikardigi icin
    // bellekten Assembly.Load YETMEZ - gercek bir yol sart.
    static void Extract(string name)
    {
        string path = Path.Combine(_dir, name);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (s == null) return;
            byte[] buf = new byte[s.Length];
            int read = 0;
            while (read < buf.Length)
            {
                int n = s.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }
            bool write = true;
            if (File.Exists(path))
            {
                try { write = new FileInfo(path).Length != buf.Length; }
                catch { write = true; }
            }
            if (write)
            {
                try { File.WriteAllBytes(path, buf); }
                catch { /* dosya kullanimda: mevcut kopya kullanilir */ }
            }
        }
    }

    static Assembly Resolve(object sender, ResolveEventArgs e)
    {
        string file = new AssemblyName(e.Name).Name + ".dll";
        string path = Path.Combine(_dir, file);
        if (File.Exists(path)) return Assembly.LoadFrom(path);
        return null;
    }

    // AssemblyResolve kancasi takilmadan LHM tiplerine dokunan bir metot JIT edilmemeli.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        if (IsDumpMode())
        {
            string text;
            using (ISensorReader rd = Sensors.Create())
            {
                // IKI KEZ okunuyor. PerformanceCounter'in ilk okumasi daima 0'dir
                // (fark tabanli sayaclar iki ornek ister) -- tek okumali dokum
                // FreqRatio'yu HIC gosteremiyordu, "null" yazip duruyordu (olculdu
                // 2026-08-13). Yan fayda: LHM degerleri de tazelenmis olur.
                rd.Read();
                Thread.Sleep(1100);
                Readings r = rd.Read();
                text = "HWBar " + Diag.Version() + (Sensors.IsStoreBuild ? " [Store]" : " [Pro]") +
                       Environment.NewLine +
                       rd.Dump() + Environment.NewLine + T.S("--- selected ---","--- secilen ---") + Environment.NewLine +
                       "CpuLoad=" + Fmt(r.CpuLoad) + " CpuTemp=" + Fmt(r.CpuTemp) +
                       " (kaynak=" + r.CpuTempSource + ")" +
                       " GpuLoad=" + Fmt(r.GpuLoad) + " GpuTemp=" + Fmt(r.GpuTemp) +
                       " RamPct=" + Fmt(r.RamPct) + " RamUsedGb=" + Fmt(r.RamUsedGb) +
                       Environment.NewLine +
                       // Kisilma: FreqRatio her zaman, ThrottlePct yalniz yuk gecidi
                       // acikken dolu. Ikisi ayri yazilir ki "-- " gorulunce sebebi
                       // (dusuk yuk mu, sayac yok mu) ayirt edilebilsin.
                       "FreqRatio=" + Fmt(r.CpuFreqRatio) +
                       " ThrottlePct=" + Fmt(r.CpuThrottlePct) +
                       " (yuk gecidi %" + Throttle.LOAD_GATE.ToString("0", CultureInfo.InvariantCulture) + ")" +
                       " TjMax=" + Fmt(r.CpuTjMax) +
                       Environment.NewLine +
                       T.S("HVCI (Memory Integrity) = ","HVCI (Bellek Butunlugu) = ") + Diag.HvciState() + Environment.NewLine +
                       T.S("Administrator = ","Yonetici = ") + Diag.IsAdmin();

                text += Environment.NewLine +
                        T.S("Alarm sound = ", "Alarm sesi = ") +
                        Tone.Save(Path.Combine(_dir, "alarm.wav"));

                string cfgErr = Cfg.LastError();
                if (cfgErr != null)
                    text += Environment.NewLine +
                            T.S("Settings file error = ","Ayar dosyasi hatasi = ") + cfgErr;

                string logTail = Log.ReadTail(2000);
                if (logTail != null)
                    text += Environment.NewLine + Environment.NewLine +
                            T.S("--- hwbar.log (tail) ---","--- hwbar.log (son kisim) ---") +
                            Environment.NewLine + logTail;
            }
            string outPath = Path.Combine(_dir, "sensors.txt");
            try { File.WriteAllText(outPath, text); }
            catch { outPath = T.S("(could not write file)","(dosyaya yazilamadi)"); }

            Console.WriteLine(text);
            Console.WriteLine();
            Console.WriteLine(T.S("File: ","Dosya: ") + outPath);
            Console.WriteLine(T.S("Press any key to close...","Kapatmak icin bir tusa bas..."));
            try { Console.ReadKey(true); }
            catch { /* cikti yonlendirilmis: beklemeden cik */ }
            return;
        }

        // WinForms varsayilani: abone olunmadan HIC BIRAKILIRSA CLR'nin kendi cokme
        // dialogu cikar ve surec sessizce sonlanir -- log'a hicbir sey dusmez. Burada
        // TERSI: yakala, gunluge yaz, SONRA ayni davranisa devam et (surec yine sonlanir,
        // biz sadece once gorurmuz).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
        {
            Log.Error("unhandled-ui", e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
        {
            Exception ex = e.ExceptionObject as Exception;
            if (ex != null) Log.Error("unhandled-fatal", ex);
        };

        Log.Session(Log.StartLine());

        // Eski surumlerin kurdugu acilis gorevi pile gecince sureci oldururdu
        // (bkz. Startup). Arka planda, yalnizca bozuksa duzeltir.
        ThreadPool.QueueUserWorkItem(delegate { Startup.Repair(); });

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new BarForm());
    }

    static string Fmt(float? v)
    {
        return v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : "null";
    }
}

// Arayuz dili: sistem TR ise Turkce, aksi halde Ingilizce. (Store hedefi Ingilizce.)
static class T
{
    static readonly bool Tr =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
    public static string S(string en, string tr) { return Tr ? tr : en; }
}

// Ayar dosyasi hatasi artik SESSIZCE yutulmuyor. Eski davranis (catch {}) bozuk ya da
// okunamayan hwbar.cfg'de sessizce varsayilana dusuyordu; kullanici ayarinin niye
// sifirlandigini anlayamiyordu. Sebep %LOCALAPPDATA%\HWBar\cfg-error.txt'ye yazilir ve
// dokumde gorunur.
//
// Dosya BILEREK karantinaya alinmiyor: alanlarin hepsi TryParse ile okunuyor, yani bozuk
// icerik istisna atmiyor. Buraya dusen sey neredeyse her zaman gecici bir G/C hatasidir
// (dosya kilitli, disk dolu) -- saglam bir cfg'yi tasimak ayari bosuna kaybettirirdi.
static class Cfg
{
    public static string ErrorPath
    {
        get { return Path.Combine(Boot.DataDir, "cfg-error.txt"); }
    }

    public static void ReportError(string phase, Exception ex)
    {
        try
        {
            File.WriteAllText(ErrorPath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                " [" + phase + "] " + ex.GetType().Name + ": " + ex.Message);
        }
        catch { /* tani yazimi urunun onune gecmez */ }
        Log.Error("cfg-" + phase, ex);
    }

    // Basarili yazim = ayar dosyasi saglam; eski hata kaydi yaniltmasin.
    public static void Clear()
    {
        try { if (File.Exists(ErrorPath)) File.Delete(ErrorPath); }
        catch { }
    }

    public static string LastError()
    {
        try
        {
            if (!File.Exists(ErrorPath)) return null;
            string s = File.ReadAllText(ErrorPath).Trim();
            return s.Length == 0 ? null : s;
        }
        catch { return null; }
    }
}

// Sinirli hata gunlugu (2026-08-10). Store gonderiminden once eklendi -- amac,
// susturulmus (bos catch{}) hatalari elle sikayet gelmeden GORMEK.
//
// Partner Center Health raporu BUNU KARSILAMAZ: o yalniz WER'in gordugu surec
// cokme/donmasini kapsar (kullanici tanilama verisini actiysa, sembolsuz "unknown"
// gorunur -- biz Visual Studio disi derledigimiz icin .appxsym uretmiyoruz). Burada
// tersi hedefleniyor: sureci HIC dusurmeyen, yakalanip yutulan hatalar.
//
// Boyut tavani 256 KB -- urun iddiasi "tek kucuk dosya"yla tutarli. Asilirsa dosyanin
// EN YENI yarisi tutulur.
//
// Tekillestirme SART: Tick saniyede bir kosuyor, kalici bir sensor hatasi naif logda
// gunde ~86 bin satir yazardi. Ayni imza (kategori+mesaj) ilk gorulduginde HEMEN yazilir;
// sonraki tekrarlar bellekte sayilir ve en fazla 5 dakikada bir "(xN, ilk gorulme HH:mm:ss)"
// olarak ozetlenir.
//
// Kullanici adi MASKELENIR: Exception.Message bazen dosya yolu tasir
// (...\Users\<ad>\...). Log diskte kalsa da kullanicinin windows hesap adi metne girmesin.
static class Log
{
    const int CAP_BYTES = 256 * 1024;
    const int FLUSH_INTERVAL_SEC = 300;

    static string _path;
    static readonly Dictionary<string, int> _counts = new Dictionary<string, int>();
    static readonly Dictionary<string, DateTime> _firstSeen = new Dictionary<string, DateTime>();
    static readonly Dictionary<string, DateTime> _lastFlush = new Dictionary<string, DateTime>();
    static readonly object _gate = new object();

    static string LogPath
    {
        get
        {
            if (_path == null) _path = Path.Combine(Boot.DataDir, "hwbar.log");
            return _path;
        }
    }

    public static void Error(string category, Exception ex)
    {
        Note(category, ex.GetType().Name + ": " + Mask(ex.Message));
    }

    public static void Error(string category, string message)
    {
        Note(category, Mask(message));
    }

    // Oturum isareti: acilista ve DUZGUN kapanista birer satir. Tekillestirmeden
    // GECMEZ (dogrudan Append) -- ayni gun iki kez baslarsa ikincisi de gorunmeli.
    //
    // Neden gerekli: gunluk yalniz HATA yazsaydi, bos bir dosya "hic hata olmadi" ile
    // "gunluk hic calismadi"yi ayirt ettirmezdi. Ayrica "start" satiri var ama "exit"
    // satiri yoksa surec DUZGUN KAPANMAMIS demektir (cokme, Gorev Yoneticisi, devralma) --
    // birkac gunluk toplamada aranacak ilk sey bu.
    public static void Session(string what)
    {
        lock (_gate) { Append("[session] " + what); }
    }

    public static string StartLine()
    {
        string s = "start " + Diag.Version() +
                   (Sensors.IsStoreBuild ? " [Store]" : " [Pro]") +
                   " admin=" + Diag.IsAdmin() +
                   " os=" + Environment.OSVersion.Version;
        try { s += " dpi=" + SystemInformation.SmallIconSize.Width + "px"; }
        catch { }
        return s;
    }

    static void Note(string category, string message)
    {
        string key = category + "|" + message;
        DateTime now = DateTime.Now;
        lock (_gate)
        {
            int count;
            _counts.TryGetValue(key, out count);
            count++;
            _counts[key] = count;

            if (count == 1)
            {
                _firstSeen[key] = now;
                _lastFlush[key] = now;
                Append("[" + category + "] " + message);
                return;
            }

            DateTime lastFlush;
            _lastFlush.TryGetValue(key, out lastFlush);
            if ((now - lastFlush).TotalSeconds >= FLUSH_INTERVAL_SEC)
            {
                _lastFlush[key] = now;
                Append("[" + category + "] " + message + " (x" + count +
                    ", ilk gorulme " +
                    _firstSeen[key].ToString("HH:mm:ss", CultureInfo.InvariantCulture) + ")");
            }
        }
    }

    static void Append(string line)
    {
        try
        {
            string stamped = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                " " + line + Environment.NewLine;
            File.AppendAllText(LogPath, stamped);
            Trim();
        }
        catch { /* tani yazimi urunun onune gecmez */ }
    }

    static void Trim()
    {
        try
        {
            FileInfo fi = new FileInfo(LogPath);
            if (!fi.Exists || fi.Length <= CAP_BYTES) return;
            string[] lines = File.ReadAllLines(LogPath);
            int keep = lines.Length / 2;
            if (keep < 1) keep = 1;
            if (keep >= lines.Length) return;
            string[] tail = new string[keep];
            Array.Copy(lines, lines.Length - keep, tail, 0, keep);
            File.WriteAllLines(LogPath, tail);
        }
        catch { }
    }

    static string Mask(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        try
        {
            string user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && s.IndexOf(user, StringComparison.OrdinalIgnoreCase) >= 0)
                s = s.Replace(user, "<kullanici>");
        }
        catch { }
        return s;
    }

    // Dokum penceresi/konsolu icin: son maxChars karakter (dosyanin tamami degil --
    // buyuk bir log donen bir metin kutusunu yavaslatmasin).
    public static string ReadTail(int maxChars)
    {
        try
        {
            if (!File.Exists(LogPath)) return null;
            string s = File.ReadAllText(LogPath);
            if (s.Length == 0) return null;
            if (s.Length > maxChars) s = s.Substring(s.Length - maxChars);
            return s;
        }
        catch { return null; }
    }
}

static class Diag
{
    public static string Version()
    {
        try { return Assembly.GetExecutingAssembly().GetName().Version.ToString(); }
        catch { return "?"; }
    }

    public static bool IsAdmin()
    {
        try
        {
            System.Security.Principal.WindowsPrincipal p =
                new System.Security.Principal.WindowsPrincipal(
                    System.Security.Principal.WindowsIdentity.GetCurrent());
            return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    // 2 = HVCI calisiyor (cekirdek sensor surucusu engellenir)
    public static string HvciState()
    {
        try
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\DeviceGuard",
                "SELECT SecurityServicesRunning FROM Win32_DeviceGuard"))
            {
                foreach (ManagementObject o in s.Get())
                {
                    uint[] running = o["SecurityServicesRunning"] as uint[];
                    if (running == null) continue;
                    foreach (uint v in running) if (v == 2) return T.S("ON", "ACIK");
                    return T.S("off", "kapali");
                }
            }
        }
        catch (Exception ex) { return T.S("unreadable (", "okunamadi (") + ex.GetType().Name + ")"; }
        return T.S("unknown", "bilinmiyor");
    }
}

// ---------------------------------------------------------------- sensor katmani
// ---------------------------------------------------------------- sensor sozlesmesi
// Iki arka uc var ve ayni sozlesmeyi uygular:
//   ProReader   (varsayilan) - LibreHardwareMonitorLib + cekirdek surucusu, YONETICI ister.
//                              CPU sicakligi ancak bu yolda okunur.
//   StoreReader (-define:STORE) - surucusuz, yonetici gerektirmez. Microsoft Store
//                              MSIX paketi surucu TASIYAMAZ ve yukseltme ISTEYEMEZ
//                              (dogrulandi 2026-08-08), o yuzden CPU sicakligi YOKTUR.
//
// FAN DEVRI URUNDE YOK (2026-08-09'da kaldirildi). Sebep olculdu: NVIDIA tarafi
// fan.speed'i hic yayinlamiyor ([N/A]), CPU/sistem fani ise gomulu denetleyiciye
// bagli ve URETICIYE OZEL -- dizustulerin cogunda hic gelmiyor. Store yapisinda
// zaten mimari olarak imkansiz. Her makinede tutmayan bir metrik urun vaadi olamaz.

interface ISensorReader : IDisposable
{
    Readings Read();
    string Dump();
}

static class Sensors
{
    public static ISensorReader Create()
    {
#if STORE
        return new StoreReader();
#else
        return new ProReader();
#endif
    }

    public static bool IsStoreBuild
    {
        get
        {
#if STORE
            return true;
#else
            return false;
#endif
        }
    }
}

class Readings
{
    public float? CpuLoad, CpuTemp, GpuLoad, GpuTemp, RamPct, RamUsedGb, RamTotalGb;
    public string CpuName = "CPU", GpuName = "GPU";
    public string CpuTempSource = "none";   // "package" | "acpi" | "none"

    // KISILMA (throttling) -- 2026-08-13'te eklendi. Sicaklik SONUCTUR, kullanicinin
    // hissettigi sey degil; hissedilen sey yonganin istedigi frekansi VEREMEMESI.
    // Olculdu (bu makine, i7-10750H): %98-100 yukte sicaklik 95 C ama frekans orani
    // %129-133 => yonga nominalin UZERINDE kosuyor, kisilma YOK. Yani 95 C burada
    // ariza degil tasarim noktasi (TjMax 100), asil olculmesi gereken bu oran.
    //
    // CpuThrottlePct = 100 - CpuFreqRatio, ama YALNIZ yuk esigin uzerindeyken.
    // Bos makinede cekirdekler bilerek yavaslar (oran dusuk) -- gecit olmadan bu
    // "kisilma" sanilirdi. Yuk dusukken deger NULL, cunku olcum yok demek dogru:
    // Alarm null'i "esigin altinda" saymaz, durumu sifirlar (kisit 5).
    public float? CpuFreqRatio;      // gercek / nominal frekans, %
    public float? CpuThrottlePct;    // 100 - oran (yuk gecidi acikken), %

    // Yonganin KENDI bildirdigi sinir. Mutlak bir esik yazmak PC'den PC'ye yanlis
    // olur; donanim soyluyorsa ondan alinir.
    // Olculdu: LHM "Distance to TjMax" + cekirdek sicakligi => bu makinede 100 C.
    public float? CpuTjMax = null;   // Store yapisinda hic atanmaz (CS0649 susar)
}


// ---------------------------------------------------------------- kisilma olcumu
// Frekans orani = gercek / nominal saat. Windows'un "% Processor Performance"
// sayaci bunu dogrudan verir ve SURUCU ISTEMEZ -- yani Pro'da da Store'da da ayni
// kod calisir (kisit 4 ihlal edilmiyor, StoreReader zaten PerformanceCounter
// kullaniyor). Bu yuzden iki arka uca da bu tek sinif hizmet ediyor.
//
// Neden mutlak sicaklik yerine oran: oran MAKINEDEN BAGIMSIZ. %100 her yongada
// "istedigi frekansi aliyor" demek; 95 C ise bir yongada normal, digerinde arizadir.
// Olculdu (2026-08-13, i7-10750H nominal 2592 MHz): yuk %98-100 iken oran %129-133,
// 20 ornekte bir kez bile %100 altina inmedi.
static class Throttle
{
    // Yuk gecidi: bunun ALTINDA olcum "kisilma" sayilmaz. Bos makinede cekirdekler
    // bilerek yavaslar (oran %30'a kadar duser) ve gecit olmasa her bos an alarm
    // uretirdi. Kisilma tanimi geregi YUK ALTINDA anlamlidir.
    public const float LOAD_GATE = 80f;

    static PerformanceCounter _perf;
    static bool _failed;

    public static void Fill(Readings r)
    {
        if (_failed) return;
        try
        {
            if (_perf == null)
            {
                _perf = new PerformanceCounter(
                    "Processor Information", "% Processor Performance", "_Total");
                _perf.NextValue();      // ilk okuma daima 0
                return;                 // ilk turda deger yok -- uydurma yerine null
            }
            float ratio = _perf.NextValue();
            if (ratio <= 0) return;     // sayac hazir degil
            r.CpuFreqRatio = ratio;

            // Yuk yoksa ya da dusukse KISILMA OLCUMU YOK (null). "0 kisilma" yazmak
            // yanlis olurdu: bos makinede oran zaten dusuk, kisilma oldugu icin degil.
            if (r.CpuLoad.HasValue && r.CpuLoad.Value >= LOAD_GATE)
            {
                float t = 100f - ratio;
                r.CpuThrottlePct = t < 0 ? 0f : t;
            }
        }
        catch (Exception ex)
        {
            // Perf sayaclari bozuk/kapali olabilen makineler var; urun bu durumda
            // kisilma alarmini kaybeder ama calismaya devam eder ("D basamagi").
            _failed = true;
            Log.Error("throttle", ex);
        }
    }
}


// ---------------------------------------------------------------- acilista baslatma
// Kayit defteri Run anahtari yonetici gerektiren exe'yi sessizce baslatamaz (UAC istemi cikar);
// bu yuzden en yuksek yetkiyle calisan bir Zamanlanmis Gorev kullaniyoruz.
//
// GOREV /XML ILE KURULUR, "schtasks /Create /SC ONLOGON" ILE DEGIL. Sebep olculdu
// (2026-08-22): duz /Create gorevi Task Scheduler'in GUC VARSAYILANLARIYLA yazar --
// <StopIfGoingOnBatteries>true</StopIfGoingOnBatteries>. Dizustunde uyku/priz cikisi
// "pile gecti" sayilir ve Zamanlayici sureci SESSIZCE OLDURUR: ne OnFormClosing kosar
// (tepsi ikonlari kalir), ne gunluge "exit" yazilir, ne de ONLOGON tetigi uyanista
// yeniden ateslenir (oturum zaten acik) => uygulama bir daha GERI GELMEZ.
// Olcum: hwbar.log 2026-08-21 10:15 "start", 22:01'e kadar satir var, "exit" YOK,
// surec ertesi gun yok; gorev XML'i yukaridaki bayragi true gosterdi.
// Ayrica <ExecutionTimeLimit> atlanirsa varsayilan PT72H'dir ve gorev 3 gunde bir
// oldurulur -- PT0S (sinirsiz) veriliyor.
static class Startup
{
    const string TASK = "HWBar";

    public static bool IsEnabled()
    {
        try
        {
            Process p = Run("/Query /TN " + TASK);
            p.WaitForExit(4000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public static string Set(bool on)
    {
        try
        {
            Process p;
            string xml = null;
            if (on)
            {
                xml = Path.Combine(Path.GetTempPath(), "hwbar-task.xml");
                // schtasks /XML dosyayi UTF-16 bekler; UTF-8 ile "invalid XML" doner.
                File.WriteAllText(xml, TaskXml(Application.ExecutablePath), Encoding.Unicode);
                p = Run("/Create /TN " + TASK + " /XML \"" + xml + "\" /F");
            }
            else p = Run("/Delete /TN " + TASK + " /F");

            string err = p.StandardError.ReadToEnd();
            p.WaitForExit(8000);
            if (xml != null) { try { File.Delete(xml); } catch { } }
            if (p.ExitCode != 0) return T.S("schtasks failed (","schtasks basarisiz (") + p.ExitCode + "): " + err;
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // Eski surumlerin yazdigi gorevler pil bayragiyla duruyor ve kullanici ayara hic
    // dokunmadikca duzelmezdi. Acilista bir kez bakilir; yalnizca BOZUKSA yeniden
    // yazilir (dogru gorevde hicbir sey yapilmaz, schtasks cagrilmaz bile).
    public static void Repair()
    {
        try
        {
            Process p = Run("/Query /TN " + TASK + " /XML");
            string xml = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            if (p.ExitCode != 0) return;                 // gorev yok - islenecek sey yok
            if (xml.IndexOf("<StopIfGoingOnBatteries>true", StringComparison.OrdinalIgnoreCase) < 0 &&
                xml.IndexOf("<DisallowStartIfOnBatteries>true", StringComparison.OrdinalIgnoreCase) < 0 &&
                xml.IndexOf("<ExecutionTimeLimit>PT0S", StringComparison.OrdinalIgnoreCase) >= 0) return;
            string err = Set(true);
            Log.Session(err == null ? "startup-task onarildi (pil/sure bayraklari)"
                                    : "startup-task onarilamadi: " + err);
        }
        catch (Exception ex) { Log.Error("startup-repair", ex); }
    }

    // Gorev tanimi. Duz /Create'in veremedigi uc alan burada: pil bayraklari false,
    // sure siniri PT0S. LogonType/RunLevel duz /Create ile ayni (InteractiveToken +
    // HighestAvailable) - yani UAC istemi yine cikmaz.
    static string TaskXml(string exe)
    {
        StringBuilder b = new StringBuilder();
        b.AppendLine("<?xml version=" + Q("1.0") + " encoding=" + Q("UTF-16") + "?>");
        b.AppendLine("<Task version=" + Q("1.2") + " xmlns=" + Q("http://schemas.microsoft.com/windows/2004/02/mit/task") + ">");
        b.AppendLine("  <RegistrationInfo><Author>HWBar</Author></RegistrationInfo>");
        b.AppendLine("  <Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers>");
        b.AppendLine("  <Principals><Principal id=" + Q("Author") + ">");
        b.AppendLine("    <UserId>" + Xml(System.Security.Principal.WindowsIdentity.GetCurrent().User.Value) + "</UserId>");
        b.AppendLine("    <LogonType>InteractiveToken</LogonType>");
        b.AppendLine("    <RunLevel>HighestAvailable</RunLevel>");
        b.AppendLine("  </Principal></Principals>");
        b.AppendLine("  <Settings>");
        b.AppendLine("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
        b.AppendLine("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
        b.AppendLine("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>");
        b.AppendLine("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
        b.AppendLine("    <RunOnlyIfIdle>false</RunOnlyIfIdle>");
        b.AppendLine("    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>");
        b.AppendLine("    <StartWhenAvailable>true</StartWhenAvailable>");
        b.AppendLine("    <Enabled>true</Enabled>");
        b.AppendLine("  </Settings>");
        b.AppendLine("  <Actions Context=" + Q("Author") + "><Exec><Command>" + Xml(exe) + "</Command></Exec></Actions>");
        b.AppendLine("</Task>");
        return b.ToString();
    }

    static string Q(string s) { return "\"" + s + "\""; }

    static string Xml(string s)
    {
        return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    static Process Run(string args)
    {
        ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", args);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        return Process.Start(psi);
    }
}
