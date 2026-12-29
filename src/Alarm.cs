// HWBar alarm katmani: bir metrik esigi asip ORADA KALIRSA sesli uyari.
//
// Neden bu kadar durum var (2026-08-09) -- ucu de gerekli, biri eksik olursa
// alarm ya spam yapar ya kacirir:
//
//   BEKLEME (dwell)  Ciplak "esik asildi -> ot" her saniye oter; 1 saniyelik
//                    ani sicrama alarm degildir. Deger esikte KESINTISIZ N
//                    saniye kalmali (varsayilan 5).
//   HISTEREZIS       Bekleme tek basina yetmez: esigin tam sinirinda deger
//                    94,9 / 95,1 diye ziplayinca alarm surekli yeniden kurulur.
//                    Alarm ancak deger esigin 3 birim ALTINA dustukten sonra
//                    yeniden kurulur. Sabit, ayari yok.
//   TEKRAR           Bir kez otup susmak da yanlis: kullanici o an masada
//                    olmayabilir. Hala esigin ustundeyse N saniyede bir tekrar
//                    oter (varsayilan 300 = 5 dk; 0 = tekrar yok).
//
// Ses bellekte URETILIR: kisa, zarfli sinus. Console.Beep KULLANILMAZ (kare
// dalga, DOS sesi) ve diske WAV konmaz -- "tek dosya, kurulum yok" iddiasi
// korunmali. Maliyet ~0 byte; System.Media System.dll'de.
//
// Store yapisinda CPU sicakligi YOK (surucu tasinamaz) -- CPU sicaklik alarmi
// orada hicbir zaman atesleme yapmaz, cunku deger null gelir ve null "esik
// asilmadi" demek DEGIL, "olcum yok" demektir: alarm sessizce kapali kalir.
// KISILMA alarmi ise iki yapida da calisir (bkz. Throttle).

using System;
using System.IO;
using System.Media;

class AlarmConfig
{
    // THROTTLE (8) 2026-08-13'te SONA eklendi. Deger kumesi buyudu; eski cfg'ler
    // (maske <= 7) oldugu gibi okunur ve maske REDDEDILMEZ, maskelenir (kisit 6).
    public const int CPU_TEMP = 1, GPU_TEMP = 2, RAM_PCT = 4, THROTTLE = 8;
    public const int ALL = CPU_TEMP | GPU_TEMP | RAM_PCT | THROTTLE;

    // Varsayilan KAPALI. Habersiz oten bir durum cubugu ilk is kaldirilir;
    // alarm kullanicinin acikca actigi bir sey olmali.
    public int Mask;

    // ESIKLER -- "endustri standardi" bir SAYI yoktur; standart olan sey esigin
    // NEREDEN geldigidir: yonga kendi sinirini bildirir, biz ona gore seceriz.
    // Olculdu 2026-08-13 (i7-10750H + NVIDIA, bu makine):
    //
    //   CPU TjMax .................. 100 C   (LHM "Distance to TjMax")
    //   GPU Hedef sicaklik .......... 87 C   (NVML GPU Target Temperature)
    //   GPU Yavaslama (slowdown) .... 95 C   (NVML -- kart burada frekans dusurur)
    //   GPU Kapanma ................ 100 C   (NVML)
    //
    // Buradan:
    //   CpuTemp 98 = TjMax - 2. Eski deger 95'ti ve YANLISTI: bu yonga tam yukte
    //     zaten 95'te calisir (tasarim noktasi), yani alarm normal calismayi haber
    //     veriyordu -- gunlukte 6 saatte 21 atesleme. TjMax okunabiliyorsa deger
    //     ondan TURETILIR (bkz. ApplyRecommended).
    //   GpuTemp 93 = yavaslama esiginin iki derece altinda. Eski deger 88'di ve
    //     kartin KENDI hedefi 87 -- kart tasarlandigi sicakliga gelince oterdi.
    //   RamPct 92: donanimin bildirdigi bir sinir YOK, konfor secimi (kaynaksiz).
    public int CpuTemp = 98;    // 60..105
    public int GpuTemp = 93;    // 50..100
    public int RamPct = 92;     // 50..99

