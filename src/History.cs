// HWBar gecmis katmani -- HALKA TAMPON (ring buffer), sabit boyut.
//
// Neden halka: "1 haftadan eskisini sil" ayri bir temizlik isi DEGIL, veri
// yapisinin kendisi olmali. En eski ornegin uzerine yazilir; dosya/bellek
// buyumez, silme kodu yoktur, silinmeyi unutma hatasi da yoktur. RRDtool /
// Netdata / Prometheus'un yaptigi da budur.
//
// BU ASAMA (Faz 2, 2026-08-13): YALNIZ BELLEK, tek kademe -- 1 saniyede bir
// ornek, 1 saat geriye. Kullanicinin istedigi uc pencere (son 1 dk / 5 dk /
// 30 dk) bunun icinde kaliyor, yani ikinci bir kademeye gerek YOK.
// Maliyet: 6 seri x 3600 ornek x 4 bayt = 86 KB.
//
// Faz 3 (YAZILMADI): diske 1 dk/24 saat + 5 dk/7 gun kademeleri. Olculdu
// (2026-08-13): 7 seri icin toplam ~191 KB, sabit. Disk yazimi
// yapilmadigi surece surec yeniden baslayinca gecmis SIFIRLANIR -- bu
// bilincli bir eksiklik, gizli bir hata degil.
//
// OLCUM YOKSA float.NaN yazilir, 0 DEGIL (kisit 5). Sifir yazmak grafikte
// "sicaklik sifira dustu" diye okunurdu; NaN cizilmez, cizgi kesilir.

using System;

class History
{
    public const int S_CPU_LOAD = 0, S_CPU_TEMP = 1, S_GPU_LOAD = 2,
                     S_GPU_TEMP = 3, S_RAM = 4, S_THR = 5;
    public const int SERIES = 6;

    // 3600 = 1 saniyelik ornekle 1 saat. Kullanicinin en genis penceresi 30 dk,
    // yani iki katiyla calisiyoruz; pencereyi buyutmek isterse kod degismeden
    // 30 dk'nin otesi de var.
    public const int LEN = 3600;

    readonly float[][] _v = new float[SERIES][];
    int _count;      // yazilmis toplam ornek (LEN'de doyar)
    int _head;       // bir sonraki yazim yeri

    public History()
    {
        for (int i = 0; i < SERIES; i++) _v[i] = new float[LEN];
    }

    public int Count { get { return _count < LEN ? _count : LEN; } }

    public void Push(Readings r)
    {
        if (r == null) return;
        _v[S_CPU_LOAD][_head] = Val(r.CpuLoad);
        _v[S_CPU_TEMP][_head] = Val(r.CpuTemp);
        _v[S_GPU_LOAD][_head] = Val(r.GpuLoad);
        _v[S_GPU_TEMP][_head] = Val(r.GpuTemp);
        _v[S_RAM][_head] = Val(r.RamPct);
        _v[S_THR][_head] = Val(r.CpuThrottlePct);

        _head = (_head + 1) % LEN;
        if (_count < LEN) _count++;
    }

    static float Val(float? v) { return v.HasValue ? v.Value : float.NaN; }

    // Son "seconds" saniyeyi ESKIDEN YENIYE dondurur. Elde o kadar ornek yoksa
    // olan kadari doner -- eksigi doldurmak (or. sifirle) uydurma olurdu.
    public float[] Window(int series, int seconds)
    {
        if (series < 0 || series >= SERIES) return new float[0];
        int n = seconds;
        if (n > Count) n = Count;
        if (n <= 0) return new float[0];

        float[] outv = new float[n];
        int start = ((_head - n) % LEN + LEN) % LEN;
        for (int i = 0; i < n; i++) outv[i] = _v[series][(start + i) % LEN];
        return outv;
    }

    // Pencere ozeti. NaN'lar ATLANIR; hicbir gecerli ornek yoksa has=false doner
    // ve cagiran "--" yazar. Ortalama degil MIN/MAX da veriliyor: kullanicinin
    // istedigi buydu ("son 1 dk min/max, 5 dk max") ve ortalama tepe noktalarini
    // yutar -- kisa bir sicrama tam da gormek istenen sey.
    public bool Stats(int series, int seconds, out float min, out float max, out float last)
    {
        min = 0; max = 0; last = float.NaN;
        float[] w = Window(series, seconds);
        bool any = false;
        for (int i = 0; i < w.Length; i++)
        {
            float v = w[i];
            if (float.IsNaN(v)) continue;
            if (!any) { min = v; max = v; any = true; }
            else
            {
                if (v < min) min = v;
                if (v > max) max = v;
            }
            last = v;
        }
        return any;
    }

    // Seri adi ve birimi. Tepsi/cubuk ile AYNI dili konusmali, yeni isim uydurulmaz.
    public static string Name(int series)
    {
        switch (series)
        {
            case S_CPU_LOAD: return "CPU %";
            case S_CPU_TEMP: return "CPU " + (char)176;
            case S_GPU_LOAD: return "GPU %";
            case S_GPU_TEMP: return "GPU " + (char)176;
            case S_RAM: return "RAM %";
            default: return T.S("Throttle %", "Kisilma %");
        }
    }

    // Grafik rengi tepsi kimlik renginden gelir -- ayni metrik, ayni renk.
    public static System.Drawing.Color Color(int series)
    {
        switch (series)
        {
            case S_CPU_LOAD: return TrayTiles.MetricColor(TrayTiles.CPU_LOAD, false);
            case S_CPU_TEMP: return TrayTiles.MetricColor(TrayTiles.CPU_TEMP, false);
            case S_GPU_LOAD: return TrayTiles.MetricColor(TrayTiles.GPU_LOAD, false);
            case S_GPU_TEMP: return TrayTiles.MetricColor(TrayTiles.GPU_TEMP, false);
            case S_RAM: return TrayTiles.MetricColor(TrayTiles.RAM_LOAD, false);
            default: return TrayTiles.MetricColor(TrayTiles.THROTTLE, false);
        }
    }

    // Store yapisinda CPU sicakligi mimari olarak yok; seriyi listede birakmak
    // sonsuza kadar bos bir cizgi uretirdi (kisit 4 + 5).
    public static int[] Available()
    {
#if STORE
        return new int[] { S_CPU_LOAD, S_GPU_LOAD, S_GPU_TEMP, S_RAM, S_THR };
#else
        return new int[] { S_CPU_LOAD, S_CPU_TEMP, S_GPU_LOAD, S_GPU_TEMP, S_RAM, S_THR };
#endif
    }
}