    // Kisilma esigi: frekans orani nominalin bu kadar YUZDE altina duserse.
    // Varsayilan 10 => oran %90'in altina inince. Neden 0 degil: turbo'nun kisa
    // dalgalanmalari %1-2 oynatir, o kisilma degil gurultudur.
    public int ThrottlePct = 10;   // 2..50

    // Varsayilanlar 2026-08-09'da 3 sn / 60 sn'den 5 sn / 5 dk'ya cekildi:
    // 3 saniye kisa bir yuk sicramasini hala alarm sayiyordu, 60 saniyede bir
    // tekrar ise "uyari" degil taciz gibi geliyordu. Ikisi de ayardan degistirilir.
    public int DwellSec = 5;    // 1..60
    public int RepeatSec = 300; // 0..600  (0 = tekrar yok)

    // TEK SEFERLIK (2026-08-13, kullanici istegi). "Tekrar = 0" bunu VERMIYORDU:
    // deger histerezisin altina dusup tekrar cikinca alarm yeniden kurulur ve
    // yeni bir yukselis olarak yine oter. Olculdu (hwbar.log, 2026-08-13):
    // esik 95, tekrar 600 sn iken 12:04-18:07 arasi 21 atesleme, en kisa aralik
    // 761 sn -- yani tekrar tabani calisiyordu, ateslemeleri ureten YENIDEN
    // KURULMAYDI. Once = true iken bir metrik oturum basina BIR KEZ oter.
    public bool Once;

    // Alarm sesi (0..Tone.COUNT-1). VARSAYILAN 2 = Ping (karar 2026-08-13,
    // kullanici istegi): tek kisa tiz vurus, alti ses icinde en az rahatsiz
    // edeni. Ses TARIFLERININ sirasi degismedi -- 0 hala eski iki notali ses ve
    // byte'i byte'ina korunuyor; degisen yalnizca hangisinin secili GELDIGI.
    // Sirayi degistirip Ping'i 0 yapmak yanlis olurdu: cfg'de saklanan sey bu
    // sayidir, kaydirmak eski dosyalarin sesini sessizce degistirirdi.
    public int Sound = 2;

    public const int THR_MIN = 2, THR_MAX = 50;
    public const int CPU_MIN = 60, CPU_MAX = 105;
    public const int GPU_MIN = 50, GPU_MAX = 100;
    public const int RAM_MIN = 50, RAM_MAX = 99;
    public const int DWELL_MIN = 1, DWELL_MAX = 60;
    public const int REPEAT_MIN = 0, REPEAT_MAX = 600;

    public int Threshold(int kind)
    {
        if (kind == CPU_TEMP) return CpuTemp;
        if (kind == GPU_TEMP) return GpuTemp;
        if (kind == THROTTLE) return ThrottlePct;
        return RamPct;
    }

    public void SetThreshold(int kind, int v)
    {
        if (kind == CPU_TEMP) CpuTemp = Clamp(v, CPU_MIN, CPU_MAX);
        else if (kind == GPU_TEMP) GpuTemp = Clamp(v, GPU_MIN, GPU_MAX);
        else if (kind == THROTTLE) ThrottlePct = Clamp(v, THR_MIN, THR_MAX);
        else RamPct = Clamp(v, RAM_MIN, RAM_MAX);
    }

    // Onerilen degerleri uygular. Donanim kendi sinirini bildiriyorsa ONDAN
    // turetir; bildirmiyorsa sabit varsayilana duser ve UYDURMAZ.
    public void ApplyRecommended(Readings r)
    {
        if (r != null && r.CpuTjMax.HasValue)
        {
            int tj = (int)Math.Round(r.CpuTjMax.Value);
            // TjMax - 2: yonga oraya degdiginde zaten kisiliyor demektir, alarm
            // birkac derece once haber versin. TjMax'in KENDISINI esik yapmak
            // "kisilma basladi" ile ayni ani bildirirdi -- o is kisilma alarminin.
            CpuTemp = Clamp(tj - 2, CPU_MIN, CPU_MAX);
        }
        else CpuTemp = 98;

        // GPU yavaslama esigi urun kodunda HENUZ OKUNMUYOR (NVML
        // nvmlDeviceGetTemperatureThreshold yazilmadi) -- 93, bu makinede
        // olculen 95'in iki derece altinda. Baska bir kartta yanlis olabilir;
        // okunur hale gelince buraya da turetme girmeli.
        GpuTemp = 93;
        RamPct = 92;
        ThrottlePct = 10;
        DwellSec = 5;
    }

    public static int Clamp(int v, int lo, int hi)
    {
        if (v < lo) return lo;
        if (v > hi) return hi;
        return v;
    }
}

class Alarm
{
    // Birim metrige gore degisir (derece / yuzde) ama ikisinde de 3 makul:
    // termal gurultu ~1-2 derece, RAM yuzdesi de o mertebede oynar.
    public const float HYSTERESIS = 3f;

    class State
    {
        public bool Over;          // su an esigin ustunde mi
        public DateTime Since;     // ustune ne zaman cikti (bekleme buradan sayilir)
        public bool Armed = true;  // alarm kurulu mu (false = bu yukselis icin otuldu)
        public DateTime LastFire;

        // Tek seferlik kipte "bu metrik otti, bitti". Armed'DAN AYRI olmak
        // ZORUNDA: Armed sensor null gelince sifirlaniyor (asagida), bir sensor
        // boslugu tek-seferlik alarmi yeniden kurardi. Spent yalnizca kullanici
        // ayara dokununca temizlenir (Rearm).
        public bool Spent;
    }

    readonly State _cpu = new State();
    readonly State _gpu = new State();
    readonly State _ram = new State();
    readonly State _thr = new State();

    DateTime _mutedUntil = DateTime.MinValue;

    public bool IsMuted { get { return DateTime.UtcNow < _mutedUntil; } }

    public void Mute(int minutes)
    {
        _mutedUntil = DateTime.UtcNow.AddMinutes(minutes);
    }

    public void Unmute() { _mutedUntil = DateTime.MinValue; Rearm(); }

    // Tek seferlik kipte harcanmis alarmlari geri kurar. Ayar penceresinde alarma
    // dair BIR SEY degistirildiginde cagrilir: kullanici esigi/anahtari elliyorsa
    // niyeti "bunu yeniden izle" demektir. Bekleme sayaci da sifirlanir, yoksa
    // esigin ustunde gecen eski sure yeni ayara sayilirdi.
    public void Rearm()
    {
        Reset(_cpu); Reset(_gpu); Reset(_ram); Reset(_thr);
    }

    static void Reset(State s)
    {
        s.Spent = false; s.Armed = true; s.Over = false;
    }

    // Saniyede bir cagrilir. Birden fazla metrik ayni anda atesleme yapsa bile
    // ses BIR KEZ calinir -- ust uste binen bipler uyari degil gurultudur.
    //
    // Donen deger: bu turda atesleme OLDU mu (susturulmus olsa bile). Yalniz
    // cagiran icin degil, olculebilirlik icin de var -- alarm zamanlamasi ancak
    // boyle sinanabiliyor (otomatik test yok).
    public bool Evaluate(Readings r, AlarmConfig c)
    {
        if (c == null) return false;
        bool fire = false;
        if (Step(_cpu, (c.Mask & AlarmConfig.CPU_TEMP) != 0, r.CpuTemp, c.CpuTemp, c))
        { fire = true; LogFire("CPU", r.CpuTemp, c.CpuTemp); }
        if (Step(_gpu, (c.Mask & AlarmConfig.GPU_TEMP) != 0, r.GpuTemp, c.GpuTemp, c))
        { fire = true; LogFire("GPU", r.GpuTemp, c.GpuTemp); }
        if (Step(_ram, (c.Mask & AlarmConfig.RAM_PCT) != 0, r.RamPct, c.RamPct, c))
        { fire = true; LogFire("RAM", r.RamPct, c.RamPct); }
        // KISILMA: sicaklik gibi degil, YONGANIN VEREMEDIGI performans. Deger
        // "100 - frekans orani" ve yalniz yuk gecidi acikken doludur (bkz.
        // Throttle.Fill) -- bos makinede null gelir, alarm da sifirlanir.
        if (Step(_thr, (c.Mask & AlarmConfig.THROTTLE) != 0, r.CpuThrottlePct,
                 c.ThrottlePct, c))
        { fire = true; LogFire("THROTTLE", r.CpuThrottlePct, c.ThrottlePct); }

        if (fire && !IsMuted) Tone.Play(c.Sound);
        return fire;
    }

    // Atesleme HATA DEGIL ama gunluge girer: "alarm niye otuyor" sorusunun tek
    // kanitlanabilir cevabi bu satirlar. Tekillestirmeden GECMEZ (Log.Session),
    // cunku aranan sey tam olarak ateslemeler ARASINDAKI SURE.
    static void LogFire(string metric, float? v, int threshold)
    {
        string val = v.HasValue
            ? v.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
            : "--";
        Log.Session("alarm " + metric + " " + val + " >= " + threshold);
    }

    static bool Step(State s, bool on, float? v, int threshold, AlarmConfig c)
    {
        // Kapali ya da OLCUM YOK: durumu sifirla. null'i "esigin altinda" saymak
        // yanlis olurdu -- sensor geri geldiginde alarmin yeniden kurulmasi dogru.
        if (!on || !v.HasValue)
        {
            s.Over = false; s.Armed = true;
            return false;
        }

        // Tek seferlik kipte otmus alarm sessizdir. Kontrol Armed'dan AYRI ve
        // ONCE: yukaridaki null dali Armed'i geri kuruyor, Spent'e dokunmuyor.
        if (c.Once && s.Spent) return false;

        DateTime now = DateTime.UtcNow;
        float val = v.Value;
        bool want = false;

        if (val >= threshold)
        {
            if (!s.Over) { s.Over = true; s.Since = now; }
            if (s.Armed)
            {
                if ((now - s.Since).TotalSeconds + 0.001 >= c.DwellSec)
                {
                    s.Armed = false;
                    want = true;
                }
            }
            else if (!c.Once && c.RepeatSec > 0 &&
                     (now - s.LastFire).TotalSeconds >= c.RepeatSec)
            {
                want = true;
            }
        }
        // Esik ile esik-histerezis ARASI olu bolge: ne yeniden kurulur ne oter.
        // Tek seferlik kipte yeniden kurma HIC yok -- ateslemeleri asil ureten
        // yol buydu (bkz. AlarmConfig.Once).
        else if (val <= threshold - HYSTERESIS)
        {
            s.Over = false;
            if (!c.Once) s.Armed = true;
        }

        if (!want) return false;

        // TEKRAR SURESI = IKI SES ARASINDAKI EN KISA SURE (duzeltme 2026-08-11).
        //
        // Eskiden RepeatSec yalnizca "deger esigin USTUNDE KALMAYA devam ederse"
        // yolunu sinirliyordu. Deger histerezisin altina dusup tekrar cikinca alarm
        // YENIDEN KURULUYOR ve sadece DwellSec bekleyip yine otuyordu -- RepeatSec
        // tamamen atlaniyordu.
        //
        // OLCULDU (2026-08-11, scratchpad\AlarmProbe.exe, urun kodunu derleyerek):
        // GPU 90 (8 sn) <-> 84 (4 sn) salinimi, esik 88, dwell 5, repeat 300 =>
        // 60 saniyede 5 atesleme, aralik 12,1 sn.
        //
        // TEK SEFERLIK kipte bu taban UYGULANMAZ ve uygulanmamali: spam korumasi
        // orada Spent'ten geliyor (metrik basina en fazla bir ses), taban ise
        // arayuzde SOLUK duran bir sayiya bagli kalirdi. Olculdu (AlarmProbe [3],
        // 2026-08-13): kullanici ayari degistirip Rearm ettikten sonra alarm,
        // ONCEKI ateslemenin uzerinden 600 sn gecmedigi icin sessiz kaliyordu.
        //
        // RepeatSec = 0 ("bir kez") bu tabana girmez: kullanici acikca tekrar
        // istemiyor demektir ve her yeni yukselis ayri bir olaydir.
        if (!c.Once && c.RepeatSec > 0 && s.LastFire != DateTime.MinValue &&
            (now - s.LastFire).TotalSeconds < c.RepeatSec)
            return false;

        s.LastFire = now;
        if (c.Once) s.Spent = true;
        return true;
    }
}

// Bir sesin tarifi: nota dizisi + zarf + tepe genlik. Tarif VERI, kod degil --
// yeni ses eklemek SPECS dizisine bir satir yazmaktir.
class ToneSpec
{
    public readonly int[] Freq;     // Hz
    public readonly int[] DurMs;    // her notanin suresi
    public readonly int GapMs;      // notalar ARASI sessizlik
    public readonly int AtkMs;      // acilis
    public readonly int RelMs;      // kapanis
    public readonly double Peak;    // 0..1

    public ToneSpec(int[] freq, int[] durMs, int gapMs, int atkMs, int relMs, double peak)
    {
        Freq = freq; DurMs = durMs; GapMs = gapMs;
        AtkMs = atkMs; RelMs = relMs; Peak = peak;
    }
}

// Bellekte uretilen uyari sesleri. Zarf SART: zarfsiz sinus baslangicta "tik"
// sesi verir.
//
// SES SEVIYESI: burada mutlak bir seviye YOK ve olmamali. SoundPlayer ->
// PlaySound, sesi Windows karistiricisinda HWBar.exe oturumu olarak calar;
// duyulan seviye ana ses seviyesiyle olceklenir. Buradaki Peak yalnizca
// TEPE PAYIDIR (0,32 = -10 dBFS), yani ses zaten "%100" degil: sistem sesi
// kisilinca alarm da kisilir. Kendi seviye ayarimizi eklemek sistemi ikinci
// kez bolerdi, o yuzden yok.
static class Tone
{
    // Ses TARIFLERI. Sira cfg'de saklanan sayidir -- ARAYA EKLEME, SONA EKLE:
    // 0 eski kullanicinin duydugu ses ve oyle kalmali (byte'i byte'ina ayni:
    // 13.141 ornek / 26.282 bayt veri, tepe 10485).
    static readonly ToneSpec[] SPECS = new ToneSpec[] {
        // 0 Cift nota (A5 -> E6) -- 2026-08-09'dan beri kullanilan ses
        new ToneSpec(new int[] { 880, 1319 }, new int[] { 110, 170 }, 18, 6, 30, 0.32),
        // 1 Yumusak: tek alcak nota, yavas acilis -- gece/sessiz ortam
        new ToneSpec(new int[] { 587 }, new int[] { 320 }, 0, 45, 150, 0.26),
        // 2 Ping: tek kisa tiz vurus -- en az rahatsiz eden (VARSAYILAN)
        new ToneSpec(new int[] { 1568 }, new int[] { 110 }, 0, 4, 80, 0.28),
        // 3 Yukselen: uc nota tirmanir -- "bir sey artiyor" hissi
        new ToneSpec(new int[] { 659, 880, 1175 }, new int[] { 80, 80, 150 }, 12, 5, 40, 0.30),
        // 4 Alcalan: uc nota iner -- yukselenden ayirt edilebilsin diye ters
        new ToneSpec(new int[] { 1175, 880, 659 }, new int[] { 80, 80, 180 }, 12, 5, 50, 0.30),
        // 5 Nabiz: ayni nota uc kisa vurus -- gurultulu ortamda en cok fark edilen
        new ToneSpec(new int[] { 988, 988, 988 }, new int[] { 70, 70, 70 }, 60, 4, 30, 0.30)
    };

    public static int COUNT { get { return SPECS.Length; } }

    // Arayuzde tek tikla secilen etiketler. Kisa tutuldu: alti hap yan yana
    // ayar sayfasina sigmali (sayfa ici genislik 478 px).
    public static string Name(int index)
    {
        switch (Clamp(index))
        {
            case 1: return T.S("Soft", "Yumusak");
            case 2: return T.S("Ping", "Ping");
            case 3: return T.S("Rising", "Yukselen");
            case 4: return T.S("Falling", "Alcalan");
            case 5: return T.S("Pulse", "Nabiz");
            default: return T.S("Two-tone", "Cift nota");
        }
    }

    // Her ses bir kez uretilip bellekte tutulur; sonraki calmalar cabuk.
    static readonly SoundPlayer[] _players = new SoundPlayer[SPECS.Length];
    static bool _failed;

    public static int Clamp(int index)
    {
        if (index < 0 || index >= SPECS.Length) return 0;
        return index;
    }

    public static void Play(int index)
    {
        try
        {
            if (_failed) return;
            int i = Clamp(index);
            if (_players[i] == null)
            {
                _players[i] = new SoundPlayer(Build(i));
                _players[i].Load();
            }
            _players[i].Play();     // arka planda calar, arayuzu bloklamaz
        }
        catch { _failed = true; }   // ses aygiti yoksa urun calismaya devam eder
    }

    // Uretilen sesi diske yazar (yalniz tani modunda cagrilir). Sebep: alarmin
    // DUYULDUGU baska turlu dogrulanamiyor -- kod calisti demek ses cikti demek
    // degil. Dokum kipinde cfg okunmadigi icin VARSAYILAN ses yazilir.
    public static string Save(string path)
    {
        try
        {
            MemoryStream ms = Build(0);
            File.WriteAllBytes(path, ms.ToArray());
            return path;
        }
        catch (Exception ex) { return "(" + ex.GetType().Name + ")"; }
    }

    const int RATE = 44100;

    static MemoryStream Build(int index)
    {
        ToneSpec t = SPECS[Clamp(index)];
        int[] freq = t.Freq;
        int[] durMs = t.DurMs;
        int gap = RATE * t.GapMs / 1000;

        // Sessizlik notalar ARASINA girer: n nota -> n-1 aralik. Eski kod tek
        // aralik icin yazilmisti; uc notali tariflerde bu yanlis olurdu.
        int total = gap * (freq.Length - 1);
        for (int i = 0; i < freq.Length; i++) total += RATE * durMs[i] / 1000;

        short[] pcm = new short[total];
        int p = 0;
        for (int i = 0; i < freq.Length; i++)
        {
            int n = RATE * durMs[i] / 1000;
            int atk = RATE * t.AtkMs / 1000;
            int rel = RATE * t.RelMs / 1000;
            if (atk < 1) atk = 1;
            if (rel < 1) rel = 1;
            for (int k = 0; k < n; k++)
            {
                double env = 1.0;
                if (k < atk) env = k / (double)atk;
                else if (k > n - rel) env = (n - k) / (double)rel;
                double s = Math.Sin(2.0 * Math.PI * freq[i] * k / (double)RATE);
                pcm[p++] = (short)(s * env * t.Peak * short.MaxValue);
            }
            if (i < freq.Length - 1) p += gap;   // aradaki sessizlik (dizi zaten sifir)
        }

        MemoryStream ms = new MemoryStream();
        BinaryWriter w = new BinaryWriter(ms);
        int dataBytes = pcm.Length * 2;
        w.Write(new char[] { 'R', 'I', 'F', 'F' });
        w.Write(36 + dataBytes);
        w.Write(new char[] { 'W', 'A', 'V', 'E' });
        w.Write(new char[] { 'f', 'm', 't', ' ' });
        w.Write(16);                 // fmt blok boyu
        w.Write((short)1);           // PCM
        w.Write((short)1);           // mono
        w.Write(RATE);
        w.Write(RATE * 2);           // byte/sn
        w.Write((short)2);           // blok hizalama
        w.Write((short)16);          // bit derinligi
        w.Write(new char[] { 'd', 'a', 't', 'a' });
        w.Write(dataBytes);
        for (int i = 0; i < pcm.Length; i++) w.Write(pcm[i]);
        w.Flush();
        ms.Position = 0;
        return ms;
    }
}
