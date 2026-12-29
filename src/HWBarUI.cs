// HWBar arayuzu: cubuk cizimi (BarRenderer), katmanli pencere (BarForm),
// canli onizlemeli ayar penceresi (SettingsForm) ve sensor dokumu (DumpForm).
//
// Tasarim ilkesi: cubuk TEK bir cizim fonksiyonundan uretilir. Ayar penceresindeki
// onizlemeler ayni fonksiyonu cagirir -> onizleme "temsili" degil, birebir ayni sonuc.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// ---------------------------------------------------------------- gorunum ayarlari

class Style
{
    public int Layout = 1;          // 0 = tek satir, 1 = iki satir (minyatur, varsayilan)
    public int Tone;                // 0 = anlamli renk, 1..6 hazir ton, 99 = ozel
    public int CustomArgb = unchecked((int)0xFFE6EAF2);
    public int Outline = 1;         // 0 yok, 1 koyu golge, 2 acik golge
    // 0..255 arka plan koyulugu. VARSAYILAN 0 DEGIL (karar 2026-08-13): tamamen
    // saydam cubuk, arkasinda ne varsa onun uzerine yaziyordu -- masaustu ikonu
    // dogrudan "CPU 100%" yazisinin icinden geciyordu (olculdu, ekran goruntusu).
    // Kontur tek basina yetmiyor. 96 = %38 siyah: hala saydam ("ince, saydam serit"
    // iddiasi duruyor) ama metin her zemin uzerinde okunuyor.
    // Mevcut kullanicilar ETKILENMEZ -- onlarin cfg'sinde bu alan zaten yazili,
    // varsayilan yalniz ILK acilista gecerli.
    public int Backdrop = 96;
    public float Scale = 0.80f;
    // 0 = yalniz sayi, 1 = etiket + sayi. Varsayilan 1 (karar 2026-08-09): yalniz sayi
    // daha okunur ama HANGI metrik oldugunu soylemiyor; yan yana uc rakam gorup
    // "82 neyin 82'si" diye soran kullanici icin etiket, okunurluktan daha degerli.
    // Etiketin kutuda kapladigi yuzde ayrica ayarlanabilir (TrayLabelPct).
    public int TrayStyle = 1;
                                    // (2 = harf stiliydi; 2026-08-09'da kaldirildi - eski cfg'de
                                    //  2 gelirse LoadCfg araligi disinda kalir, 0'a duser)
    public int TrayColor = 1;       // 1 = her metrik kendi renginde (16 px'te ayirt edici olan sey)

    // Etiketin ikon kutusunda kapladigi ORAN (yuzde). Piksel degil ki DPI ile buyusun:
    // 16 px kutuda 1 px = %6.25. Rakam ayrica ayarlanmaz, artan yeri alir.
    public const int TRAY_LABEL_DEFAULT = 28, TRAY_LABEL_MIN = 12, TRAY_LABEL_MAX = 45;
    public int TrayLabelPct = TRAY_LABEL_DEFAULT;

    public Style Clone()
    {
        Style s = new Style();
        s.Layout = Layout; s.Tone = Tone; s.CustomArgb = CustomArgb;
        s.Outline = Outline; s.Backdrop = Backdrop; s.Scale = Scale; s.TrayStyle = TrayStyle; s.TrayColor = TrayColor;
        s.TrayLabelPct = TrayLabelPct;
        return s;
    }
}

// ---------------------------------------------------------------- cizim

static class BarRenderer
{
    // TEK ANLAM KATMANI (2026-08-09). Once cubuk ve tepsi AYRI renk mantigi
    // kullaniyordu: cubukta yalniz SICAKLIK renkleniyordu, tepside ise deger esigin
    // altindayken METRIGIN KIMLIK RENGI cikiyordu. Sonuc: 54 derece GPU cubukta
    // yesil, tepside KIRMIZI gorunuyordu. Artik iki taraf da bu esiklerden ve bu
    // renklerden geciyor.
    //
    // Esikler bir ENDUSTRI STANDARDI DEGIL -- boyle bir standart yok. Gorsel
    // konfor icin secildi ve kisit 5 geregi bir olcum/esik iddiasi tasimazlar.
    // Alarm esikleriyle de karistirilmamali: onlar kullanicinin ayarladigi ayri
    // sayilar (AlarmConfig), bunlar yalnizca renk.
    // SICAKLIK ESIKLERI YUKSELTILDI (2026-08-22): CPU 75/88 -> 85/95,
    // GPU 70/83 -> 80/87. Eskisi modern yongalarda pratikte HEP kirmizi yaniyordu
    // ve kirmizi hicbir sey soylemiyordu. Olculdu (bu makine, i7-10750H, TjMax
    // 100): tam yukte 95-97 C ama FreqRatio 130-155 => yonga nominalin USTUNDE,
    // kisilma YOK. Yani 88 C burada ariza degil, calisma noktasi.
    //
    // Yonga kendi sinirini (TjMax) BILDIRIYOR ve alarm sekmesinde yaziliyor;
    // renk esikleri yine de ondan TURETILMIYOR -- karar 2026-08-22:
    // "yaklasik olsun". Turetme AMD'de dogrulanmadi ve "uyari bandi ne kadar
    // genis olmali" sorusunun donanimdan gelen bir cevabi yok. Geri donulecekse
    // tek yer burasi: Readings.CpuTjMax zaten elde.
    public const float CPU_WARN = 85f, CPU_HOT = 95f;
    public const float GPU_WARN = 80f, GPU_HOT = 87f;
    public const float LOAD_WARN = 85f, LOAD_HOT = 96f;
    public const float RAM_WARN = 80f, RAM_HOT = 92f;
    // Kisilma: buyuk = kotu. %10 nominalin altina inmek fark edilir, %25 agirdir.
    // Alarm varsayilaniyla (10) ayni mertebede; kaynagi yok, konfor secimi.
    public const float THR_WARN = 10f, THR_HOT = 25f;

    public const int LV_NONE = -1, LV_OK = 0, LV_WARN = 1, LV_HOT = 2;

    // kind = TrayTiles sabitleri (CPU_LOAD, CPU_TEMP, GPU_LOAD, GPU_TEMP, RAM_LOAD)
    public static int LevelOf(int kind, float? v)
    {
        if (!v.HasValue) return LV_NONE;
        float warn, hot;
        if (kind == TrayTiles.CPU_TEMP) { warn = CPU_WARN; hot = CPU_HOT; }
        else if (kind == TrayTiles.GPU_TEMP) { warn = GPU_WARN; hot = GPU_HOT; }
        else if (kind == TrayTiles.RAM_LOAD) { warn = RAM_WARN; hot = RAM_HOT; }
        else if (kind == TrayTiles.THROTTLE) { warn = THR_WARN; hot = THR_HOT; }
        else { warn = LOAD_WARN; hot = LOAD_HOT; }
        if (v.Value >= hot) return LV_HOT;
        if (v.Value >= warn) return LV_WARN;
        return LV_OK;
    }

    // lightBg: acik gorev cubugu. Ayni anlam, koyu murekkeple.
    public static Color LevelColor(int level, Style st, Color tone, bool lightBg)
    {
        if (level == LV_NONE)
            return lightBg ? Color.FromArgb(255, 120, 126, 140) : DIM;
        // Kullanici tek bir ton sectiyse anlam rengi DEVREDE DEGIL: sectigi rengi
        // gormek istiyor demektir. Bu secim iki tarafta da ayni sekilde uygulanir.
        if (st.Tone != 0) return tone;
        if (level == LV_HOT)
            return lightBg ? Color.FromArgb(255, 190, 20, 20) : TONES[5];
        if (level == LV_WARN)
            return lightBg ? Color.FromArgb(255, 160, 96, 0) : TONES[4];
        return lightBg ? Color.FromArgb(255, 22, 105, 58) : TONES[3];
    }

    static Color C(int kind, float? v, Style st, Color tone)
    {
        return LevelColor(LevelOf(kind, v), st, tone, false);
    }

    public static readonly Color[] TONES = new Color[] {
        Color.FromArgb(255, 236, 240, 248),   // 0 anlamli modun deger rengi
        Color.FromArgb(255, 245, 247, 252),   // 1 beyaz
        Color.FromArgb(255,  94, 216, 230),   // 2 camgobegi
        Color.FromArgb(255, 118, 214, 148),   // 3 yesil
        Color.FromArgb(255, 246, 194, 100),   // 4 kehribar
        Color.FromArgb(255, 255, 118, 118),   // 5 kirmizi
        Color.FromArgb(255, 189, 154, 255),   // 6 mor
    };

    static readonly Color LABEL = Color.FromArgb(255, 146, 154, 170);
    static readonly Color DIM = Color.FromArgb(255, 100, 106, 120);

    public static Color ToneOf(Style st)
    {
        if (st.Tone == 99) return Color.FromArgb(st.CustomArgb);
        if (st.Tone >= 0 && st.Tone < TONES.Length) return TONES[st.Tone];
        return TONES[0];
    }

    class Cell
    {
        public string Text = "";
        public bool IsLabel;
        public Color Color;
        public bool RightAlign;
        public float MinW;
    }

    // Hucre izgarasi: tek satirda 1 satir x 11 sutun, iki satirda 2 satir x 5 sutun.
    static Cell[,] BuildGrid(Readings r, Style st, Font fVal, out int cols, out int rows)
    {
        Color tone = ToneOf(st);
        Color val = tone;
        float wPct = W("100%", fVal);
        float wTemp = W("100" + (char)176, fVal);

        string cpuLabel = r.CpuTempSource == "acpi" ? "CPU~" : "CPU";

        if (Sensors.IsStoreBuild)
        {
            // Store yapisinda CPU sicakligi YOK (surucu tasinamaz).
            // Bos hucre gostermek yerine izgara okunabilen metriklerden kurulur.
            if (st.Layout == 1)
            {
                rows = 2; cols = 5;
                Cell[,] sg = new Cell[2, 5];
                sg[0, 0] = L("CPU"); sg[0, 1] = V(Pct(r.CpuLoad), C(TrayTiles.CPU_LOAD, r.CpuLoad, st, tone), wPct);
                sg[0, 2] = null;
                sg[0, 3] = L("RAM"); sg[0, 4] = V(Pct(r.RamPct), C(TrayTiles.RAM_LOAD, r.RamPct, st, tone), wPct);
                sg[1, 0] = L("GPU"); sg[1, 1] = V(Pct(r.GpuLoad), C(TrayTiles.GPU_LOAD, r.GpuLoad, st, tone), wPct);
                sg[1, 2] = null;
                sg[1, 3] = null;   // etiket yok: sicaklik, RAM'in deger sutununda hizali durur
                sg[1, 4] = V(Temp(r.GpuTemp), C(TrayTiles.GPU_TEMP, r.GpuTemp, st, tone),
                    wPct);
                return sg;
            }
            rows = 1; cols = 8;
            Cell[,] ss = new Cell[1, 8];
            ss[0, 0] = L("CPU"); ss[0, 1] = V(Pct(r.CpuLoad), C(TrayTiles.CPU_LOAD, r.CpuLoad, st, tone), wPct); ss[0, 2] = null;
            ss[0, 3] = L("GPU"); ss[0, 4] = V(Pct(r.GpuLoad), C(TrayTiles.GPU_LOAD, r.GpuLoad, st, tone), wPct);
            ss[0, 5] = V(Temp(r.GpuTemp), C(TrayTiles.GPU_TEMP, r.GpuTemp, st, tone), wTemp);
            ss[0, 6] = L("RAM"); ss[0, 7] = V(Pct(r.RamPct), C(TrayTiles.RAM_LOAD, r.RamPct, st, tone), wPct);
            return ss;
        }

        if (st.Layout == 1)
        {
            // CPU  %  temp   RAM  %
            // GPU  %  temp
            // Sag alt hucre BOS: fan urunden kaldirildi (2026-08-09) ve yerine baska bir
            // metrik konmadi -- uydurma dolgu, olculmeyen bir sey gostermek olurdu.
            rows = 2; cols = 5;
            Cell[,] g = new Cell[2, 5];
            g[0, 0] = L(cpuLabel); g[0, 1] = V(Pct(r.CpuLoad), C(TrayTiles.CPU_LOAD, r.CpuLoad, st, tone), wPct);
            g[0, 2] = V(Temp(r.CpuTemp), C(TrayTiles.CPU_TEMP, r.CpuTemp, st, tone), wTemp);
            g[0, 3] = L("RAM"); g[0, 4] = V(Pct(r.RamPct), C(TrayTiles.RAM_LOAD, r.RamPct, st, tone), wPct);

            g[1, 0] = L("GPU"); g[1, 1] = V(Pct(r.GpuLoad), C(TrayTiles.GPU_LOAD, r.GpuLoad, st, tone), wPct);
            g[1, 2] = V(Temp(r.GpuTemp), C(TrayTiles.GPU_TEMP, r.GpuTemp, st, tone), wTemp);
            g[1, 3] = null;
            g[1, 4] = null;
            return g;
        }

        rows = 1; cols = 8;
        Cell[,] s = new Cell[1, 8];
        s[0, 0] = L(cpuLabel); s[0, 1] = V(Pct(r.CpuLoad), C(TrayTiles.CPU_LOAD, r.CpuLoad, st, tone), wPct);
        s[0, 2] = V(Temp(r.CpuTemp), C(TrayTiles.CPU_TEMP, r.CpuTemp, st, tone), wTemp);
        s[0, 3] = L("GPU"); s[0, 4] = V(Pct(r.GpuLoad), C(TrayTiles.GPU_LOAD, r.GpuLoad, st, tone), wPct);
        s[0, 5] = V(Temp(r.GpuTemp), C(TrayTiles.GPU_TEMP, r.GpuTemp, st, tone), wTemp);
        s[0, 6] = L("RAM"); s[0, 7] = V(Pct(r.RamPct), C(TrayTiles.RAM_LOAD, r.RamPct, st, tone), wPct);
        return s;
    }

    static Cell L(string t)
    {
        Cell c = new Cell(); c.Text = t; c.IsLabel = true; c.Color = LABEL; return c;
    }

    static Cell V(string t, Color color, float minW)
    {
        Cell c = new Cell();
        c.Text = t; c.Color = color; c.RightAlign = true; c.MinW = minW;
        return c;
    }

    public static Bitmap Render(Readings r, Style st)
    {
        float sc = st.Scale;
        using (Font fLabel = new Font("Segoe UI", 7.6f * sc / 0.8f, FontStyle.Bold))
        using (Font fValue = new Font("Segoe UI Semibold", 9.6f * sc / 0.8f, FontStyle.Bold))
        {
            int cols, rows;
            Cell[,] grid = BuildGrid(r, st, fValue, out cols, out rows);

            float padX = 11 * sc, padY = 5 * sc;
            // GRUP ARALIGI, sutun araligindan belirgin sekilde buyuk olmali.
            // Eskiden 7 / 13 idi ve fark yetmiyordu: deger sutunlari MinW ile
            // ("100%" genisligi) sag-hizali cizildigi icin -- bu sayi degisince
            // cubuk zipla-masin diye bilerek boyle -- kisa bir degerin ONUNDE
            // zaten bosluk olusuyor ve grup ici bosluk, gruplar arasi bosluga
            // yaklasiyordu. Sonuc: "GPU 10% 54 derece" uclusunde sicaklik RAM'e aitmis
            // gibi okunuyordu (olculdu 2026-08-13, 3x buyutulmus ekran goruntusu).
            float colGap = 6 * sc, groupGap = 20 * sc, rowGap = 2 * sc;

            // sutun genislikleri: iki satirda da ayni sutun ayni genislikte -> hizali
            float[] colW = new float[cols];
            float lineH = 0;
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics pg = Graphics.FromImage(probe))
            {
                pg.TextRenderingHint = TextRenderingHint.AntiAlias;
                for (int c = 0; c < cols; c++)
                    for (int rw = 0; rw < rows; rw++)
                    {
                        Cell cell = grid[rw, c];
                        if (cell == null) continue;
                        SizeF sz = pg.MeasureString(cell.Text, cell.IsLabel ? fLabel : fValue,
                            PointF.Empty, StringFormat.GenericTypographic);
                        colW[c] = Math.Max(colW[c], Math.Max(sz.Width, cell.MinW));
                        lineH = Math.Max(lineH, sz.Height);
                    }
            }

            float[] gapAfter = new float[cols];
            for (int c = 0; c < cols; c++)
            {
                if (colW[c] <= 0f) { gapAfter[c] = 0f; continue; }   // bos sutun yer kaplamaz
                // BIR SONRAKI DOLU sutuna bakilir ve o sutunun HERHANGI bir
                // satirindaki hucre etiketse yeni grup baslar. Once yalniz
                // grid[0, c+1]'e bakiliyordu; arada bos sutun oldugunda (Store
                // yapisi, iki satirli duzen) grup basi kacirilip dar aralik
                // kullaniliyordu.
                bool nextIsLabel = false;
                for (int n = c + 1; n < cols; n++)
                {
                    if (colW[n] <= 0f) continue;
                    for (int rw = 0; rw < rows; rw++)
                        if (grid[rw, n] != null && grid[rw, n].IsLabel) nextIsLabel = true;
                    break;
                }
                bool last = true;
                for (int n = c + 1; n < cols; n++) if (colW[n] > 0f) { last = false; break; }
                gapAfter[c] = last ? 0 : (nextIsLabel ? groupGap : colGap);
            }

            float totalW = padX * 2;
            for (int c = 0; c < cols; c++) totalW += colW[c] + gapAfter[c];
            float totalH = padY * 2 + lineH * rows + rowGap * (rows - 1);

            int w = Math.Max(40, (int)Math.Ceiling(totalW));
            int h = Math.Max(14, (int)Math.Ceiling(totalH));

            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);

                if (st.Backdrop > 0)
                {
                    using (GraphicsPath path = Rounded(new Rectangle(0, 0, w - 1, h - 1),
                        (int)Math.Round(7 * sc)))
                    using (Brush b = new SolidBrush(Color.FromArgb(st.Backdrop, 10, 11, 15)))
                    using (Pen p = new Pen(Color.FromArgb(Math.Min(255, st.Backdrop + 26),
                        150, 158, 180)))
                    {
                        g.FillPath(b, path);
                        g.DrawPath(p, path);
                    }
                }

                // Tutamak YALNIZ arka plan tamamen saydamken cizilir. Sebebi bu:
                // gorevi "tiklanacak bir yuzey birak" -- arka plan varken zaten
                // butun dikdortgen tiklanabilir, tutamak orada gereksiz ve
                // 3x buyutulmus goruntude kacak bir "|" karakteri gibi okunuyordu
                // (olculdu 2026-08-13). Sivri dikdortgen yerine yuvarlak hap.
                if (st.Backdrop <= 0)
                {
                    float gw = Math.Max(2f, 2.4f * sc);
                    using (GraphicsPath gp = Rounded(new Rectangle(
                        (int)Math.Round(3f * sc), (int)Math.Round(h * 0.28f),
                        (int)Math.Round(gw), (int)Math.Round(h * 0.44f)),
                        (int)Math.Round(gw / 2f)))
                    using (Brush gb = new SolidBrush(Color.FromArgb(110, 140, 150, 170)))
                        g.FillPath(gb, gp);
                }

                Color outline = st.Outline == 2
                    ? Color.FromArgb(215, 255, 255, 255)
                    : Color.FromArgb(215, 0, 0, 0);

                for (int rw = 0; rw < rows; rw++)
                {
                    float x = padX;
                    float y = padY + rw * (lineH + rowGap);
                    for (int c = 0; c < cols; c++)
                    {
                        Cell cell = grid[rw, c];
                        if (cell != null)
                        {
                            Font f = cell.IsLabel ? fLabel : fValue;
                            SizeF sz = g.MeasureString(cell.Text, f, PointF.Empty,
                                StringFormat.GenericTypographic);
                            float tx = cell.RightAlign ? x + (colW[c] - sz.Width) : x;
                            float ty = y + (lineH - sz.Height) / 2f;

                            if (st.Outline != 0)
                                using (Brush sh = new SolidBrush(outline))
                                    for (int dx = -1; dx <= 1; dx++)
                                        for (int dy = -1; dy <= 1; dy++)
                                            if (dx != 0 || dy != 0)
                                                g.DrawString(cell.Text, f, sh, tx + dx, ty + dy,
                                                    StringFormat.GenericTypographic);

                            using (Brush b = new SolidBrush(cell.Color))
                                g.DrawString(cell.Text, f, b, tx, ty,
                                    StringFormat.GenericTypographic);
                        }
                        x += colW[c] + gapAfter[c];
                    }
                }
            }
            return bmp;
        }
    }

    static float W(string sample, Font f)
    {
        using (Bitmap b = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(b))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return g.MeasureString(sample, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }
    }

    public static string Pct(float? v)
    {
        if (!v.HasValue) return "--%";
        return v.Value.ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    public static string Temp(float? v)
    {
        if (!v.HasValue) return "--" + (char)176;
        return v.Value.ToString("0", CultureInfo.InvariantCulture) + (char)176;
    }

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        GraphicsPath p = new GraphicsPath();
        int d = Math.Max(2, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Ayar penceresindeki onizlemeler icin ornek veri (gercek cizim yolunu kullanir)
    public static Readings SampleReadings()
    {
        Readings r = new Readings();
        r.CpuLoad = 42; r.CpuTemp = 61; r.CpuTempSource = "package";
        r.GpuLoad = 76; r.GpuTemp = 72;
        r.RamPct = 63; r.RamUsedGb = 20.1f; r.RamTotalGb = 31.9f;
        r.CpuName = "Intel Core i7-10750H"; r.GpuName = "NVIDIA GeForce GTX 1660 Ti";
        return r;
    }
}

// ---------------------------------------------------------------- katmanli cubuk

class BarForm : Form
{
    const int WS_EX_LAYERED = 0x00080000;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
    const int ULW_ALPHA = 2;

    [StructLayout(LayoutKind.Sequential)] struct PointS { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SizeS { public int Cx, Cy; }
    [StructLayout(LayoutKind.Sequential)]
    struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PointS pptDst,
        ref SizeS psize, IntPtr hdcSrc, ref PointS pptSrc, int crKey,
        ref BlendFunction pblend, int dwFlags);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy,
        uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    const int TRAY_W = 250;
    const int MUTE_MINUTES = 24 * 60;

    readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
    readonly string _cfgPath;
    ISensorReader _reader;
    Readings _r = new Readings();
    string _error;
    NotifyIcon _tray;
    SettingsForm _settings;
    readonly TrayTiles _tiles = new TrayTiles();
    // Ilk acilista tepside duran uc karo. SIRA da burada belirlenir: TrayTiles.Sync
    // KINDS dizisini bastan sona gezip set bitleri sirayla yaratir, Windows da yeni
    // ikonlari yaratildiklari sirada dizer. KINDS sirasi CPU_LOAD, CPU_TEMP, GPU_LOAD,
    // GPU_TEMP, RAM_LOAD oldugu icin asagidaki maske dogal olarak
    // "CPU sicakligi -> GPU sicakligi -> RAM" sirasini verir.
    //
    // Store yapisinda CPU sicakligi YOK (surucu tasinamaz), o yuzden orada ilk karo
    // CPU YUKU olur. Bu bir tercih degil, kisit 5'in sonucu: olmayan metrik varsayilan
    // yapilamaz, yoksa kullanici acilista "--" karsilar.
    // 2026-08-13 (kullanici karari): CPU sicakligi + CPU % + Kisilma + RAM.
    // Gerekce: bu dortlu "sicak mi / mesgul mu / yavas mi / bellek doluyor mu"
    // sorularinin dordunu birden cevapliyor. GPU sicakligi varsayilandan cikti --
    // dizustunde GPU cogu zaman bosta ve karo yer kapliyordu; isteyen aciyor.
    // Store'da CPU sicakligi mimari olarak yok, maske orada kendiliginden duser
    // (AVAILABLE ile maskeleniyor, kisit 4 + 5).
    public int TrayMask = (TrayTiles.CPU_TEMP | TrayTiles.CPU_LOAD |
                           TrayTiles.THROTTLE | TrayTiles.RAM_LOAD) & TrayTiles.AVAILABLE;

    public Style Style = new Style();
    public AlarmConfig AlarmCfg = new AlarmConfig();
    readonly Alarm _alarm = new Alarm();
    public Alarm AlarmEngine { get { return _alarm; } }

    // Gecmis: saniyede bir beslenir, yalniz BELLEKTE (bkz. History). Surec
    // yeniden baslarsa sifirlanir -- diske yazim Faz 3.
    readonly History _hist = new History();
    public History Hist { get { return _hist; } }
    bool _locked;
    // Konum kiplemesi. 0/1/2 ESKI cfg'lerle uyumlu kalsin diye yerinde birakildi
    // (kisit 6'nin alan-ici karsiligi: deger kumesi yalniz SONA buyutulur).
    public const int A_FREE = 0, A_BOTTOM_RIGHT = 1, A_TASKBAR = 2,
                     A_TOP_LEFT = 3, A_TOP_CENTER = 4, A_TOP_RIGHT = 5,
                     A_LEFT = 6, A_RIGHT = 7,
                     A_BOTTOM_LEFT = 8, A_BOTTOM_CENTER = 9;
    public const int A_MAX = 9;

    // Ilk acilis: SERBEST kip, ama cubuk SAG ALTTA duruyor (karar 2026-08-09).
    // Ikisi ayri sey: kose sabitlemesi cubugu oraya CIVILER, serbest kip yalnizca
    // baslangic noktasi verir ve kullanici ilk surukleyisinde tasiyabilir. Baslangic
    // noktasi LoadCfg'deki yedek x/y ile sag alta kuruluyor.
    //
    // Sag UST denendi ve geri alindi: buyutulmus pencerelerin kapatma/simge dugmeleri
    // de orada. Cubuk cizilen piksellerde fareyi ALIR (WS_EX_TRANSPARENT yok; yalniz
    // tamamen saydam kenar boslugu tiklamayi altina gecirir), yani ust uste gelirse
    // kullanici "X"e basamaz.
    int _anchor = A_FREE;
    bool _dragging;
    Point _dragStart;

    // Yalniz-tepsi kipi: cubuk hic cizilmez, metrikler saat yanindaki ikonlarda kalir.
    // Uygulama GORUNMEZ OLAMAZ: SyncTray hic karo secilmediginde menuyu tasiyan genel
    // ikonu gosterir, yani her zaman en az bir tepsi ikonu ve dolayisiyla bir menu vardir.
    bool _barHidden;

    public BarForm()
    {
        _cfgPath = Path.Combine(Boot.DataDir, "hwbar.cfg");
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        LoadCfg();
        BuildMenu();

        // ILK ACILISTA acilista baslatma ACIK gelir (karar 2026-08-09). Bir durum
        // cubugunun degeri surekli orada olmasindan gelir; her yeniden baslatmada
        // kullanicinin uygulamayi elle acmasi beklenirse urun unutulur.
        //
        // YALNIZ bir kez: cfg dosyasi yokken. Kullanici kapatirsa gorev silinir ve
        // cfg zaten var oldugu icin bir daha kendiliginden geri gelmez -- aksi halde
        // "kapatiyorum, geri geliyor" davranisi olurdu.
        //
        // Store yapisinda buraya HIC girilmez: paketlenmis uygulama schtasks ile
        // /RL HIGHEST gorev olusturamaz; oradaki karsiligi AppxManifest icindeki
        // windows.startupTask uzantisidir (Enabled="true").
        if (_firstRun && !Sensors.IsStoreBuild)
        {
            try { Startup.Set(true); }
            catch { }
        }

        try { _reader = Sensors.Create(); }
        catch (Exception ex) { _error = ex.Message; Log.Error("sensor-init", ex); }

        _timer.Interval = 1000;
        _timer.Tick += Tick;
        _timer.Start();

        // Pencere yalniz-tepsi kipinde de YARATILIR (gosterilmez). Iki sebep:
        //  1) Application.Run mesaj dongusunu ana formun penceresi yok edilince birakir;
        //     hic handle uretilmemis bir formda Close() dongudan CIKMAZ ve menudeki
        //     "Cikis" yalniz-tepsi kipinde is gormezdi.
        //  2) SignalWindow.BeginInvoke formun handle'ini ister.
        IntPtr ensureHandle = Handle;
        GC.KeepAlive(ensureHandle);
        _signal = new SignalWindow(this);

        if (_barHidden)
        {
            // Cubuk gizliyken OnShown HIC kosmaz. Acilis isleri (ilk olcum + tani
            // kancalari) oraya birakilamaz; yoksa HWBAR_SETTINGS / HWBAR_DUMPWIN
            // yalniz-tepsi kipinde sessizce oluyordu.
            FirstRun();
        }
    }

    // Application.Run mesaj dongusune girerken formu KENDISI gorunur yapar; ctor'da
    // Visible=false yazmak bu yuzden yetmez. Tek guvenilir kapi SetVisibleCore.
    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(_barHidden ? false : value);
    }

    public bool BarHidden
    {
        get { return _barHidden; }
        set
        {
            if (_barHidden == value) return;
            _barHidden = value;
            Visible = !_barHidden;
            SaveCfg();
            if (!_barHidden) Render();
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    // Devralma sinyalini alan pencere (bkz. Boot.TakeOver). AYRI bir pencere olmasi
    // ZORUNLU: PostMessage(HWND_BROADCAST) yalnizca OWNER'SIZ top-level pencerelere
    // gider ve cubugun kendi penceresinin bir owner'i vardir (WinForms parking penceresi,
    // olculdu 2026-08-10: owner=0x100238). Ilk deneme mesaji BarForm.WndProc'a baglamisti
    // ve mesaj HIC GELMEDI -- ayni owner tuzagi Process.MainWindowHandle'i da 0 yapiyor.
    class SignalWindow : NativeWindow
    {
        readonly BarForm _bar;
        public SignalWindow(BarForm bar) { _bar = bar; CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (Boot.MSG_SHUTDOWN != 0 && m.Msg == Boot.MSG_SHUTDOWN)
            {
                Log.Session("takeover -- yeni ornek devraliyor");
                // Mesaj kuyrugu icindeyiz: kapanisi kuyruga birak, yoksa WndProc'un
                // ortasinda pencere yok ediliyor.
                _bar.BeginInvoke((MethodInvoker)delegate { _bar.Close(); });
                return;
            }
            base.WndProc(ref m);
        }
    }

    SignalWindow _signal;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FirstRun();
    }

    bool _startedOnce;

    void FirstRun()
    {
        if (_startedOnce) return;
        _startedOnce = true;
        Tick(null, null);
        // Gorsel dogrulama icin: HWBAR_SETTINGS=1..4 ayar penceresini o SEKMEDE acar
        // (1 Gorunum, 2 Konum, 3 Tepsi, 4 Alarm). Sekme secilebilmeli, yoksa arayuzun
        // yalniz ilk sayfasi gozle dogrulanabilir.
        int tab;
        if (int.TryParse(Environment.GetEnvironmentVariable("HWBAR_SETTINGS"), out tab) &&
            tab >= 1 && tab <= 5)
        {
            OpenSettings();
            if (_settings != null) _settings.ShowPage(tab - 1);
        }
        if (Environment.GetEnvironmentVariable("HWBAR_DUMPWIN") == "1") ShowDump();

        // "Nasil kullanilir" bir kez. Gosterir gostermez cfg yaziliyor: surec
        // Gorev Yoneticisi'nden oldurulurse SaveCfg hic kosmaz ve pencere her
        // acilista geri gelirdi.
        if (!_helpShown)
        {
            _helpShown = true;
            SaveCfg();
            try { new WelcomeForm(this).Show(); }
            catch { }
        }
    }

    void Tick(object sender, EventArgs e)
    {
        if (_reader != null)
        {
            try { _r = _reader.Read(); }
            catch (Exception ex) { _error = ex.Message; Log.Error("sensor-read", ex); }
        }
        // Alarm cizimden ONCE: bir istisna cikarsa cubuk yine de guncellenir.
        try { _hist.Push(_r); }
        catch (Exception ex) { Log.Error("history", ex); }
        try { _alarm.Evaluate(_r, AlarmCfg); }
        catch (Exception ex) { Log.Error("alarm", ex); }
        Render();
        try { _tiles.Update(_r, Style); }
        catch (Exception ex) { Log.Error("tray-update", ex); }

        // Gorev cubugu da topmost: en ust sirayi her saniye yeniden talep etmezsek arkasina duser.
        // Gizliyken atlanir -- Handle'a dokunmak gostermeyecegimiz pencereyi bosuna yaratir.
        if (_barHidden) return;
        try
        {
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        catch { }
    }

    public void Render()
    {
        // Yalniz-tepsi kipinde cizim TAMAMEN atlanir: gizli pencereye her saniye katmanli
        // bitmap basmak bosa GDI isi. Tepsi ikonlari Tick icinde ayrica guncelleniyor.
        if (_barHidden) return;

        using (Bitmap bmp = BarRenderer.Render(_r, Style))
        {
            if (Size.Width != bmp.Width || Size.Height != bmp.Height)
                Size = new Size(bmp.Width, bmp.Height);

            // Ilk acilis yerlesimi: cubugun GERCEK boyutu ancak burada bilinir.
            // Bir kez kosar, sonra kullanicinin surukledigi yer gecerlidir.
            if (_placeBottomRight)
            {
                _placeBottomRight = false;
                Rectangle wa0 = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa0.Right - bmp.Width - 8,
                                     wa0.Bottom - bmp.Height - 8);
            }

            if (_anchor != A_FREE)
            {
                Point p = AnchorLocation(bmp.Size);
                if (Location != p) Location = p;
            }
            Push(bmp);
        }
    }

    // Secili kose/kenar icin ekran konumu. Calisma alani (WorkingArea) kullanilir:
    // gorev cubugunun altinda kalmasin. Tek istisna A_TASKBAR -- o zaten cubugun UZERINE
    // oturur, tam ekran sinirlarini kullanir.
    Point AnchorLocation(Size sz)
    {
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Rectangle full = Screen.PrimaryScreen.Bounds;
        const int m = 2;
        int cx = wa.Left + (wa.Width - sz.Width) / 2;
        int cy = wa.Top + (wa.Height - sz.Height) / 2;

        switch (_anchor)
        {
            case A_TASKBAR:
            {
                int tbH = full.Bottom - wa.Bottom;
                if (tbH >= 16)
                    return new Point(full.Right - sz.Width - TRAY_W,
                                     wa.Bottom + (tbH - sz.Height) / 2);
                break;   // gorev cubugu yok/ince: sag alta dus
            }
            case A_TOP_LEFT:      return new Point(wa.Left + m, wa.Top + m);
            case A_TOP_CENTER:    return new Point(cx, wa.Top + m);
            case A_TOP_RIGHT:     return new Point(wa.Right - sz.Width - m, wa.Top + m);
            case A_LEFT:          return new Point(wa.Left + m, cy);
            case A_RIGHT:         return new Point(wa.Right - sz.Width - m, cy);
            case A_BOTTOM_LEFT:   return new Point(wa.Left + m, wa.Bottom - sz.Height - m);
            case A_BOTTOM_CENTER: return new Point(cx, wa.Bottom - sz.Height - m);
        }
        return new Point(wa.Right - sz.Width - m, wa.Bottom - sz.Height - m);
    }

    void Push(Bitmap bmp)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero, oldBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memDc, hBitmap);
            SizeS size; size.Cx = bmp.Width; size.Cy = bmp.Height;
            PointS src; src.X = 0; src.Y = 0;
            PointS dst; dst.X = Left; dst.Y = Top;
            BlendFunction blend;
            blend.BlendOp = AC_SRC_OVER; blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255; blend.AlphaFormat = AC_SRC_ALPHA;
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0,
                ref blend, ULW_ALPHA);
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) { SelectObject(memDc, oldBitmap); DeleteObject(hBitmap); }
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // ---- menu (sadelestirildi: gorunum ayarlari Ayarlar penceresinde, tek tikta kapanmaz)

    void BuildMenu()
    {
        ContextMenuStrip menu = new ContextMenuStrip();

        ToolStripMenuItem settings = new ToolStripMenuItem(T.S("Settings...", "Ayarlar..."));
        settings.Click += delegate { OpenSettings(); };
        menu.Items.Add(settings);

        // Yalniz bir TEPSI IKONUNDAN acildiginda gorunur (cubugun kendi menusunde gizli).
        ToolStripMenuItem removeItem = new ToolStripMenuItem();
        removeItem.Click += delegate
        {
            int k = _tiles.LastKind;
            if (k == 0) return;
            SetTrayKind(k, false);
        };
        menu.Items.Add(removeItem);

        // Kaldirdiktan sonra GERI EKLEME yolu menude de olmali: aksi halde kullanici
        // ayarlari acmak zorunda kaliyor (2026-08-09 geri bildirimi). Alti metrik de
        // burada isaretlenebilir.
        ToolStripMenuItem tilesMenu = new ToolStripMenuItem(
            T.S("Tray icons", "Tepsi ikonlari"));
        List<ToolStripMenuItem> tileItems = new List<ToolStripMenuItem>();
        for (int i = 0; i < TrayTiles.KINDS.Length; i++)
        {
            int kind = TrayTiles.KINDS[i];
            ToolStripMenuItem it = new ToolStripMenuItem(TrayTiles.KindName(kind));
            it.Click += delegate { SetTrayKind(kind, (TrayMask & kind) == 0); };
            tilesMenu.DropDownItems.Add(it);
            tileItems.Add(it);
        }
        menu.Items.Add(tilesMenu);

        ToolStripMenuItem posMenu = new ToolStripMenuItem(T.S("Position", "Konum"));
        int[] posVals = new int[] {
            A_FREE, A_TASKBAR, -1,
            A_TOP_LEFT, A_TOP_CENTER, A_TOP_RIGHT,
            A_LEFT, A_RIGHT, -1,
            A_BOTTOM_LEFT, A_BOTTOM_CENTER, A_BOTTOM_RIGHT };
        string[] posNames = new string[] {
            T.S("Free (drag)", "Serbest (surukle)"),
            T.S("Over the taskbar", "Gorev cubugunun uzerinde"), null,
            T.S("Top-left", "Sol ust"), T.S("Top-center", "Ust orta"), T.S("Top-right", "Sag ust"),
            T.S("Left", "Sol kenar"), T.S("Right", "Sag kenar"), null,
            T.S("Bottom-left", "Sol alt"), T.S("Bottom-center", "Alt orta"),
            T.S("Bottom-right", "Sag alt") };
        List<ToolStripMenuItem> posItems = new List<ToolStripMenuItem>();
        List<int> posItemVals = new List<int>();
        for (int i = 0; i < posVals.Length; i++)
        {
            if (posVals[i] < 0) { posMenu.DropDownItems.Add(new ToolStripSeparator()); continue; }
            int val = posVals[i];
            ToolStripMenuItem it = new ToolStripMenuItem(posNames[i]);
            it.Click += delegate { SetAnchor(val); };
            posMenu.DropDownItems.Add(it);
            posItems.Add(it); posItemVals.Add(val);
        }
        menu.Items.Add(posMenu);

        ToolStripMenuItem lockItem = new ToolStripMenuItem(T.S("Lock position", "Konumu kilitle"));
        lockItem.Click += delegate { _locked = !_locked; SaveCfg(); };
        menu.Items.Add(lockItem);

        // Yalniz-tepsi kipi (2026-08-09 kullanici istegi). "Gizle" ile CIKIS ayni sey degil:
        // olcum surer, alarm calisir, yalnizca cubuk cizilmez. Geri acma yolu ayni menudedir
        // ve menu her zaman bir tepsi ikonundan acilabilir, yani kip tek yonlu bir kapan degil.
        ToolStripMenuItem graphItem = new ToolStripMenuItem(T.S("Graph", "Grafik"));
        graphItem.Click += delegate { OpenGraph(); };
        menu.Items.Add(graphItem);

        ToolStripMenuItem hideItem = new ToolStripMenuItem(
            T.S("Hide bar (tray icons only)", "Cubugu gizle (yalniz tepsi ikonlari)"));
        hideItem.Click += delegate { BarHidden = !_barHidden; };
        menu.Items.Add(hideItem);

        // Susturma SAG TIK menusunde olmali: alarm otuyorsa kullanici ayar penceresini
        // acip sekme aramaz, en kisa yoldan susturmak ister. Kalici DEGIL -- yeniden
        // baslatinca alarm geri gelir, cunku sessizlik bir ayar degil gecici bir istek.
        // Sure 1 saatten 24 SAATE cikarildi (2026-08-09, kullanici istegi): 1 saat bir is
        // gunune yetmiyordu, kullanici ayni menuye tekrar tekrar donuyordu. Bir gunu asmiyor
        // ki "kalici degil" sozu bozulmasin -- makine acik kalsa bile ertesi gun geri gelir.
        ToolStripMenuItem muteItem = new ToolStripMenuItem(
            T.S("Mute alarm (24 hours)", "Alarmi sustur (24 saat)"));
        muteItem.Click += delegate
        {
            if (_alarm.IsMuted) _alarm.Unmute(); else _alarm.Mute(MUTE_MINUTES);
        };
        menu.Items.Add(muteItem);

        // Paketlenmis (Store) yapida schtasks ile acilista baslatma CALISMAZ:
        // MSIX uygulamasi /RL HIGHEST gorev olusturamaz. Store yolunda bunun yeri
        // manifestteki windows.startupTask uzantisi + Windows'un "Baslangic uygulamalari"
        // ekrani; menude yaniltici bir dugme birakilmaz.
        ToolStripMenuItem startupItem = null;
        if (!Sensors.IsStoreBuild)
        {
            startupItem = new ToolStripMenuItem(
                T.S("Start with Windows", "Windows acilisinda baslat"));
            startupItem.Click += delegate
            {
                string err = Startup.Set(!Startup.IsEnabled());
                if (err != null) MessageBox.Show(err, "HWBar");
            };
            menu.Items.Add(startupItem);
        }

        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem dump = new ToolStripMenuItem(
            T.S("Show all sensors...", "Tum sensorleri goster..."));
        dump.Click += delegate { ShowDump(); };
        menu.Items.Add(dump);

        ToolStripMenuItem exit = new ToolStripMenuItem(T.S("Exit", "Cikis"));
        exit.Click += delegate { Close(); };
        menu.Items.Add(exit);

        menu.Opening += delegate
        {
            int lk = _tiles.LastKind;
            removeItem.Visible = lk != 0;
            if (lk != 0)
                removeItem.Text = T.S("Remove this icon (", "Bu ikonu kaldir (") +
                                  TrayTiles.KindName(lk) + ")";

            for (int i = 0; i < tileItems.Count; i++)
                tileItems[i].Checked = (TrayMask & TrayTiles.KINDS[i]) != 0;

            for (int i = 0; i < posItems.Count; i++)
                posItems[i].Checked = _anchor == posItemVals[i];
            lockItem.Checked = _locked;
            hideItem.Checked = _barHidden;
            // Cubuk gizliyken konum/kilit ogeleri gorunmeye devam eder ama isleri yok;
            // yaniltmamak icin kapatilir (metin duruyor ki kipin ne kapattigini gosterin).
            posMenu.Enabled = !_barHidden;
            lockItem.Enabled = !_barHidden;
            muteItem.Checked = _alarm.IsMuted;
            muteItem.Visible = AlarmCfg.Mask != 0;
            if (startupItem != null) startupItem.Checked = Startup.IsEnabled();
        };

        // Menu disariya tiklaninca KAPANMIYORDU (2026-08-09 kullanici bildirimi, ekran
        // goruntusu ile). Sebep tepsi menulerinin bilinen Win32 davranisi (KB135788): acilir
        // menu, sahibi ON PLANDA degilse odak kaybini hic gormez, dolayisiyla kendini
        // kapatmaz. Buradaki sahiplerin IKISI de on plana gelemez -- cubuk penceresi
        // WS_EX_NOACTIVATE (bkz. CreateParams) ve tepsi ikonlarinin penceresi gizli.
        // Cozum belgelenmis olan: menu acilir acilmaz KENDI penceresini on plana al.
        menu.Opened += delegate
        {
            try { SetForegroundWindow(menu.Handle); }
            catch { }
        };

        ContextMenuStrip = menu;

        _tray = new NotifyIcon();
        _tray.Icon = SystemIcons.Information;
        _tray.Text = "HWBar";
        _tray.ContextMenuStrip = menu;
        // Genel ikon bir metrige ait degil: "Bu ikonu kaldir" burada da gizli kalmali.
        _tray.MouseDown += delegate { _tiles.LastKind = 0; };
        _tray.DoubleClick += delegate { OpenSettings(); };

        _tiles.Attach(menu, delegate { OpenSettings(); });
        SyncTray();
    }

    // Tek giris noktasi: maskeyi degistir, tepsiyi esitle, kaydet ve ACIK ayar penceresini
    // tazele. Tazeleme sart -- menuden kaldirinca ayarlardaki kutu eski halde kaliyordu.
    void SetTrayKind(int kind, bool on)
    {
        if (on) TrayMask |= kind; else TrayMask &= ~kind;
        SyncTray();
        SaveCfg();
        if (_settings != null && !_settings.IsDisposed) _settings.RefreshAll();
    }

    // Tepsi karolari: hic karo secilmediyse menuyu tasiyan tek genel ikon gorunur.
    public void SyncTray()
    {
        _tiles.Sync(TrayMask);
        _tray.Visible = TrayMask == 0;
        _tiles.Update(_r, Style);
    }

    public Readings Current { get { return _r; } }

    // Ilk acilis penceresindeki "Ayarlari ac" dugmesi icin. Ayri bir yol acilmiyor,
    // menudekiyle ayni metot cagriliyor.
    public void OpenSettingsPublic() { OpenSettings(); }

    // Sag tik menusundeki "Grafik": ayar penceresini DOGRUDAN grafik sekmesinde
    // acar. Ayri bir pencere turu YOK -- ShowPage altyapisi zaten vardi
    // (HWBAR_SETTINGS bunu kullaniyor), ikinci bir pencere bakim yuku olurdu.
    public void OpenGraph()
    {
        OpenSettings();
        if (_settings != null) _settings.ShowPage(4);
    }

    void OpenSettings()
    {
        if (_settings != null && !_settings.IsDisposed) { _settings.Activate(); return; }
        _settings = new SettingsForm(this);
        _settings.FormClosed += delegate { SaveCfg(); };
        _settings.Show();
    }

    void ShowDump()
    {
        DumpForm f = new DumpForm(_reader, _r, _error);
        f.Show();
    }

    // ---- surukleme

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // Menu CUBUKTAN aciliyor: "Bu ikonu kaldir" ogesi bir tepsi ikonuna ait degil, gizlensin.
        if (e.Button == MouseButtons.Right) _tiles.LastKind = 0;

        if (e.Button == MouseButtons.Left && !_locked)
        {
            _dragging = true; _anchor = 0; _dragStart = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
        {
            Location = new Point(Location.X + e.X - _dragStart.X, Location.Y + e.Y - _dragStart.Y);
            Render();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging) { _dragging = false; SaveCfg(); }
        base.OnMouseUp(e);
    }

    protected override void OnDoubleClick(EventArgs e) { OpenSettings(); base.OnDoubleClick(e); }

    // ---- ayar dosyasi (KONUMSAL, yalniz SONA alan eklenir):
    // x;y;lock;backdrop;scale;anchor;tone;outline;custom;layout;trayMask;trayStyle;trayColor;
    // trayLabelPct;alarmMask;alarmCpuTemp;alarmGpuTemp;alarmRamPct;alarmDwellSec;alarmRepeatSec;
    // barHidden   <- 21. alan, 2026-08-09'da SONA eklendi (20 alanli dosyalar okunmaya devam
    //                eder; alan yoksa cubuk GORUNUR kalir, yani eski davranis bozulmaz)
    // helpShown   <- 22. alan, 2026-08-09'da SONA eklendi (ilk acilis penceresi gosterildi mi)
    // alarmOnce   <- 23. alan, 2026-08-13'te SONA eklendi (tek seferlik alarm; yoksa false)
    // alarmSound  <- 24. alan, 2026-08-13'te SONA eklendi (ses indeksi 0..5; yoksa varsayilan Ping)
    // alarmThrPct <- 25. alan, 2026-08-13'te SONA eklendi (kisilma esigi %; yoksa 10)

    // Cfg dosyasi hic yoktu = bu makinede ILK acilis. Acilista baslatmayi yalniz o
    // anda kendiliginden acmak icin tutuluyor (bkz. ctor).
    bool _firstRun;

    // Ilk cizimde cubugu sag alta, olculen boyutuna gore yerlestir (bkz. Render).
    bool _placeBottomRight;

    // "Nasil kullanilir" penceresi bir kez gosterilir; cfg'nin 22. alaninda tutulur.
    bool _helpShown;

    void LoadCfg()
    {
        int x = int.MinValue, y = int.MinValue;
        try
        {
            _firstRun = !File.Exists(_cfgPath);
            if (File.Exists(_cfgPath))
            {
                string[] p = File.ReadAllText(_cfgPath).Split(';');
                if (p.Length >= 2) { int.TryParse(p[0], out x); int.TryParse(p[1], out y); }
                if (p.Length >= 3) _locked = p[2] == "1";
                int bd;
                if (p.Length >= 4 && int.TryParse(p[3], out bd)) Style.Backdrop = bd;
                float sc;
                if (p.Length >= 5 && float.TryParse(p[4], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out sc) && sc > 0.4f && sc < 2f) Style.Scale = sc;
                int an;
                if (p.Length >= 6 && int.TryParse(p[5], out an) && an >= 0 && an <= A_MAX)
                    _anchor = an;
                int tn;
                if (p.Length >= 7 && int.TryParse(p[6], out tn)) Style.Tone = tn;
                int ol;
                if (p.Length >= 8 && int.TryParse(p[7], out ol) && ol >= 0 && ol <= 2)
                    Style.Outline = ol;
                int cu;
                if (p.Length >= 9 && int.TryParse(p[8], out cu)) Style.CustomArgb = cu;
                int ly;
                if (p.Length >= 10 && int.TryParse(p[9], out ly) && ly >= 0 && ly <= 1)
                    Style.Layout = ly;
                // Fan biti (32) 2026-08-09'da urunden kaldirildi. Eski cfg'ler hala 32'yi
                // tasiyabilir; degeri REDDETMEK yerine MASKELIYORUZ -- reddetseydik fanla
                // birlikte kullanicinin diger tepsi secimleri de sifirlanirdi.
                // AVAILABLE, ALL'dan Store yapisinda dar: oradaki CPU sicaklik biti de
                // ayni sekilde sessizce dusurulur, dosya reddedilmez.
                int tm;
                // Ust sinir 63 -> 127: THROTTLE biti (64) 2026-08-13'te eklendi.
                // Sinir buyutulmezse 64 tasiyan cfg TUMDEN reddedilir ve kullanicinin
                // DIGER tepsi secimleri de sifirlanirdi (kisit 6'nin tam ornegi).
                if (p.Length >= 11 && int.TryParse(p[10], out tm) && tm >= 0 && tm <= 127)
                    TrayMask = tm & TrayTiles.AVAILABLE;
                int ts;
                if (p.Length >= 12 && int.TryParse(p[11], out ts) && ts >= 0 && ts <= 1)
                    Style.TrayStyle = ts;
                int tc;
                if (p.Length >= 13 && int.TryParse(p[12], out tc) && tc >= 0 && tc <= 1)
                    Style.TrayColor = tc;
                int tlp;
                if (p.Length >= 14 && int.TryParse(p[13], out tlp) &&
                    tlp >= Style.TRAY_LABEL_MIN && tlp <= Style.TRAY_LABEL_MAX)
                    Style.TrayLabelPct = tlp;

                // 15..20: alarm (2026-08-09'da SONA eklendi). 14 alanli eski dosyalar
                // sorunsuz okunur; alan yoksa varsayilan kalir ve alarm KAPALI olur.
                // Maske REDDEDILMEZ, MASKELENIR: THROTTLE biti (8) 2026-08-13'te
                // eklendi, deger kumesi buyudu. Ileride bir metrik kalkarsa eski
                // cfg'nin o biti sessizce dusmeli, dosyanin tamami degil (kisit 6,
                // trayMask ile ayni gerekce).
                int am;
                if (p.Length >= 15 && int.TryParse(p[14], out am) && am >= 0)
                    AlarmCfg.Mask = am & AlarmConfig.ALL;
                int act;
                if (p.Length >= 16 && int.TryParse(p[15], out act))
                    AlarmCfg.CpuTemp = AlarmConfig.Clamp(act,
                        AlarmConfig.CPU_MIN, AlarmConfig.CPU_MAX);
                int agt;
                if (p.Length >= 17 && int.TryParse(p[16], out agt))
                    AlarmCfg.GpuTemp = AlarmConfig.Clamp(agt,
                        AlarmConfig.GPU_MIN, AlarmConfig.GPU_MAX);
                int arp;
                if (p.Length >= 18 && int.TryParse(p[17], out arp))
                    AlarmCfg.RamPct = AlarmConfig.Clamp(arp,
                        AlarmConfig.RAM_MIN, AlarmConfig.RAM_MAX);
                int adw;
                if (p.Length >= 19 && int.TryParse(p[18], out adw))
                    AlarmCfg.DwellSec = AlarmConfig.Clamp(adw,
                        AlarmConfig.DWELL_MIN, AlarmConfig.DWELL_MAX);
                int arp2;
                if (p.Length >= 20 && int.TryParse(p[19], out arp2))
                    AlarmCfg.RepeatSec = AlarmConfig.Clamp(arp2,
                        AlarmConfig.REPEAT_MIN, AlarmConfig.REPEAT_MAX);

                // 21: yalniz-tepsi kipi. Alan yoksa false kalir = cubuk gorunur.
                if (p.Length >= 21) _barHidden = p[20] == "1";

                // 22: "nasil kullanilir" penceresi gosterildi mi. Alan yoksa false,
                // yani eski kullanicilar da bir kez gorur -- tepsi ikonlarinin tasma
                // panelinde saklandigini bilmeyen en cok onlar.
                if (p.Length >= 22) _helpShown = p[21] == "1";

                // 23: tek seferlik alarm. Alan yoksa false = eski davranis
                // (tekrar suresine gore oter), yani mevcut kullanicinin alarmi
                // guncelleme sonrasi sessizlesmez.
                if (p.Length >= 23) AlarmCfg.Once = p[22] == "1";

                // 24: alarm sesi. Alan yoksa VARSAYILAN kalir (Ping) -- ses
                // secenegi eklenmeden onceki cfg'ler bu alani tasimiyor. Gecersiz
                // sayi REDDEDILMEZ, 0'a duser (Tone.Clamp) -- ses sayisi ileride
                // azalirsa eski cfg tumden reddedilip diger alarm ayarlari da
                // sifirlanmasin (kisit 6, trayMask ile ayni gerekce).
                int asnd;
                if (p.Length >= 24 && int.TryParse(p[23], out asnd))
                    AlarmCfg.Sound = Tone.Clamp(asnd);

                // 25: kisilma esigi (%). Alan yoksa varsayilan 10 kalir.
                int athr;
                if (p.Length >= 25 && int.TryParse(p[24], out athr))
                    AlarmCfg.ThrottlePct = AlarmConfig.Clamp(athr,
                        AlarmConfig.THR_MIN, AlarmConfig.THR_MAX);
            }
            // Sorunsuz okuma = eski hata kaydi artik gecerli degil. Temizlik SaveCfg'ye
            // birakilamaz: surec kuvvetle kapatilirsa (Gorev Yoneticisi) SaveCfg hic kosmaz
            // ve dokum aylar oncesinin hatasini gostermeye devam ederdi.
            Cfg.Clear();
        }
        catch (Exception ex) { Cfg.ReportError("load", ex); }

        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Rectangle vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        if (x == int.MinValue || y == int.MinValue ||
            x < vs.Left || x > vs.Right - 40 || y < vs.Top || y > vs.Bottom - 16)
        {
            // Serbest kipte cubugun yerini YALNIZ bu iki sayi belirler (kose
            // sabitlemesi yok, AnchorLocation cagrilmaz). Kaba bir baslangic:
            // gercek yerlesim ilk cizimde, bitmap'in OLCULEN boyutuyla yapilir
            // (bkz. _placeBottomRight) -- cubugun yuksekligi duzen/olcek ayarina
            // gore degistigi icin burada sabit bir sayiyla dogru sonuc alinamaz;
            // 28 yazildiginda iki satirli cubuk gorev cubugunun uzerine tasti.
            x = wa.Right - 280; y = wa.Bottom - 28;
            _placeBottomRight = true;
        }
        Location = new Point(x, y);
    }

    public void SaveCfg()
    {
        try
        {
            File.WriteAllText(_cfgPath, string.Join(";", new string[] {
                Location.X.ToString(CultureInfo.InvariantCulture),
                Location.Y.ToString(CultureInfo.InvariantCulture),
                _locked ? "1" : "0",
                Style.Backdrop.ToString(CultureInfo.InvariantCulture),
                Style.Scale.ToString("0.00", CultureInfo.InvariantCulture),
                _anchor.ToString(CultureInfo.InvariantCulture),
                Style.Tone.ToString(CultureInfo.InvariantCulture),
                Style.Outline.ToString(CultureInfo.InvariantCulture),
                Style.CustomArgb.ToString(CultureInfo.InvariantCulture),
                Style.Layout.ToString(CultureInfo.InvariantCulture),
                TrayMask.ToString(CultureInfo.InvariantCulture),
                Style.TrayStyle.ToString(CultureInfo.InvariantCulture),
                Style.TrayColor.ToString(CultureInfo.InvariantCulture),
                Style.TrayLabelPct.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.Mask.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.CpuTemp.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.GpuTemp.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.RamPct.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.DwellSec.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.RepeatSec.ToString(CultureInfo.InvariantCulture),
                _barHidden ? "1" : "0",
                _helpShown ? "1" : "0",
                AlarmCfg.Once ? "1" : "0",
                AlarmCfg.Sound.ToString(CultureInfo.InvariantCulture),
                AlarmCfg.ThrottlePct.ToString(CultureInfo.InvariantCulture) }));
            Cfg.Clear();
        }
        catch (Exception ex) { Cfg.ReportError("save", ex); }
    }

    // "Serbest" secmek kilitliyken SESSIZCE hicbir sey yapmiyordu: kullanici surukleyemedigi
    // icin ozelligi bozuk saniyordu (2026-08-09, hwbar.cfg'de lock=1 iken olculdu).
    // Serbest kip niyeti acik -- kilidi birlikte acar.
    public void SetAnchor(int a)
    {
        _anchor = a;
        if (a == A_FREE) _locked = false;
        SaveCfg(); Render();
    }

    public int AnchorMode { get { return _anchor; } }

    public bool PositionLocked
    {
        get { return _locked; }
        set { _locked = value; SaveCfg(); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // "exit" satiri yoksa surec duzgun kapanmamistir (bkz. Log.Session).
        Log.Session("exit");
        SaveCfg();
        _timer.Stop();
        if (_signal != null)
        {
            try { _signal.DestroyHandle(); }
            catch { }
            _signal = null;
        }
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _tiles.Dispose();
        if (_reader != null) _reader.Dispose();
        base.OnFormClosing(e);
    }
}

// ---------------------------------------------------------------- ayar penceresi
// Dil: KART YOK, KENARLIK YOK. Her satir "solda etiket, sagda TEK kontrol".
// Bolumler sol seritteki sekmelere dagitildi -> pencere KAYDIRILMAZ, her sekme
// tek ekrana sigar.
//
// Neden degisti (2026-08-09): onceki surum her secenegi kenarlikli bir kutu
// yapiyor ve 9 bolumu alt alta diziyordu; pencere 880 px'e kadar uzuyordu ve
// alarm bolumu eklenince 1100 px olacakti. Kaydirilan bir ayar listesi, icinde
// ne oldugunu gostermez.
//
// Kontroller owner-draw: WinForms'un kendi widget'lari koyu temada sistem
// renklerine kacar ve pencerenin geri kalanina benzemez.

// Pencere basligindaki simge. WinForms varsayilani exe'nin ikonunu KULLANMAZ,
// kendi jenerik form ikonunu koyar (2026-08-09'da ekran goruntusuyle gorildu).
// Uc pencerede de ayni satir cagriliyor.
static class Chrome
{
    public static void SetIcon(Form f)
    {
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmGetColorizationColor(out uint color, out bool opaqueBlend);

    // Windows'un kendi vurgu rengi (kullanici Ayarlar > Kisisellestirme'den secer).
    // Alinamzsa WinForms'un ACCENT'ine duser -- renk yoksa onizleme cizilmemezlik
    // yapmamali. Alfa atilir: DWM degeri AARRGGBB dondurur, biz opak istiyoruz.
    public static Color Accent()
    {
        try
        {
            uint c; bool blend;
            if (DwmGetColorizationColor(out c, out blend) == 0)
                return Color.FromArgb(255, (int)((c >> 16) & 0xFF),
                                           (int)((c >> 8) & 0xFF),
                                           (int)(c & 0xFF));
        }
        catch { }
        return Ui.ACCENT;
    }
}

// REAKTOR paleti (2026-08-22). Eski degerler yorumda: geri donulecekse aranacak
// yer burasi. Zemin daha koyu, vurgu duz mavi yerine turkuaz->mavi gecis.
static class Ui
{
    public static readonly Color BG = Color.FromArgb(10, 12, 16);        // eski 20,22,26
    public static readonly Color RAIL = Color.FromArgb(14, 17, 22);      // eski 26,28,34
    public static readonly Color RAIL2 = Color.FromArgb(11, 13, 18);     // serit gecisinin alt ucu
    public static readonly Color FOOT = Color.FromArgb(12, 14, 19);      // alt serit
    public static readonly Color LINE = Color.FromArgb(25, 30, 37);      // eski 38,42,50
    public static readonly Color HAIR = Color.FromArgb(21, 25, 31);      // satir alti sac teli
    public static readonly Color TEXT = Color.FromArgb(232, 237, 246);
    public static readonly Color BRIGHT = Color.FromArgb(242, 245, 251);
    public static readonly Color MUTED = Color.FromArgb(139, 149, 168);  // eski 130,138,154
    public static readonly Color DIM = Color.FromArgb(109, 118, 137);    // bolum basligi
    public static readonly Color FAINT = Color.FromArgb(93, 102, 120);   // not satiri
    public static readonly Color ACCENT = Color.FromArgb(70, 224, 208);  // eski 96,170,255
    public static readonly Color ACCENT2 = Color.FromArgb(95, 201, 255);
    public static readonly Color ACCENT3 = Color.FromArgb(139, 123, 255);
    public static readonly Color INK = Color.FromArgb(6, 19, 26);        // vurgu uzerine yazi
    public static readonly Color TRACK = Color.FromArgb(23, 27, 34);     // eski 44,48,58
    public static readonly Color TRACKB = Color.FromArgb(30, 35, 43);    // ray / kutu kenarligi
    public static readonly Color KNOB = Color.FromArgb(242, 245, 251);

    public static readonly Font F = new Font("Segoe UI", 9f);
    public static readonly Font FB = new Font("Segoe UI Semibold", 9f);
    public static readonly Font FS = new Font("Segoe UI", 8f);
    public static readonly Font FL = new Font("Segoe UI", 9.75f);        // satir etiketi
    public static readonly Font FSEC = new Font("Segoe UI", 7.5f);       // BOLUM BASLIGI

    // Sayilar monospace: oransal fontta 71 -> 88 gecisinde rakamlar yatay
    // zipliyordu; tepside ve grafikte de degisen sey sadece rakam olmali.
    public static readonly Font FN = new Font("Consolas", 9f);
    public static readonly Font FNS = new Font("Consolas", 8f);
    public static readonly Font FBIG = new Font("Consolas", 19f, FontStyle.Bold);

    // Vurgu gecisi. SIFIR ALANLI dikdortgen LinearGradientBrush'i patlatir ve
    // cagiranlarin hepsi kucuk kontroller -- kirpma burada, tek yerde.
    public static Brush Acc(Rectangle r)
    {
        if (r.Width < 1) r.Width = 1;
        if (r.Height < 1) r.Height = 1;
        return new LinearGradientBrush(r, ACCENT, ACCENT2, LinearGradientMode.ForwardDiagonal);
    }

    // Kaydirici dolgusu: yatay, turkuazdan mora.
    public static Brush Fill(Rectangle r)
    {
        if (r.Width < 1) r.Width = 1;
        if (r.Height < 1) r.Height = 1;
        return new LinearGradientBrush(r, ACCENT, ACCENT3, LinearGradientMode.Horizontal);
    }
}

// Ortak taban: cift tamponlu, owner-draw, degisiklikte tek olay.
abstract class Tiny : Panel
{
    public EventHandler Changed;

    protected Tiny()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.BG;
        Cursor = Cursors.Hand;
    }

    protected void Fire() { if (Changed != null) Changed(this, EventArgs.Empty); }

    protected static void Center(Graphics g, string s, Font f, Rectangle r, Color c)
    {
        TextRenderer.DrawText(g, s, f, r, c,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding);
    }
}

// Birbirini dislayan secimler: hap seklinde segment kontrolu.
class Seg : Tiny
{
    readonly string[] _items;
    int _index;

    public Seg(string[] items, int index, int width)
    {
        _items = items; _index = index;
        Size = new Size(width, 30);
    }

    public int Index
    {
        get { return _index; }
        set { _index = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = BarRenderer.Rounded(box, Height / 2))
        {
            using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
            using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
        }

        // Secili segman kutunun 2 px ICINDE duruyor (mockup): kenarlik gorunur
        // kalsin, hap kenarliga yapisip kalinlasmasin.
        float w = (Width - 4) / (float)_items.Length;
        int sx = 2 + (int)Math.Round(_index * w);
        int sw = (int)Math.Round(w);
        Rectangle sel = new Rectangle(sx, 2, Math.Max(4, sw - 1), Height - 5);
        using (GraphicsPath p = BarRenderer.Rounded(sel, sel.Height / 2))
        using (Brush b = Ui.Acc(sel))
            g.FillPath(b, p);

        for (int i = 0; i < _items.Length; i++)
        {
            Rectangle r = new Rectangle(2 + (int)Math.Round(i * w), 0, sw, Height);
            Center(g, _items[i], i == _index ? Ui.FB : Ui.F, r,
                i == _index ? Ui.INK : Ui.MUTED);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = (int)(e.X / (Width / (float)_items.Length));
        if (i < 0) i = 0;
        if (i >= _items.Length) i = _items.Length - 1;
        if (i != _index) { _index = i; Invalidate(); Fire(); }
        base.OnMouseDown(e);
    }
}

// Ac/kapa anahtari.
class Sw : Tiny
{
    bool _on;

    public Sw(bool on) { _on = on; Size = new Size(42, 24); }

    public bool On
    {
        get { return _on; }
        set { _on = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        Rectangle box = new Rectangle(0, 1, Width - 1, Height - 3);
        using (GraphicsPath p = BarRenderer.Rounded(box, (Height - 2) / 2))
        {
            if (_on)
                using (Brush b = Ui.Acc(box)) g.FillPath(b, p);
            else
            {
                using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
                using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
            }
        }

        int d = Height - 10;
        int x = _on ? Width - d - 5 : 5;
        using (Brush b = new SolidBrush(_on ? Ui.INK : Color.FromArgb(195, 203, 219)))
            g.FillEllipse(b, x, 5, d, d);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _on = !_on; Invalidate(); Fire();
        base.OnMouseDown(e);
    }
}

// Surekli deger: ray + dolu kisim + tutamak. Basili tutup surukleyerek de calisir.
//
// Sagda DEGER YAZISI durur (2026-08-13). Once yalnizca tutamak vardi ve sayi
// hicbir yerde gorunmuyordu: "Arka plan" kaydiricisi sol uctayken kullanici
// bunun kapali mi bozuk mu oldugunu ayirt edemiyordu, "Boyut"ta ise secilen
// olcegi geri okumanin yolu yoktu (olculdu 2026-08-13, ekran goruntusu).
class Slide : Tiny
{
    const int TEXT_W = 46;      // sagda sayiya ayrilan sabit sutun

    readonly int _min, _max;
    int _val;
    bool _drag;

    // Sayinin sonuna eklenir ("%"). Bos birakilirsa cikplak sayi yazilir.
    public string Suffix = "";
    // 0'in ozel anlami varsa (or. "kapali") sayi yerine bu yazi cikar.
    public string ZeroText;

    public Slide(int min, int max, int val, int width)
    {
        _min = min; _max = max; _val = val;
        Size = new Size(width, 24);
    }

    public int Value
    {
        get { return _val; }
        set { _val = Clamp(value); Invalidate(); }
    }

    int Clamp(int v)
    {
        if (v < _min) return _min;
        if (v > _max) return _max;
        return v;
    }

    int TrackW { get { return Math.Max(20, Width - TEXT_W); } }

    int KnobX()
    {
        float t = (_val - _min) / (float)Math.Max(1, _max - _min);
        return 7 + (int)Math.Round(t * (TrackW - 14));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        int cy = Height / 2;
        int tw = TrackW;
        Rectangle track = new Rectangle(0, cy - 3, tw - 1, 6);
        using (GraphicsPath p = BarRenderer.Rounded(track, 3))
        {
            using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
            using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
        }

        int kx = KnobX();
        if (kx > 4)
        {
            Rectangle fill = new Rectangle(1, cy - 2, kx, 4);
            using (GraphicsPath p = BarRenderer.Rounded(fill, 2))
            using (Brush b = Ui.Fill(new Rectangle(0, cy - 2, Math.Max(2, tw), 4)))
                g.FillPath(b, p);
        }

        // Tutamagin cevresinde soluk vurgu halkasi: koyu zeminde 16 px'lik beyaz
        // daire tek basina "yapistirilmis" duruyordu.
        using (Brush b = new SolidBrush(Color.FromArgb(56, Ui.ACCENT)))
            g.FillEllipse(b, kx - 11, cy - 11, 22, 22);
        using (Brush b = new SolidBrush(Ui.KNOB))
            g.FillEllipse(b, kx - 8, cy - 8, 16, 16);

        string txt = (_val == 0 && ZeroText != null)
            ? ZeroText
            : _val.ToString(CultureInfo.InvariantCulture) + Suffix;
        // Sayi monospace: kaydirirken 9 -> 10 gecisinde metin yatay ziplamasin.
        TextRenderer.DrawText(g, txt, _val == 0 && ZeroText != null ? Ui.F : Ui.FN,
            new Rectangle(tw, 0, TEXT_W, Height), Color.FromArgb(207, 214, 228),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding);
    }

    void SetFromX(int x)
    {
        float t = (x - 7) / (float)Math.Max(1, TrackW - 14);
        int v = _min + (int)Math.Round(t * (_max - _min));
        v = Clamp(v);
        if (v != _val) { _val = v; Invalidate(); Fire(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    { _drag = true; SetFromX(e.X); base.OnMouseDown(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    { if (_drag) SetFromX(e.X); base.OnMouseMove(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    { _drag = false; base.OnMouseUp(e); }
}

// Sayisal deger: "-  95 C  +". Esikler icin kaydiricidan iyi -- tam sayi onemli.
class Spin : Tiny
{
    readonly int _min, _max, _step;
    readonly string _suffix;
    int _val;
    string _zeroText;

    public Spin(int min, int max, int step, int val, string suffix)
    {
        _min = min; _max = max; _step = step; _val = val; _suffix = suffix;
        Size = new Size(122, 30);
    }

    // 0 ozel anlam tasiyorsa (or. "tekrar yok") sayi yerine o yazi cikar.
    public string ZeroText
    {
        get { return _zeroText; }
        set { _zeroText = value; Invalidate(); }
    }

    public int Value
    {
        get { return _val; }
        set { _val = AlarmConfig.Clamp(value, _min, _max); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        using (GraphicsPath p = BarRenderer.Rounded(
            new Rectangle(0, 0, Width - 1, Height - 1), 9))
        {
            using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
            using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
        }

        Color arrow = Enabled ? Ui.TEXT : Ui.MUTED;
        Center(g, "-", Ui.FB, new Rectangle(0, 0, 32, Height), _val > _min ? arrow : Ui.MUTED);
        Center(g, "+", Ui.FB, new Rectangle(Width - 32, 0, 32, Height),
            _val < _max ? arrow : Ui.MUTED);

        bool zero = _val == 0 && _zeroText != null;
        string txt = zero
            ? _zeroText
            : _val.ToString(CultureInfo.InvariantCulture) + _suffix;
        Center(g, txt, zero ? Ui.F : Ui.FN, new Rectangle(32, 0, Width - 64, Height),
            Enabled ? Ui.TEXT : Ui.MUTED);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (!Enabled) return;
        int v = _val;
        if (e.X < 32) v -= _step;
        else if (e.X > Width - 32) v += _step;
        v = AlarmConfig.Clamp(v, _min, _max);
        if (v != _val) { _val = v; Invalidate(); Fire(); }
        base.OnMouseDown(e);
    }
}

// Renk noktalari: 0 anlamli (uc renk), 1..6 hazir ton, 7 ozel.
class Swatches : Tiny
{
    public const int CUSTOM = 7;
    const int D = 22, GAP = 32;
    int _index;
    int _customArgb;

    public Swatches(int index, int customArgb)
    {
        _index = index; _customArgb = customArgb;
        // +6 genislik / +3 sol pay: secim halkasi dairenin 3 px DISINA ciziliyor
        // (asagida x - 3). Pay olmadan ILK dairenin halkasi kontrolun disina
        // tasip kirpiliyordu -- "anlamli" mod secili oldugunda gorunen buydu
        // (kullanici bildirdi 2026-08-13, ekran goruntusu).
        Size = new Size(GAP * 8 + 6, 30);
    }

    public int Index
    {
        get { return _index; }
        set { _index = value; Invalidate(); }
    }

    public int CustomArgb
    {
        get { return _customArgb; }
        set { _customArgb = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        int cy = (Height - D) / 2;
        for (int i = 0; i < 8; i++)
        {
            int x = 3 + i * GAP;
            Rectangle r = new Rectangle(x, cy, D, D);

            if (i == 0)
            {
                // Anlamli mod: uc esik rengi tek noktada.
                using (Brush b = new SolidBrush(BarRenderer.TONES[3]))
                    g.FillPie(b, r, 90, 120);
                using (Brush b = new SolidBrush(BarRenderer.TONES[4]))
                    g.FillPie(b, r, 210, 120);
                using (Brush b = new SolidBrush(BarRenderer.TONES[5]))
                    g.FillPie(b, r, 330, 120);
            }
            else if (i == CUSTOM)
            {
                Color cc = Color.FromArgb(_customArgb);
                using (Brush b = new SolidBrush(cc))
                    g.FillEllipse(b, r);
                // Arti isareti zemine gore secilir: acik renkte beyaz cizgi gorunmuyordu
                // (varsayilan ozel renk zaten acik gri, 2026-08-09'da olculdu).
                bool light = (cc.R * 299 + cc.G * 587 + cc.B * 114) / 1000 > 140;
                using (Pen p = new Pen(light
                    ? Color.FromArgb(190, 20, 24, 30)
                    : Color.FromArgb(210, 255, 255, 255), 1.6f))
                {
                    g.DrawLine(p, x + D / 2, cy + 5, x + D / 2, cy + D - 5);
                    g.DrawLine(p, x + 5, cy + D / 2, x + D - 5, cy + D / 2);
                }
            }
            else
            {
                using (Brush b = new SolidBrush(BarRenderer.TONES[i]))
                    g.FillEllipse(b, r);
            }

            if (i == _index)
                using (Pen p = new Pen(Ui.ACCENT, 2f))
                    g.DrawEllipse(p, x - 3, cy - 3, D + 5, D + 5);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = (e.X - 3) / GAP;
        if (i < 0 || i > CUSTOM) return;
        _index = i; Invalidate(); Fire();
        base.OnMouseDown(e);
    }
}

// Cok secimli kucuk etiketler (tepsi ikonlari): her biri bagimsiz acilip kapanir.
class Chips : Tiny
{
    readonly string[] _labels;
    readonly int[] _vals;
    readonly int[] _x;
    readonly int[] _w;
    int _mask;

    // Istege bagli RENK NOKTASI. Grafik sekmesinde cipin solundaki nokta, o
    // serinin grafikteki cizgi rengidir -- yani cip yalnizca "acik/kapali"
    // degil, hangi cizgiyi actigini da soyler. Renk verilmezse (tepsi karolari)
    // nokta cizilmez, davranis eskisi gibi kalir.
    readonly Color[] _dots;

    public Chips(string[] labels, int[] vals, int mask)
        : this(labels, vals, mask, null) { }

    // Renkler CTOR'DA veriliyor, sonradan atanmiyor: genislik burada olculuyor
    // ve nokta payi ancak nokta VARSA eklenmeli. Onceki hali payi kosulsuz
    // ekliyordu -> tepsi cip sirasi 6 x 12 px genisledi ve "Ikonlar" etiketinin
    // uzerine bindi (kullanici bildirdi 2026-08-13).
    public Chips(string[] labels, int[] vals, int mask, Color[] dots)
    {
        _labels = labels; _vals = vals; _mask = mask; _dots = dots;
        _x = new int[labels.Length];
        _w = new int[labels.Length];

        int x = 0;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
            for (int i = 0; i < labels.Length; i++)
            {
                int tw = TextRenderer.MeasureText(g, labels[i], Ui.F).Width;
                _x[i] = x; _w[i] = tw + 20 + (dots != null ? 12 : 0);
                x += _w[i] + 6;
            }
        Size = new Size(x, 30);
    }

    public int Mask
    {
        get { return _mask; }
        set { _mask = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        for (int i = 0; i < _labels.Length; i++)
        {
            bool on = (_mask & _vals[i]) != 0;
            Rectangle box = new Rectangle(_x[i], 0, _w[i] - 1, Height - 1);
            using (GraphicsPath p = BarRenderer.Rounded(box, Height / 2))
            {
                if (on)
                    using (Brush b = Ui.Acc(box)) g.FillPath(b, p);
                else
                {
                    using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
                    using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
                }
            }

            int textLeft = _x[i];
            if (_dots != null && i < _dots.Length)
            {
                // Nokta kapaliyken de RENKLI kalir (soluk degil): kullanicinin
                // "hangi renk hangi seri" esleshtirmesini acmadan once yapabilmesi
                // gerekiyor, yoksa rengi ogrenmek icin acmak zorunda kalir.
                using (Brush db = new SolidBrush(on ? Ui.INK : _dots[i]))
                    g.FillEllipse(db, _x[i] + 10, Height / 2 - 3, 7, 7);
                textLeft += 12;
            }
            Center(g, _labels[i], on ? Ui.FB : Ui.F,
                new Rectangle(textLeft, 0, _w[i] - (textLeft - _x[i]), Height),
                on ? Ui.INK : Ui.MUTED);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        for (int i = 0; i < _labels.Length; i++)
            if (e.X >= _x[i] && e.X < _x[i] + _w[i])
            {
                _mask ^= _vals[i];
                Invalidate(); Fire();
                break;
            }
        base.OnMouseDown(e);
    }
}

// Kucuk "?" dugmesi. Bir satirin ETIKETININ yanina konur; tiklaninca aciklama
// balonu acilir. Neden ToolTip DEGIL: WinForms ToolTip sistem renklerine kaciyor
// (koyu temada beyaz kutu) ve dokunmatik/uzun metinde okunmuyor -- kontrol takiminin
// tamami bu yuzden owner-draw (bkz. Tiny).
class Hint : Tiny
{
    public string Body = "";

    public Hint() { Size = new Size(18, 18); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        using (Brush b = new SolidBrush(Ui.TRACK))
            g.FillEllipse(b, 0, 0, Width - 1, Height - 1);
        Center(g, "?", Ui.FB, new Rectangle(0, 0, Width, Height), Ui.MUTED);
    }

    // Fire() DOGRUDAN cagrilmiyor, mesaj kuyruguna atiliyor. Sebep: dinleyici
    // kipli (modal) bir pencere aciyor ve biz hala MouseDown'in ICINDEYIZ --
    // Panel bu sirada fareyi YAKALAMIS durumda. Yakalama surerken modal pencere
    // acmak WinForms'ta tikin geri kalanini (MouseUp/Click) yeni pencereye
    // tasiyor; balon kendi acilisina sebep olan tiki yiyip aninda kapanabiliyor.
    // BeginInvoke ile once bu tik biter, sonra pencere acilir.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        BeginInvoke(new MethodInvoker(delegate { Fire(); }));
    }
}

// Kisilmayi ANLATAN minyatur grafik. Egri SABIT bir ornektir, OLCUM DEGIL --
// altinda "ornek" etiketi var ve canli veriyle karistirilmamali (kisit 5: ekranda
// olcum gibi duran sey olcum OLMALI). Gercek gecmis grafigi ayri bir is (Faz 2).
//
// Renkler urunun kendi anlam paletinden: TONES[3] yesil = istedigini aliyor,
// TONES[5] kirmizi = %100'un altina dustu. Yeni bir renk dili icat edilmiyor.
class HintChart : Panel
{
    // Once nominalin ustunde (turbo), sonra sinira carpip cokuyor, sonra toparliyor.
    static readonly int[] R = new int[] {
        130, 132, 129, 131, 128, 131, 129, 127,
        112,  92,  74,  68,  66,  70,  67,  71,
         88, 110, 126, 130, 129, 131 };

    public HintChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.BG;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        const int LEFT = 36, TOP = 10, BOT = 20;
        const float LO = 55f, HI = 145f;
        int w = Width - LEFT - 10;
        int h = Height - TOP - BOT;
        if (w < 20 || h < 20) return;

        // %100 = "yonganin istedigini aldigi" cizgi. Grafigin TEK referansi bu.
        int y100 = TOP + (int)Math.Round((HI - 100f) / (HI - LO) * h);
        // Ui.LINE (38,42,50) zemine (20,22,26) karisiyordu -- cizgi GORUNMUYORDU,
        // yalniz "%100" etiketi duruyordu ve grafigin referansi okunmuyordu
        // (kullanici bildirdi 2026-08-13). Yariya kadar soluk MUTED gorunur ama
        // egriyle yarismaz.
        using (Pen p = new Pen(Color.FromArgb(120, Ui.MUTED)))
        {
            p.DashStyle = DashStyle.Dash;
            g.DrawLine(p, LEFT, y100, LEFT + w, y100);
        }
        // Cizginin uzerinde DEGERI durur ("100"), olculen BUYUKLUK alt yazidadir.
        // Ikisini tek etikete sikistirmak (ornegin "CPU Speed %") cizginin hangi
        // deger oldugunu kaybettiriyordu -- oysa grafigin butun anlami o kesisim.
        TextRenderer.DrawText(g, "%100", Ui.FS, new Point(2, y100 - 8), Ui.MUTED,
            TextFormatFlags.NoPadding);

        PointF[] pts = new PointF[R.Length];
        for (int i = 0; i < R.Length; i++)
        {
            float v = R[i];
            if (v < LO) v = LO;
            if (v > HI) v = HI;
            pts[i] = new PointF(LEFT + w * i / (float)(R.Length - 1),
                                TOP + (HI - v) / (HI - LO) * h);
        }

        using (Pen ok = new Pen(BarRenderer.TONES[3], 2f))
        using (Pen bad = new Pen(BarRenderer.TONES[5], 2f))
        {
            ok.StartCap = LineCap.Round; ok.EndCap = LineCap.Round;
            bad.StartCap = LineCap.Round; bad.EndCap = LineCap.Round;
            // Renk TAM %100 CIZGISINDE degisir. Once segmentin tamami bir renkti;
            // esigi kesen segment butun halinde kirmizi cizildigi icin kirmizi
            // cizginin USTUNDE basliyor gibi gorunuyordu (kullanici fark etti).
            for (int i = 1; i < pts.Length; i++)
            {
                PointF a1 = pts[i - 1], b1 = pts[i];
                bool loA = R[i - 1] < 100, loB = R[i] < 100;
                if (loA == loB) { g.DrawLine(loA ? bad : ok, a1, b1); continue; }
                float t = (100f - R[i - 1]) / (float)(R[i] - R[i - 1]);
                PointF m = new PointF(a1.X + (b1.X - a1.X) * t, y100);
                g.DrawLine(loA ? bad : ok, a1, m);
                g.DrawLine(loB ? bad : ok, m, b1);
            }
        }

        int mi = 0;
        for (int i = 1; i < R.Length; i++) if (R[i] < R[mi]) mi = i;
        PointF d = pts[mi];
        using (Brush b = new SolidBrush(BarRenderer.TONES[5]))
            g.FillEllipse(b, d.X - 3f, d.Y - 3f, 6f, 6f);

        string lbl = T.S("throttle", "kisilma");
        Size ls = TextRenderer.MeasureText(lbl, Ui.FB);
        // 30 -> 46: eski aralikta etiket, dipten sonra YUKSELEN kirmizi kolun
        // uzerine biniyordu (kullanici bildirdi 2026-08-13). 46'da egri o
        // yukseklikte coktan %100'un ustune cikmis oluyor, yazi bos alana denk gelir.
        int tx = (int)d.X + 46;
        bool right = tx + ls.Width <= Width - 6;
        if (!right) tx = (int)d.X - 46 - ls.Width;
        int ty = (int)d.Y - ls.Height / 2;
        TextRenderer.DrawText(g, lbl, Ui.FB, new Point(tx, ty), BarRenderer.TONES[5],
            TextFormatFlags.NoPadding);

        using (Pen ar = new Pen(BarRenderer.TONES[5], 1.6f))
        {
            ar.EndCap = LineCap.ArrowAnchor;
            float sx = right ? tx - 5 : tx + ls.Width + 5;
            float ex = right ? d.X + 6 : d.X - 6;
            g.DrawLine(ar, sx, d.Y, ex, d.Y);
        }

        // Bu bir ornek, olcum degil -- yazmazsak kullanici canli veri sanir.
        TextRenderer.DrawText(g,
            T.S("example -- CPU speed (% of nominal)",
                "ornek -- CPU hizi (nominalin %'si)"), Ui.FS,
            new Point(LEFT, Height - BOT + 2), Ui.MUTED, TextFormatFlags.NoPadding);
    }
}

// Balonun sag ust kapatma isareti. Owner-draw, cunku WinForms dugmesi koyu
// temada sistem renklerine kaciyor (kontrol takiminin tamami bu yuzden Tiny).
class XBtn : Tiny
{
    bool _hot;

    public XBtn() { Size = new Size(16, 16); }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        using (Pen p = new Pen(_hot ? Ui.TEXT : Ui.MUTED, 1.6f))
        {
            g.DrawLine(p, 4, 4, Width - 5, Height - 5);
            g.DrawLine(p, Width - 5, 4, 4, Height - 5);
        }
    }

    // Fire() gecikmeli DEGIL: burada acilan bir pencere yok, yalniz Close().
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Fire();
    }
}

// Aciklama balonu. Kipli (modal) ACILIR ve HERHANGI bir tikla/tusla kapanir.
// Kipli olmasi sart degil ama ayar penceresi odak kaybinda KENDINI KAPATIYOR
// (OnDeactivate) -- kipsiz bir balon acmak ayar penceresini altindan kapatirdi.
// Renk secicide de ayni tuzak vardi, cozumu de ayni (_modal bayragi).
class HintPopup : Form
{
    const int W = 380, PAD = 18, CHART_H = 112;

    // chart: aciklamanin basina minyatur ornek grafik konur. Metin "%100'un
    // altina duserse" diyor; sekli gormeden bu cumle soyut kaliyor.
    public HintPopup(string title, string body, bool chart)
    {
        Text = title;                   // borderless'ta cizilmez, tani icin
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Ui.BG;
        KeyPreview = true;

        Label t = new Label();
        t.Text = title;
        t.Font = Ui.FB; t.ForeColor = Ui.TEXT;
        t.BackColor = Color.Transparent;
        t.AutoSize = false;
        t.Location = new Point(PAD, PAD);
        t.Size = new Size(W - PAD * 2 - 24, 22);   // X'e yer birak
        Controls.Add(t);

        // Sag ust X. Baska yere tiklayinca kapanma ZATEN var; bu, kapatmanin
        // GORUNUR yolu -- kullanici pencerenin nasil kapandigini tahmin etmek
        // zorunda kalmamali (istek 2026-08-13).
        XBtn x = new XBtn();
        x.Location = new Point(W - PAD - 16, PAD);
        x.Changed += delegate { Close(); };
        Controls.Add(x);

        int top = PAD + 26;
        if (chart)
        {
            HintChart c = new HintChart();
            c.Location = new Point(PAD, top);
            c.Size = new Size(W - PAD * 2, CHART_H);
            Controls.Add(c);
            top += CHART_H + 10;
        }

        Label l = new Label();
        l.Text = body;
        l.Font = Ui.F; l.ForeColor = Ui.MUTED;
        l.BackColor = Color.Transparent;
        l.AutoSize = false;
        int h = TextRenderer.MeasureText(body, Ui.F, new Size(W - PAD * 2, 0),
            TextFormatFlags.WordBreak).Height;
        l.Location = new Point(PAD, top);
        l.Size = new Size(W - PAD * 2, h);
        Controls.Add(l);

        ClientSize = new Size(W, top + h + PAD);

        _title = t; _body = l;
    }

    readonly Label _title, _body;

    // Kapatma baglantilari CTOR'DA DEGIL, pencere GORUNDUKTEN sonra kuruluyor.
    // Sebep: balon bir MouseDown isleyicisinin icinden aciliyor ve o tikin
    // MouseUp/Click parcasi HENUZ BITMEMIS oluyor -- ctor'da baglanirsa yeni
    // pencere kendi acilisina sebep olan tiki yiyip ANINDA kapaniyordu; balon
    // hic gorunmedi (ekran goruntusuyle olculdu 2026-08-13).
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        EventHandler close = delegate { Close(); };
        Click += close;
        _title.Click += close;
        _body.Click += close;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen p = new Pen(Ui.LINE))
            e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void OnKeyDown(KeyEventArgs e) { Close(); }
}

// CANLI grafik: History halkasindan okur. HintChart ile karistirilmamali --
// oradaki egri sabit bir ORNEKTI, burada gercek olcum var.
//
// Tek eksen 0..100 kullaniliyor ve bu bilincli: cizilen her seri (yuk %, sicaklik
// C, RAM %, kisilma %) pratikte bu araliktadir. Ikinci bir eksen eklemek 526 px
// genisliginde okunmuyor; hangi cizginin ne oldugu RENKTEN anlasilir (tepsi
// kimlik renkleriyle AYNI renkler).
//
// NaN cizilmez: cizgi orada KESILIR. Bosluk "olcum yoktu" demektir ve sifira
// inen bir cizgiden farklidir (kisit 5).
class Chart : Panel
{
    readonly History _h;
    int _mask;
    int _seconds = 60;

    public Chart(History h, int mask)
    {
        _h = h; _mask = mask;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.BG;
    }

    public int Mask { get { return _mask; } set { _mask = value; Invalidate(); } }
    public int Seconds { get { return _seconds; } set { _seconds = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        const int LEFT = 30, TOP = 8, BOT = 16;
        int w = Width - LEFT - 8;
        int h = Height - TOP - BOT;
        if (w < 40 || h < 40) return;

        // Yatay izgara 0/25/50/75/100
        using (Pen grid = new Pen(Ui.LINE))
            for (int v = 0; v <= 100; v += 25)
            {
                int y = TOP + (int)Math.Round((100 - v) / 100.0 * h);
                // Taban cizgisi duz, ara cizgiler KESIKLI: boylece 0 ve 100
                // sinirlari, aradaki yardimci cizgilerden ayirt ediliyor.
                grid.DashStyle = (v == 0 || v == 100) ? DashStyle.Solid : DashStyle.Dot;
                g.DrawLine(grid, LEFT, y, LEFT + w, y);
                TextRenderer.DrawText(g, v.ToString(CultureInfo.InvariantCulture), Ui.FS,
                    new Point(2, y - 8), Ui.MUTED, TextFormatFlags.NoPadding);
            }

        int[] avail = History.Available();
        bool anyData = false;
        for (int k = 0; k < avail.Length; k++)
        {
            int se = avail[k];
            if ((_mask & (1 << se)) == 0) continue;
            float[] d = _h.Window(se, _seconds);
            if (d.Length < 2) continue;

            Color sc = History.Color(se);
            using (Pen p = new Pen(sc, 1.8f))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                float px = 0, py = 0; bool have = false;
                // Kesintisiz parcalar ayri ayri doldurulur: NaN bosluklarinda
                // dolgu da kesilmeli, yoksa olcum olmayan araligi doluymus gibi
                // gosterirdik (kisit 5).
                List<PointF> run = new List<PointF>();
                for (int i = 0; i < d.Length; i++)
                {
                    float v = d[i];
                    if (float.IsNaN(v))
                    {
                        FillRun(g, run, sc, TOP + h);
                        run.Clear(); have = false; continue;
                    }
                    anyData = true;
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    // Sag kenar = SIMDI. Pencere dolmadiysa egri sagda biter,
                    // sola dogru kisa kalir -- eksigi doldurmak uydurma olurdu.
                    float x = LEFT + w - (d.Length - 1 - i) * (w / (float)Math.Max(1, _seconds - 1));
                    float y = TOP + (100f - v) / 100f * h;
                    run.Add(new PointF(x, y));
                    if (have) g.DrawLine(p, px, py, x, y);
                    px = x; py = y; have = true;
                }
                FillRun(g, run, sc, TOP + h);
            }
        }

        if (!anyData)
            Center(g, T.S("collecting...", "veri toplaniyor..."),
                new Rectangle(LEFT, TOP, w, h));
    }

    // Cizginin altina yumusak gradyan dolgu. Yalniz gorsel: veri eklemez,
    // eksenin dolu tarafini gosterir ve ust uste binen iki seriyi ayirmayi
    // kolaylastirir (alfa dusuk tutuldu ki alttaki cizgi kaybolmasin).
    static void FillRun(Graphics g, List<PointF> run, Color c, float baseY)
    {
        if (run.Count < 2) return;
        PointF[] poly = new PointF[run.Count + 2];
        for (int i = 0; i < run.Count; i++) poly[i] = run[i];
        poly[run.Count] = new PointF(run[run.Count - 1].X, baseY);
        poly[run.Count + 1] = new PointF(run[0].X, baseY);

        float top = baseY;
        for (int i = 0; i < run.Count; i++) if (run[i].Y < top) top = run[i].Y;
        if (baseY - top < 2) return;

        using (LinearGradientBrush b = new LinearGradientBrush(
            new PointF(0, top), new PointF(0, baseY),
            Color.FromArgb(70, c), Color.FromArgb(0, c)))
            g.FillPolygon(b, poly);
    }

    static void Center(Graphics g, string s, Rectangle r)
    {
        TextRenderer.DrawText(g, s, Ui.F, r, Ui.MUTED,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// Tek secimli hap siras. Chips'ten farki: maske degil TEK indeks tutar ve
// tiklama bir onceki secimi kaldirir. Seg yerine bu kullaniliyor cunku Seg
// genisligi esit bolerdi -- alti secenegin etiketleri esit uzunlukta degil ve
// dar segmentte kirpilirdi. Genislik simaza SATIR ATLAR: Turkce etiketler
// Ingilizce'den uzun, tek satira sigacagini VARSAYMAK yerine olculuyor.
class Pills : Tiny
{
    const int H = 30, GAP = 6, PAD = 20;

    readonly string[] _labels;
    readonly int[] _x;
    readonly int[] _y;
    readonly int[] _w;
    int _index;

    public Pills(string[] labels, int index, int maxWidth)
    {
        _labels = labels; _index = index;
        _x = new int[labels.Length];
        _y = new int[labels.Length];
        _w = new int[labels.Length];

        int x = 0, row = 0, used = 0;
        using (Bitmap bmp = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(bmp))
            for (int i = 0; i < labels.Length; i++)
            {
                int w = TextRenderer.MeasureText(g, labels[i], Ui.F).Width + PAD;
                if (x > 0 && x + w > maxWidth) { row++; x = 0; }
                _x[i] = x; _y[i] = row * (H + GAP); _w[i] = w;
                x += w + GAP;
                if (x - GAP > used) used = x - GAP;
            }
        Size = new Size(used, (row + 1) * (H + GAP) - GAP);
    }

    public int Index
    {
        get { return _index; }
        set { _index = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        for (int i = 0; i < _labels.Length; i++)
        {
            bool on = i == _index;
            Rectangle box = new Rectangle(_x[i], _y[i], _w[i] - 1, H - 1);
            using (GraphicsPath p = BarRenderer.Rounded(box, H / 2))
            {
                if (on)
                    using (Brush b = Ui.Acc(box)) g.FillPath(b, p);
                else
                {
                    using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
                    using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, p);
                }
            }
            Center(g, _labels[i], on ? Ui.FB : Ui.F,
                new Rectangle(_x[i], _y[i], _w[i], H),
                on ? Ui.INK : Ui.MUTED);
        }
    }

    // Ayni hapa tekrar tiklamak da Fire eder: secim degismese bile kullanici
    // sesi TEKRAR DINLEMEK istiyor olabilir (bu kontrolun onizlemesi calmaktir).
    protected override void OnMouseDown(MouseEventArgs e)
    {
        for (int i = 0; i < _labels.Length; i++)
            if (e.X >= _x[i] && e.X < _x[i] + _w[i] &&
                e.Y >= _y[i] && e.Y < _y[i] + H)
            {
                _index = i;
                Invalidate(); Fire();
                break;
            }
        base.OnMouseDown(e);
    }
}

// Kose/kenar izgarasi. Metin yerine SEKIL: kucuk bir ekran ve cubugun oturacagi
// yerde bir isaret. Ortadaki hucre bos -- ekranin ortasinda duran durum cubugu
// anlamli degil.
class PosGrid : Tiny
{
    const int CW = 70, CH = 50;
    readonly int[,] _g;
    int _val;

    public PosGrid(int val)
    {
        _val = val;
        _g = new int[3, 3] {
            { BarForm.A_TOP_LEFT,    BarForm.A_TOP_CENTER,    BarForm.A_TOP_RIGHT },
            { BarForm.A_LEFT,        -1,                      BarForm.A_RIGHT },
            { BarForm.A_BOTTOM_LEFT, BarForm.A_BOTTOM_CENTER, BarForm.A_BOTTOM_RIGHT } };
        Size = new Size(CW * 3, CH * 3);
    }

    public int Value
    {
        get { return _val; }
        set { _val = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                int val = _g[r, c];
                if (val < 0) continue;
                bool sel = _val == val;

                Rectangle scr = new Rectangle(c * CW + 4, r * CH + 4, CW - 10, CH - 10);
                using (GraphicsPath rp = BarRenderer.Rounded(scr, 5))
                {
                    if (sel)
                        using (Brush b = new SolidBrush(Color.FromArgb(26, Ui.ACCENT)))
                            g.FillPath(b, rp);
                    using (Pen p = new Pen(sel ? Ui.ACCENT : Ui.TRACKB))
                        g.DrawPath(p, rp);
                }

                int mw = 16, mh = 4;
                int mx = c == 0 ? scr.Left + 3
                       : c == 1 ? scr.Left + (scr.Width - mw) / 2
                                : scr.Right - mw - 3;
                int my = r == 0 ? scr.Top + 3
                       : r == 1 ? scr.Top + (scr.Height - mh) / 2
                                : scr.Bottom - mh - 3;
                using (Brush b = new SolidBrush(sel ? Ui.ACCENT : Ui.MUTED))
                    g.FillRectangle(b, mx, my, mw, mh);
            }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int c = e.X / CW, r = e.Y / CH;
        if (r < 0 || r > 2 || c < 0 || c > 2) return;
        int val = _g[r, c];
        if (val < 0) return;
        _val = val; Invalidate(); Fire();
        base.OnMouseDown(e);
    }
}

class Btn : Tiny
{
    public bool Primary;

    public Btn(string text, int width)
    {
        Text = text;
        Size = new Size(width, 32);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = BarRenderer.Rounded(box, 9))
        {
            if (Primary)
                using (Brush b = Ui.Acc(box)) g.FillPath(b, p);
            else
            {
                using (Brush b = new SolidBrush(Ui.TRACK)) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(46, 52, 63))) g.DrawPath(pen, p);
            }
        }
        Center(g, Text, Ui.FB, new Rectangle(0, 0, Width, Height),
            Primary ? Ui.INK : Color.FromArgb(207, 214, 228));
    }

    protected override void OnMouseDown(MouseEventArgs e) { Fire(); base.OnMouseDown(e); }
}

// Sol sekme seridi.
class Rail : Tiny
{
    const int H = 46;
    readonly string[] _items;
    readonly int[] _glyphs;
    int _index;

    // Satirin sagindaki kucuk uyari noktasi (alarm kurulu mu). Dizi verilmezse
    // hicbir sey cizilmez -- serit baska yerlerde de kullanilabilsin.
    public bool[] Dots;

    // Ikonlar Windows'un KENDI ikon fontundan geliyor (Segoe MDL2 Assets), cizim
    // koduyla degil: bes vektor glifi elle cizmek ~100 satir olurdu ve DPI'da
    // bozulurdu. Font sistemde varsa kullanilir, YOKSA sessizce yalniz metin
    // cizilir -- eksik font kutucuk gosterirdi (kontrol edildi, bkz. IconFont).
    // Kod noktalari GOZLE secildi (glyphs.png / glyphs2.png, 2026-08-13):
    // E790 palet | E759 tasi | E7C4 panel | EA8F zil | E9D2 alan grafigi.
    static readonly int[] GLYPHS = new int[] { 0xE790, 0xE759, 0xE7C4, 0xEA8F, 0xE9D2 };

    static Font _icon;
    static bool _iconTried;

    static Font IconFont()
    {
        if (_iconTried) return _icon;
        _iconTried = true;
        try
        {
            Font f = new Font("Segoe MDL2 Assets", 11f);
            // GDI+ font yoksa SESSIZCE baska bir fontu koyar; adi karsilastirarak
            // gercekten bulundugunu dogruluyoruz, yoksa ikon cizilmez.
            if (f.Name == "Segoe MDL2 Assets") _icon = f;
        }
        catch { }
        return _icon;
    }

    public Rail(string[] items)
    {
        _items = items;
        _glyphs = GLYPHS;
        BackColor = Ui.RAIL;
    }

    public int Index
    {
        get { return _index; }
        set { _index = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Serit duz renk DEGIL: ustten alta cok hafif koyulasan bir gecis, sayfa
        // ile arasindaki siniri cizgiye ihtiyac duymadan belli ediyor.
        using (LinearGradientBrush bg = new LinearGradientBrush(
            new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
            Ui.RAIL, Ui.RAIL2, LinearGradientMode.Vertical))
            g.FillRectangle(bg, 0, 0, Width, Height);

        Font icon = IconFont();

        for (int i = 0; i < _items.Length; i++)
        {
            int y = 10 + i * H;
            bool sel = i == _index;

            // Secili satirin ARKASINA soluk vurgu zemini (v0 taslagindan alinan
            // tek yapisal fikir). Vurgu cubugu duruyor: zemin tek basina yeterince
            // guclu degil, cubuk tek basina da satiri "secili" gostermiyordu.
            if (sel)
            {
                Rectangle bgr = new Rectangle(10, y + 3, Width - 20, H - 8);
                using (GraphicsPath bg = BarRenderer.Rounded(bgr, 10))
                {
                    // Yatay gecis: solda turkuaz, sagda mor -- ikisi de cok soluk.
                    using (LinearGradientBrush b = new LinearGradientBrush(bgr,
                        Color.FromArgb(40, Ui.ACCENT), Color.FromArgb(26, Ui.ACCENT3),
                        LinearGradientMode.Horizontal))
                        g.FillPath(b, bg);
                    using (Pen pen = new Pen(Color.FromArgb(56, Ui.ACCENT)))
                        g.DrawPath(pen, bg);
                }
                Rectangle bar = new Rectangle(0, y + 12, 4, H - 24);
                using (GraphicsPath p = BarRenderer.Rounded(bar, 2))
                using (LinearGradientBrush b = new LinearGradientBrush(bar,
                    Ui.ACCENT, Ui.ACCENT3, LinearGradientMode.Vertical))
                    g.FillPath(b, p);
            }

            int tx = 22;
            if (icon != null && i < _glyphs.Length)
            {
                TextRenderer.DrawText(g, ((char)_glyphs[i]).ToString(), icon,
                    new Point(22, y + (H - 18) / 2), sel ? Ui.ACCENT : Ui.MUTED,
                    TextFormatFlags.NoPadding);
                tx = 48;
            }
            TextRenderer.DrawText(g, _items[i], sel ? Ui.FB : Ui.F,
                new Point(tx, y + (H - 18) / 2), sel ? Ui.BRIGHT : Ui.MUTED);

            if (Dots != null && i < Dots.Length && Dots[i])
                using (Brush b = new SolidBrush(Color.FromArgb(255, 118, 118)))
                    g.FillEllipse(b, Width - 24, y + H / 2 - 4, 7, 7);
        }

        using (Pen p = new Pen(Ui.LINE))
            g.DrawLine(p, Width - 1, 0, Width - 1, Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = (e.Y - 10) / H;
        if (i < 0 || i >= _items.Length) return;
        if (i != _index) { _index = i; Invalidate(); Fire(); }
        base.OnMouseDown(e);
    }
}

// Tepsi ikonlarinin GERCEK boyutta onizlemesi, gorev cubugu zemininde.
class IconPeek : Tiny
{
    public Style St;

    public IconPeek(Style st)
    {
        St = st;
        Cursor = Cursors.Default;
        int px = TrayTiles.IconPx();
        Size = new Size(TrayTiles.KINDS.Length * (px + 8) + 12, px + 12);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        int px = TrayTiles.IconPx();
        using (Brush b = new SolidBrush(TrayTiles.TaskbarBg()))
            g.FillRectangle(b, 0, 0, Width, Height);

        // Ornek degerler GERCEK esiklerden gecirilir: onizleme, gercekte ne gorecegini
        // gostermeli. 44 yesil, 82 kehribar/kirmizi -- hangisi oldugu metrige gore
        // degisir, tipki tepside oldugu gibi.
        float[] sampleV = new float[] { 71f, 82f, 44f, 63f, 58f };
        string[] sample = new string[] { "71", "82", "44", "63", "58" };
        int x = 6;
        for (int i = 0; i < TrayTiles.KINDS.Length; i++)
        {
            Color c = BarRenderer.LevelColor(
                BarRenderer.LevelOf(TrayTiles.KINDS[i], sampleV[i % sampleV.Length]),
                St, BarRenderer.ToneOf(St), TrayTiles.IsLightTaskbar());
            using (Bitmap ico = TrayTiles.RenderIconBitmap(
                sample[i % sample.Length], c, St.TrayStyle,
                TrayTiles.ShortLabel(TrayTiles.KINDS[i]), St.TrayLabelPct, px))
                g.DrawImage(ico, new Rectangle(x, 6, px, px));
            x += px + 8;
        }
    }
}

class SettingsForm : Form
{
    // PAGE_H 336 -> 400 -> 440 (2026-08-13): alarm sekmesine sirasiyla "tek
    // seferlik" satiri + ses haplari, sonra "CPU kisilmasi" satiri eklendi.
    // Pro'da en uzun sekme alarm: 4 metrik + 3 ayar + ses = son not 426 px'de
    // bitiyor. Sayfa ici genislik W - RAIL_W - 48 = 478 px -- Pills bu sayiya
    // gore satir atlar.
    // REAKTOR olculeri (2026-08-22): pencere 664 -> 700, serit 138 -> 152,
    // onizleme seridi 100 -> 126 (artik canli olcum de tasiyor).
    const int W = 700, RAIL_W = 152, PREV_H = 126, PAGE_H = 484, FOOT_H = 56;
    const int PAGE_INNER = W - RAIL_W - 52;
    // Sekme basina yukseklik icerikten hesaplanir; bu taban, sol seritteki bes
    // ogenin (5 x 42 + 10) altina inilmemesi icin. Aksi halde kisa bir sekmede
    // serit pencereden tasardi.
    const int PAGE_MIN = 244;   // 5 x 46 + 14, seritteki bes oge sigsin
    // Satir yuksekligi 44 -> 46: kontroller 28'den 30'a cikti, eski yukseklikte
    // sac teli ayrac kontrolun dibine yapisiyordu.
    const int ROW_H = 46;
    // Reaktor bandinin SAGINDA uc olcum sutununa ayrilan yer. Onizleme kartlari
    // bu siniri gecemez (bkz. PaintLivePreview).
    const int METRICS_W = 330;

    readonly BarForm _bar;
    readonly Panel[] _pages = new Panel[5];
    readonly int[] _pageH = new int[5];
    int _curPageH = PAGE_H;
    Btn _close;
    Label _footHint;
    Panel _preview;
    Rail _rail;
    bool _modal;              // renk secici acikken odak kaybinda KAPANMA

    // sekme 1
    Seg _layout, _outline;
    Swatches _tone;
    Slide _backdrop, _scale;
    // sekme 2
    Seg _place;
    PosGrid _grid;
    Sw _lock;
    // sekme 3
    Chips _trayChips;
    Seg _iconStyle;
    Spin _labelPct;
    IconPeek _peek;
    // sekme 4
    Sw _aCpu, _aGpu, _aRam, _aOnce, _aThr;
    Spin _aCpuT, _aGpuT, _aRamT, _aDwell, _aRepeat, _aThrT;
    Pills _aSound;
    // sekme 5
    Chart _chart;
    Seg _range;
    Chips _series;
    Label _stats;
    Timer _chartTimer;

    public SettingsForm(BarForm bar)
    {
        _bar = bar;
        Text = "HWBar " + T.S("Settings", "Ayarlar");
        Chrome.SetIcon(this);
        BackColor = Ui.BG;
        ForeColor = Ui.TEXT;
        Font = Ui.F;
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(W, PREV_H + PAGE_H + FOOT_H);

        _preview = new Panel();
        _preview.Location = new Point(0, 0);
        _preview.Size = new Size(W, PREV_H);
        _preview.Paint += PaintLivePreview;
        Controls.Add(_preview);

        _rail = new Rail(new string[] {
            T.S("Look", "Gorunum"), T.S("Position", "Konum"),
            T.S("Tray", "Tepsi"), T.S("Alarm", "Alarm"),
            T.S("Graph", "Grafik") });
        _rail.Location = new Point(0, PREV_H);
        _rail.Size = new Size(RAIL_W, PAGE_H);
        _rail.Changed += delegate { ShowPage(_rail.Index); };
        Controls.Add(_rail);

        for (int i = 0; i < _pages.Length; i++)
        {
            Panel p = new Panel();
            p.Location = new Point(RAIL_W, PREV_H);
            p.Size = new Size(W - RAIL_W, PAGE_H);
            p.BackColor = Ui.BG;
            p.Visible = false;
            Controls.Add(p);
            _pages[i] = p;
        }

        BuildLook(_pages[0]);
        BuildPosition(_pages[1]);
        BuildTray(_pages[2]);
        BuildAlarm(_pages[3]);
        BuildGraph(_pages[4]);

        // Pencere yuksekligi SEKMEYE GORE (2026-08-13). Once tek bir PAGE_H
        // vardi ve o, EN UZUN sekmeye (alarm) gore secilmisti; "Gorunum"
        // sayfasinda ~230 px bos alan kaliyordu ve pencere yarim dolu
        // gorunuyordu (olculdu, ekran goruntusu). Yukseklik icerikten
        // hesaplanir: en alttaki kontrolun alti + pay.
        for (int i = 0; i < _pages.Length; i++)
        {
            int bottom = 0;
            foreach (Control c in _pages[i].Controls)
                if (c.Bottom > bottom) bottom = c.Bottom;
            _pageH[i] = Math.Max(PAGE_MIN, bottom + 20);
        }
        _curPageH = _pageH[0];
        _rail.Size = new Size(RAIL_W, _curPageH);
        for (int i = 0; i < _pages.Length; i++)
            _pages[i].Size = new Size(W - RAIL_W, _curPageH);
        ClientSize = new Size(W, PREV_H + _curPageH + FOOT_H);

        _close = new Btn(T.S("Close", "Kapat"), 110);
        _close.Primary = true;
        _close.Location = new Point(W - 110 - 22, PREV_H + _curPageH + 12);
        _close.Changed += delegate { Close(); };
        Controls.Add(_close);

        // Alt seritteki tek satirlik hatirlatma. "Tamam / Iptal" bekleyen kullanici
        // Kapat'a basmadan once "kaydedildi mi" diye takiliyordu; ayarlar zaten
        // aninda uygulaniyor ve cfg her degisiklikte yaziliyor.
        _footHint = new Label();
        _footHint.Text = T.S("Changes apply as you make them",
                             "Degisiklikler aninda uygulanir");
        _footHint.ForeColor = Ui.FAINT; _footHint.Font = Ui.FS;
        _footHint.AutoSize = true; _footHint.BackColor = Ui.FOOT;
        _footHint.Location = new Point(26, PREV_H + _curPageH + 20);
        Controls.Add(_footHint);

        // ESC ile kapanir (2026-08-13 kullanici istegi: "close ya da X'e basmadan
        // kapansin"). Baska yere tiklayinca kapanma ZATEN vardi (OnDeactivate) ama
        // pencere odaktayken tek cikis yolu iki dugmeydi. KeyPreview sart: odak
        // owner-draw kontrollerden birinde olabilir, tusu once form gormeli.
        // CancelButton KULLANILMIYOR -- o, Btn'in (Tiny : Panel) IButtonControl
        // olmasini isterdi; kontrol takimi bilerek WinForms dugmesi degil.
        KeyPreview = true;

        ShowPage(0);
        RefreshAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        // Alt serit sayfadan bir tik daha koyu: "Kapat" ile ayarlarin arasindaki
        // sinir cizgiye ek olarak tonla da belli olsun.
        using (Brush b = new SolidBrush(Ui.FOOT))
            e.Graphics.FillRectangle(b, 0, PREV_H + _curPageH + 1, W, FOOT_H);
        using (Pen p = new Pen(Ui.LINE))
        {
            e.Graphics.DrawLine(p, 0, PREV_H - 1, W, PREV_H - 1);
            e.Graphics.DrawLine(p, 0, PREV_H + _curPageH, W, PREV_H + _curPageH);
        }
    }

    public void ShowPage(int i)
    {
        if (i < 0 || i >= _pages.Length) return;
        for (int k = 0; k < _pages.Length; k++) _pages[k].Visible = k == i;
        _rail.Index = i;

        // Yukseklik sekmeyle birlikte degisir. Sayfa panelinin KENDI boyutu
        // buyuk kalabilir (icerik zaten ustte), degisen sey PENCERE ve alt
        // seritteki dugmenin yeri.
        if (_pageH[i] > 0 && _pageH[i] != _curPageH)
        {
            _curPageH = _pageH[i];
            _rail.Size = new Size(RAIL_W, _curPageH);
            for (int k = 0; k < _pages.Length; k++)
                _pages[k].Size = new Size(W - RAIL_W, _curPageH);
            if (_close != null)
                _close.Location = new Point(W - 110 - 22, PREV_H + _curPageH + 12);
            if (_footHint != null)
                _footHint.Location = new Point(26, PREV_H + _curPageH + 20);
            ClientSize = new Size(W, PREV_H + _curPageH + FOOT_H);
            Invalidate();
        }
    }

    // ---- satir dizgisi: solda etiket, sagda kontrol(ler)

    static int Row(Panel page, string label, Control c, int y)
    {
        return Row(page, label, c, null, y);
    }

    static int Row(Panel page, string label, Control c, Control c2, int y)
    {
        Label l = new Label();
        l.Text = label;
        l.ForeColor = Ui.TEXT; l.Font = Ui.FL;
        l.AutoSize = true; l.BackColor = Color.Transparent;
        l.Location = new Point(26, y + (ROW_H - 18) / 2);
        page.Controls.Add(l);

        int right = page.Width - 26;
        if (c2 != null)
        {
            c2.Location = new Point(right - c2.Width, y + (ROW_H - c2.Height) / 2);
            page.Controls.Add(c2);
            right -= c2.Width + 14;
        }
        c.Location = new Point(right - c.Width, y + (ROW_H - c.Height) / 2);
        page.Controls.Add(c);

        // Satir alti sac teli ayrac. Once yalniz GRUPLAR arasinda ayrac vardi
        // (Sep); satir basina ince cizgi, etiket-kontrol eslesmesini gozle
        // taramayi kolaylastiriyor ve pencereden yer CALMIYOR (1 px).
        Panel d = new Panel();
        d.Location = new Point(26, y + ROW_H - 6);
        d.Size = new Size(page.Width - 52, 1);
        d.BackColor = Ui.HAIR;
        page.Controls.Add(d);

        return y + ROW_H;
    }

    // Etiketin YANINDA "?" olan satir. Ayri bir asiri yukleme, cunku "?" saga
    // dayali kontrol kolonuna GIREMEZ: orasi zaten esik + anahtar ile dolu ve
    // yardim isareti aciklamak istedigi ETIKETE yapisik olmali.
    static int Row(Panel page, string label, Hint hint, Control c, Control c2, int y)
    {
        int lw = TextRenderer.MeasureText(label, Ui.F).Width;
        hint.Location = new Point(26 + lw + 8, y + (ROW_H - hint.Height) / 2);
        page.Controls.Add(hint);
        return Row(page, label, c, c2, y);
    }

    // Sola dayali, etiketsiz genis kontrol (izgara, onizleme).
    static int Wide(Panel page, string label, Control c, int y)
    {
        Label l = new Label();
        l.Text = label;
        l.ForeColor = Ui.TEXT; l.Font = Ui.FL;
        l.AutoSize = true; l.BackColor = Color.Transparent;
        l.Location = new Point(26, y);
        page.Controls.Add(l);

        c.Location = new Point(page.Width - 26 - c.Width, y - 4);
        page.Controls.Add(c);
        return y + Math.Max(28, c.Height) + 12;
    }

    // Etiket USTTE, kontrol altta -- Row/Wide ikisi de kontrolu saga dayiyor ve
    // sayfa genisligini dolduran bir kontrol (ses haplari) etiketin uzerine
    // binerdi. Yalniz o durum icin.
    static int Stack(Panel page, string label, Control c, int y)
    {
        Label l = new Label();
        l.Text = label;
        l.ForeColor = Ui.TEXT; l.Font = Ui.FL;
        l.AutoSize = true; l.BackColor = Color.Transparent;
        l.Location = new Point(26, y);
        page.Controls.Add(l);

        c.Location = new Point(26, y + 24);
        page.Controls.Add(c);
        return y + 24 + c.Height + 12;
    }

    static int Note(Panel page, string text, int y)
    {
        Label l = new Label();
        l.Text = text;
        l.ForeColor = Ui.FAINT; l.Font = Ui.FS;
        l.BackColor = Color.Transparent;
        l.Location = new Point(26, y);
        // Yukseklik OLCULUR, sabit degil. Sabit 30 px iki satir tutuyordu ve alarm
        // sekmesinin notu (kisilma aciklamasi + TjMax) uc satira cikinca ALTTAN
        // KIRPILIYORDU -- gorunen sey yarim cumleydi (olculdu 2026-08-13, ekran
        // goruntusu). Metin uzunlugu dile ve yapiya gore degisiyor, tahmin edilemez.
        int w = page.Width - 52;
        int h = TextRenderer.MeasureText(text, Ui.FS, new Size(w, 0),
            TextFormatFlags.WordBreak).Height;
        if (h < 30) h = 30;
        l.Size = new Size(w, h);
        page.Controls.Add(l);
        return y + h + 4;
    }

    // BOLUM BASLIGI -- kucuk, buyuk harf, soluk. Satirlari ikiye/uce ayirmak icin;
    // ayrac cizgisinden farki, gruba BIR AD vermesi ("CUBUK" / "OLCU"). Kutu
    // getirmiyor: kutular bilerek kaldirilmisti.
    static int Sect(Panel page, string text, int y)
    {
        Label l = new Label();
        l.Text = text.ToUpperInvariant();
        l.ForeColor = Ui.FAINT; l.Font = Ui.FSEC;
        l.AutoSize = true; l.BackColor = Color.Transparent;
        l.Location = new Point(26, y);
        page.Controls.Add(l);
        return y + 22;
    }

    static void Sep(Panel page, int y)
    {
        Panel s = new Panel();
        s.Location = new Point(26, y);
        s.Size = new Size(page.Width - 52, 1);
        s.BackColor = Ui.LINE;
        page.Controls.Add(s);
    }

    // ---- sekme 1: gorunum

    void BuildLook(Panel p)
    {
        int y = Sect(p, T.S("The bar", "Cubuk"), 16);

        _layout = new Seg(new string[] {
            T.S("Single row", "Tek satir"), T.S("Two rows", "Iki satir") },
            _bar.Style.Layout, 200);
        _layout.Changed += delegate { _bar.Style.Layout = _layout.Index; Apply(); };
        y = Row(p, T.S("Layout", "Duzen"), _layout, y);

        _tone = new Swatches(ToneIndex(), _bar.Style.CustomArgb);
        _tone.Changed += delegate { PickTone(_tone.Index); };
        y = Row(p, T.S("Color", "Renk"), _tone, y);

        _outline = new Seg(new string[] {
            T.S("Dark", "Koyu"), T.S("Light", "Acik"), T.S("None", "Yok") },
            OutlineIndex(), 200);
        _outline.Changed += delegate
        {
            int[] vals = new int[] { 1, 2, 0 };
            _bar.Style.Outline = vals[_outline.Index];
            Apply();
        };
        y = Row(p, T.S("Outline", "Kontur"), _outline, y);

        // Kaydiricinin BIRIMI yuzde, cfg'deki alan ise 0..255 olarak KALIYOR
        // (kisit 6: alanin anlamini degistirmek eski dosyalari sessizce bozar).
        // Kullaniciya "173" diye bir sayi gostermenin anlami yok; donusum burada.
        y = Sect(p, T.S("Size", "Olcu"), y + 6);

        _backdrop = new Slide(0, 100, PctOf255(_bar.Style.Backdrop), 240);
        _backdrop.Suffix = "%";
        _backdrop.ZeroText = T.S("off", "yok");
        _backdrop.Changed += delegate
        {
            _bar.Style.Backdrop = (int)Math.Round(_backdrop.Value * 2.55);
            Apply();
        };
        y = Row(p, T.S("Background", "Arka plan"), _backdrop, y);

        _scale = new Slide(70, 100, (int)Math.Round(_bar.Style.Scale * 100), 240);
        _scale.Suffix = "%";
        _scale.Changed += delegate { _bar.Style.Scale = _scale.Value / 100f; Apply(); };
        y = Row(p, T.S("Size", "Boyut"), _scale, y);

        // Bu sayfadaki BES ayari varsayilana dondurur. Yalniz gorunum: tepsi ve alarm
        // baska sekmelerin isi, buradan silinmeleri surpriz olurdu. Bes kontrolun
        // birlikte gezildigi bir sayfada tek tek geri almak pratikte imkansiz --
        // kullanici begenmezse basa donebilmeli.
        Btn lookDef = new Btn(T.S("Reset to defaults", "Varsayilanlara don"), 150);
        lookDef.Changed += delegate
        {
            Style d = new Style();
            _bar.Style.Layout = d.Layout;
            _bar.Style.Tone = d.Tone;
            _bar.Style.CustomArgb = d.CustomArgb;
            _bar.Style.Outline = d.Outline;
            _bar.Style.Backdrop = d.Backdrop;
            _bar.Style.Scale = d.Scale;
            Apply();
            RefreshAll();
        };
        y = Row(p, T.S("Appearance", "Gorunum"), lookDef, y);

        Sep(p, y + 2);
        Note(p, T.S(
            "The preview above is the real drawing, not a mock-up.",
            "Ustteki onizleme temsili degil, cubugun kendisidir."), y + 14);
    }

    // 0..255 alfayi kaydiricinin yuzdesine cevirir. Tek yerde durmali: geri
    // okuma (RefreshAll) ile ilk deger ayni formulu kullanmazsa kaydirici her
    // acilista bir tik kayar.
    static int PctOf255(int a)
    {
        int v = (int)Math.Round(a / 2.55);
        if (v < 0) return 0;
        if (v > 100) return 100;
        return v;
    }

    int ToneIndex()
    {
        int t = _bar.Style.Tone;
        if (t == 99) return Swatches.CUSTOM;
        if (t >= 0 && t <= 6) return t;
        return 0;
    }

    int OutlineIndex()
    {
        if (_bar.Style.Outline == 1) return 0;
        if (_bar.Style.Outline == 2) return 1;
        return 2;
    }

    void PickTone(int idx)
    {
        if (idx == Swatches.CUSTOM)
        {
            _modal = true;
            try
            {
                using (ColorDialog dlg = new ColorDialog())
                {
                    dlg.FullOpen = true;
                    dlg.Color = Color.FromArgb(_bar.Style.CustomArgb);
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _bar.Style.CustomArgb = Color.FromArgb(255, dlg.Color).ToArgb();
                        _bar.Style.Tone = 99;
                    }
                }
            }
            finally { _modal = false; Activate(); }
        }
        else _bar.Style.Tone = idx;
        _bar.SyncTray();
        Apply();
    }

    // ---- sekme 2: konum

    void BuildPosition(Panel p)
    {
        int y = Sect(p, T.S("Placement", "Yerlesim"), 16);

        _place = new Seg(new string[] {
            T.S("Free", "Serbest"), T.S("Taskbar", "Gorev cubugu"),
            T.S("Edge", "Kose / kenar") }, PlaceIndex(), 260);
        _place.Changed += delegate
        {
            if (_place.Index == 0) _bar.SetAnchor(BarForm.A_FREE);
            else if (_place.Index == 1) _bar.SetAnchor(BarForm.A_TASKBAR);
            else _bar.SetAnchor(_grid.Value);
            RefreshAll();
        };
        y = Row(p, T.S("Placement", "Yerlesim"), _place, y);

        _lock = new Sw(_bar.PositionLocked);
        _lock.Changed += delegate { _bar.PositionLocked = _lock.On; RefreshAll(); };
        y = Row(p, T.S("Lock position", "Konumu kilitle"), _lock, y);

        y = Sect(p, T.S("Corner / edge", "Kose / kenar"), y + 4);

        _grid = new PosGrid(_bar.AnchorMode == BarForm.A_FREE ||
                            _bar.AnchorMode == BarForm.A_TASKBAR
                            ? BarForm.A_BOTTOM_RIGHT : _bar.AnchorMode);
        _grid.Changed += delegate { _bar.SetAnchor(_grid.Value); RefreshAll(); };
        y = Wide(p, T.S("Where the bar sits", "Cubuk nerede dursun"), _grid, y + 4);

        Note(p, T.S(
            "\"Free\" also unlocks the bar - otherwise dragging would silently do nothing.",
            "\"Serbest\" kilidi de acar - aksi halde surukleme sessizce calismazdi."), y);
    }

    int PlaceIndex()
    {
        if (_bar.AnchorMode == BarForm.A_FREE) return 0;
        if (_bar.AnchorMode == BarForm.A_TASKBAR) return 1;
        return 2;
    }

    // ---- sekme 3: tepsi

    void BuildTray(Panel p)
    {
        int y = Sect(p, T.S("Tray icons", "Tepsi ikonlari"), 16);

        string[] labels = new string[TrayTiles.KINDS.Length];
        for (int i = 0; i < labels.Length; i++)
            labels[i] = TrayTiles.KindName(TrayTiles.KINDS[i]);

        _trayChips = new Chips(labels, TrayTiles.KINDS, _bar.TrayMask);
        _trayChips.Changed += delegate
        {
            _bar.TrayMask = _trayChips.Mask;
            _bar.SyncTray(); _bar.SaveCfg(); RefreshAll();
        };
        // Wide DEGIL Stack: Wide etiketi solda, kontrolu sagda AYNI satira koyar
        // ve alti karolu cip sirasi etiketin uzerine biniyordu. Etiket ustte,
        // cipler altta -- ses haplarinda da ayni yerlesim kullaniliyor.
        y = Stack(p, T.S("Icons", "Ikonlar"), _trayChips, y);

        _iconStyle = new Seg(new string[] {
            T.S("Number", "Yalniz sayi"), T.S("Label + number", "Etiket + sayi") },
            _bar.Style.TrayStyle, 200);
        _iconStyle.Changed += delegate
        {
            _bar.Style.TrayStyle = _iconStyle.Index;
            _bar.SyncTray(); _bar.SaveCfg(); RefreshAll();
        };
        y = Row(p, T.S("Icon style", "Ikon stili"), _iconStyle, y + 4);

        _labelPct = new Spin(Style.TRAY_LABEL_MIN, Style.TRAY_LABEL_MAX, 2,
            _bar.Style.TrayLabelPct, "%");
        _labelPct.Changed += delegate
        {
            _bar.Style.TrayLabelPct = _labelPct.Value;
            _bar.SyncTray(); _bar.SaveCfg(); RefreshAll();
        };
        // Varsayilana donus dugmesi. Etiket boyu tek yonlu denenen bir ayar: kullanici
        // 12 ile 45 arasinda gezip begenmezse "peki neresiydi" diye kaliyordu. Sayiyi
        // ezberletmek yerine geri donus yolu birakiliyor.
        Btn labelDef = new Btn(T.S("Default", "Varsayilan"), 84);
        // Spin'in kendi yolunun AYNISI: RefreshAll zaten _labelPct.Value'yu bardan
        // geri okuyor, o yuzden burada kontrolu elle set etmeye gerek yok.
        labelDef.Changed += delegate
        {
            _bar.Style.TrayLabelPct = Style.TRAY_LABEL_DEFAULT;
            _bar.SyncTray(); _bar.SaveCfg(); RefreshAll();
        };
        y = Row(p, T.S("Label size", "Etiket boyu"), labelDef, _labelPct, y);

        // "Her metrik kendi renginde" anahtari KALDIRILDI (2026-08-09): renk artik
        // tek anlam katmanindan geliyor, etiket de notr. Anahtar hicbir seyi
        // degistirmiyordu, duran bir dugme kullaniciyi yaniltir.
        // cfg'deki 13. alan (trayColor) YERINDE BIRAKILDI -- alan cikarmak eski
        // dosyalari kaydirir (kisit 6); okunur, yazilir, kullanilmaz.

        _peek = new IconPeek(_bar.Style);
        y = Wide(p, T.S("Actual size", "Gercek boyut"), _peek, y + 2);

        Note(p, T.S(
            "Windows 11 hides new tray icons in the overflow (^). Drag them onto the taskbar once.",
            "Windows 11 yeni tepsi ikonlarini tasma menusune (^) koyar. Bir kez surukleyip cikar."),
            y);
    }

    // ---- sekme 4: alarm

    void BuildAlarm(Panel p)
    {
        AlarmConfig a = _bar.AlarmCfg;
        int y = Sect(p, T.S("Thresholds", "Esikler"), 14);
        // Yuk gecidi iki yerde geciyor (yardim balonu + alttaki not); tek kaynaktan
        // yazilsin ki sabit degisirse metinler ayrisamasin.
        string gateTxt = Throttle.LOAD_GATE.ToString("0", CultureInfo.InvariantCulture);

        if (!Sensors.IsStoreBuild)
        {
            _aCpuT = new Spin(AlarmConfig.CPU_MIN, AlarmConfig.CPU_MAX, 1, a.CpuTemp,
                " " + (char)176);
            _aCpuT.Changed += delegate
            { _bar.AlarmCfg.CpuTemp = _aCpuT.Value; AlarmChanged(); };
            _aCpu = new Sw((a.Mask & AlarmConfig.CPU_TEMP) != 0);
            _aCpu.Changed += delegate { ToggleAlarm(AlarmConfig.CPU_TEMP, _aCpu.On); };
            y = Row(p, T.S("CPU temperature", "CPU sicakligi"), _aCpuT, _aCpu, y);
        }

        _aGpuT = new Spin(AlarmConfig.GPU_MIN, AlarmConfig.GPU_MAX, 1, a.GpuTemp,
            " " + (char)176);
        _aGpuT.Changed += delegate
        { _bar.AlarmCfg.GpuTemp = _aGpuT.Value; AlarmChanged(); };
        _aGpu = new Sw((a.Mask & AlarmConfig.GPU_TEMP) != 0);
        _aGpu.Changed += delegate { ToggleAlarm(AlarmConfig.GPU_TEMP, _aGpu.On); };
        y = Row(p, T.S("GPU temperature", "GPU sicakligi"), _aGpuT, _aGpu, y);

        _aRamT = new Spin(AlarmConfig.RAM_MIN, AlarmConfig.RAM_MAX, 1, a.RamPct, "%");
        _aRamT.Changed += delegate
        { _bar.AlarmCfg.RamPct = _aRamT.Value; AlarmChanged(); };
        _aRam = new Sw((a.Mask & AlarmConfig.RAM_PCT) != 0);
        _aRam.Changed += delegate { ToggleAlarm(AlarmConfig.RAM_PCT, _aRam.On); };
        y = Row(p, T.S("RAM usage", "RAM kullanimi"), _aRamT, _aRam, y);

        // KISILMA -- sicakliktan farkli bir sey olcuyor ve HER IKI YAPIDA da var:
        // frekans orani surucu istemeyen bir Windows sayacindan geliyor. Sicaklik
        // esikleri makineye gore degisir (bu yongada 95 C normal calisma noktasi),
        // kisilma orani ise makineden bagimsizdir -- bu yuzden kullaniciya asil
        // sorusunun ("yavasliyor mu") cevabini veren satir budur.
        _aThrT = new Spin(AlarmConfig.THR_MIN, AlarmConfig.THR_MAX, 1, a.ThrottlePct, "%");
        _aThrT.Changed += delegate
        { _bar.AlarmCfg.ThrottlePct = _aThrT.Value; AlarmChanged(); };
        _aThr = new Sw((a.Mask & AlarmConfig.THROTTLE) != 0);
        _aThr.Changed += delegate { ToggleAlarm(AlarmConfig.THROTTLE, _aThr.On); };

        // "Kisilma" urunun tanittigi YENI bir kavram; satirin altindaki tek satirlik
        // not yetmiyor. Uzun aciklama "?"nin arkasinda duruyor: soran okur, bilen
        // rahatsiz olmaz.
        Hint thrHelp = new Hint();
        string thrTitle = T.S("What is throttling?", "Kisilma nedir?");
        // Paragraf ayraci Environment.NewLine ile kuruluyor, kaynakta kacis
        // dizisi YOK: ASCII kurali geregi bu dosya duz metin olarak islenirken
        // "\r\n" yazimi kolayca gercek satir sonuna donusup string sabitini
        // bolebiliyor (2026-08-13'te tam bu oldu, derleyici CS1010 verdi).
        string nl = Environment.NewLine + Environment.NewLine;
        string thrBody = T.S(
            "Your CPU asks for a high speed. If it hits its temperature or power limit, "
            + "the hardware forces the clock back down -- and the PC gets slower. "
            + "That is throttling." + nl
            + "HWBar measures actual speed divided by nominal speed. 100% means the chip "
            + "is getting exactly what it asked for. The number on this row is how far "
            + "BELOW 100% it may fall before the alarm sounds." + nl
            + "Measured only above " + gateTxt + "% CPU load. An idle chip slows down on "
            + "purpose, and that is not throttling." + nl
            + "A hot chip is normal. A slowed one is not -- which is why this warns you "
            + "better than a temperature number that differs on every PC.",

            "CPU yuksek bir hiz ister. Sicaklik ya da guc sinirina carparsa donanim onu "
            + "zorla asagi ceker -- ve bilgisayar yavaslar. Iste kisilma budur." + nl
            + "HWBar bunu gercek hiz / nominal hiz olarak olcer. %100, yonganin istedigini "
            + "tam olarak aldigi anlamina gelir. Bu satirdaki sayi, alarm calmadan once "
            + "%100'un ne kadar ALTINA inilebilecegidir." + nl
            + "Yalniz %" + gateTxt + " uzeri CPU yukunde olculur. Bos makinede cekirdekler "
            + "bilerek yavaslar, o kisilma degildir." + nl
            + "Sicak calismak normaldir, yavaslamak degil -- bu yuzden kisilma, her "
            + "bilgisayarda farkli olan bir sicaklik sayisindan daha iyi bir uyaridir.");

        thrHelp.Body = thrBody;
        thrHelp.Changed += delegate { ShowHint(thrTitle, thrBody, true); };

        y = Row(p, T.S("CPU held back (throttling)", "CPU kisilmasi"),
                thrHelp, _aThrT, _aThr, y);

        // "Onerilen degerler": esikleri DONANIMIN kendi sinirlarindan turetir
        // (CPU icin TjMax - 2). Mevcut kullanicinin elle yazdigi degerleri
        // KENDILIGINDEN ezmiyoruz -- varsayilanlar yalniz ilk acilista gecerli
        // olur, sonrasi bu dugmeyle ACIK BIR ISTEK olmali.
        Btn rec = new Btn(T.S("Use recommended", "Onerilen degerler"), 160);
        rec.Changed += delegate
        {
            _bar.AlarmCfg.ApplyRecommended(_bar.Current);
            AlarmChanged();
        };
        y = Row(p, T.S("Thresholds", "Esikler"), rec, y);

        Sep(p, y - 8);
        y = Sect(p, T.S("Timing", "Zamanlama"), y + 8);

        _aDwell = new Spin(AlarmConfig.DWELL_MIN, AlarmConfig.DWELL_MAX, 1, a.DwellSec, T.S(" s", " sn"));
        _aDwell.Changed += delegate
        { _bar.AlarmCfg.DwellSec = _aDwell.Value; AlarmChanged(); };
        y = Row(p, T.S("Sound after (held above)", "Esikte kalma suresi"), _aDwell, y);

        _aRepeat = new Spin(AlarmConfig.REPEAT_MIN, AlarmConfig.REPEAT_MAX, 15,
            a.RepeatSec, T.S(" s", " sn"));
        _aRepeat.ZeroText = T.S("once", "bir kez");
        _aRepeat.Changed += delegate
        { _bar.AlarmCfg.RepeatSec = _aRepeat.Value; AlarmChanged(); };
        // "Ustunde kaldikca tekrar" teknik olarak dogruydu ama sayacin NEREDEN
        // basladigini soylemiyordu. Tekrar, esigin asildigi andan degil ILK ALARMDAN
        // itibaren sayilir (Alarm.Step: LastFire ilk otuste kurulur).
        y = Row(p, T.S("Repeat after first alarm", "Ilk alarmdan sonra tekrar"), _aRepeat, y);

        // Tek seferlik: tekrar suresini de yeniden kurulmayi da devre disi birakir.
        // Ustteki tekrar satiri bu acikken SOLUR (RefreshAll) -- duran bir sayi
        // birakmak kullaniciyi "ayarladim ama calismiyor" noktasina goturur.
        _aOnce = new Sw(a.Once);
        _aOnce.Changed += delegate
        { _bar.AlarmCfg.Once = _aOnce.On; AlarmChanged(); };
        y = Row(p, T.S("Sound only once", "Tek seferlik"), _aOnce, y);

        Sep(p, y - 8);
        y += 6;

        string[] sounds = new string[Tone.COUNT];
        for (int i = 0; i < sounds.Length; i++) sounds[i] = Tone.Name(i);
        _aSound = new Pills(sounds, Tone.Clamp(a.Sound), PAGE_INNER);
        // Tiklamak hem SECER hem CALAR: ayri bir "dene" dugmesi vardi, kullanici
        // sesi duymak icin iki ayri yere tiklamak zorunda kaliyordu. Tek tik yeter.
        _aSound.Changed += delegate
        {
            _bar.AlarmCfg.Sound = _aSound.Index;
            _bar.SaveCfg();
            Tone.Play(_aSound.Index);
        };
        y = Stack(p, T.S("Alarm sound (click to hear)", "Alarm sesi (dinlemek icin tikla)"),
            _aSound, y);

        // Not metni KISILMAYI aciklamak zorunda: "CPU kisilmasi %10" satiri tek
        // basina anlasilmaz. Sicaklik ile arasindaki fark urunun en onemli
        // ayrimi -- sicak olmak sorun degil, yavaslamak sorun.
        string gate = gateTxt;
        string hint = T.S(
            "Throttling = the chip cannot reach the speed it asked for; measured only above "
            + gate + "% load. A hot chip is normal, a slowed one is not.",
            "Kisilma = yonganin istedigi hiza cikamamasi; yalniz %" + gate
            + " uzeri yukte olculur. Sicak calismak normaldir, yavaslamak degil.");

        // Yonga kendi sinirini bildiriyorsa YAZ. Mutlak bir sayiyi (95) dogru
        // saymak PC'den PC'ye yanlis; kullanici kendi makinesinin sinirini
        // gorursa esigi bilerek secer. Gelmiyorsa satir hic eklenmez -- uydurma yok.
        Readings cur = _bar.Current;

        // OLCULEN ORANI YAZ. Kisilma satiri saglikli bir makinede daima 0 gosterir
        // ve bu DOGRUDUR, ama kullaniciya "bu ozellik calismiyor" gibi okunur
        // (2026-08-22). Canli oran o soruyu kapatir: %131 yaziyorsa olcum ayakta ve
        // yonga nominalin USTUNDE demektir. Oran gelmiyorsa satir hic eklenmez.
        if (cur != null && cur.CpuFreqRatio.HasValue)
        {
            string ratio = cur.CpuFreqRatio.Value.ToString("0", CultureInfo.InvariantCulture);
            hint = (cur.CpuFreqRatio.Value >= 100f
                    ? T.S("Right now: " + ratio + "% of nominal speed -- above nominal, not throttled. ",
                          "Su an: nominal hizin %" + ratio + "'i -- nominalin ustunde, kisilma yok. ")
                    : T.S("Right now: " + ratio + "% of nominal speed. ",
                          "Su an: nominal hizin %" + ratio + "'i. "))
                   + hint;
        }

        if (cur != null && cur.CpuTjMax.HasValue)
            hint = T.S("This CPU throttles at ", "Bu CPU ")
                 + cur.CpuTjMax.Value.ToString("0", CultureInfo.InvariantCulture)
                 + T.S(" C (TjMax, from the chip). ", " C'de kisilir (TjMax, donanimdan). ")
                 + hint;
        // "Bu SURUMDE yok" demiyoruz: tek kanal Store, baska bir surum yayimlanmiyor
        // (karar 2026-08-09, README > Tek kanal). Var olmayan bir surumu aratmak yerine
        // SEBEBI yaziyoruz -- kullanici neden olmadigini anlar, aramaya cikmaz.
        if (Sensors.IsStoreBuild)
            hint = T.S("CPU temperature needs a kernel driver, which Store apps cannot install. ",
                       "CPU sicakligi cekirdek surucusu ister; Store uygulamalari surucu kuramaz. ")
                   + hint;
        Note(p, hint, y - 4);
    }

    // Aciklama balonu. _modal SART: ayar penceresi odak kaybinda kendini kapatiyor
    // (OnDeactivate) ve balon acilinca odagi kaybediyor -- korumasiz birakilirsa
    // kullanici "?"ye basar, ayar penceresi altindan kapanirdi. Renk secicide
    // olculmus ayni tuzak.
    void ShowHint(string title, string body, bool chart)
    {
        _modal = true;
        try
        {
            using (HintPopup f = new HintPopup(title, body, chart)) f.ShowDialog(this);
        }
        catch (Exception ex) { Log.Error("hint", ex); }   // sessizce yutma yok
        _modal = false;
    }

    // ---- sekme 5: grafik

    void BuildGraph(Panel p)
    {
        int y = Sect(p, T.S("History", "Gecmis"), 12);

        _range = new Seg(new string[] {
            T.S("1 min", "1 dk"), T.S("5 min", "5 dk"), T.S("30 min", "30 dk") }, 0, 200);
        _range.Changed += delegate
        {
            _chart.Seconds = RangeSeconds();
            UpdateStats();
        };
        y = Row(p, T.S("Range", "Aralik"), _range, y);

        // Seriler cok secimli: kullanici sicaklikla yuku YAN YANA gormek isteyebilir
        // ("yuk cikinca sicaklik ne oluyor" sorusu tek cizgiyle cevaplanmaz).
        int[] avail = History.Available();
        string[] labels = new string[avail.Length];
        int[] bits = new int[avail.Length];
        for (int i = 0; i < avail.Length; i++)
        {
            labels[i] = History.Name(avail[i]);
            bits[i] = 1 << avail[i];
        }
        // Varsayilan: CPU sicakligi + kisilma. Bu ikisi birlikte "sicak mi, yavas mi"
        // sorusunu cevapliyor -- urunun bu turdaki butun konusu oydu.
        int def = (1 << History.S_CPU_TEMP) | (1 << History.S_THR);
        if (Sensors.IsStoreBuild) def = (1 << History.S_CPU_LOAD) | (1 << History.S_THR);

        Color[] dots = new Color[avail.Length];
        for (int i = 0; i < avail.Length; i++) dots[i] = History.Color(avail[i]);
        _series = new Chips(labels, bits, def, dots);
        _series.Changed += delegate { _chart.Mask = _series.Mask; UpdateStats(); };
        y = Stack(p, T.S("Series", "Seriler"), _series, y + 2);

        _chart = new Chart(_bar.Hist, def);
        _chart.Seconds = 60;
        _chart.Location = new Point(24, y);
        _chart.Size = new Size(p.Width - 48, 150);
        p.Controls.Add(_chart);
        y += 150 + 8;

        _stats = new Label();
        _stats.ForeColor = Ui.MUTED; _stats.Font = Ui.FS;
        _stats.BackColor = Color.Transparent;
        _stats.Location = new Point(24, y);
        _stats.Size = new Size(p.Width - 48, 46);
        p.Controls.Add(_stats);
        y += 50;

        Note(p, T.S(
            "Kept in memory only, last hour, 1 sample per second. History resets when HWBar restarts.",
            "Yalniz bellekte, son 1 saat, saniyede bir ornek. HWBar yeniden baslayinca gecmis sifirlanir."),
            y);

        // Grafik CANLI: saniyede bir yeniden cizilir. Yalniz bu sekme gorunurken
        // koslar -- gizli bir sayfayi her saniye boyamak bosa is.
        _chartTimer = new Timer();
        _chartTimer.Interval = 1000;
        _chartTimer.Tick += delegate
        {
            if (_pages[4] == null || !_pages[4].Visible) return;
            _chart.Invalidate();
            UpdateStats();
        };
        _chartTimer.Start();
        FormClosed += delegate { try { _chartTimer.Stop(); _chartTimer.Dispose(); } catch { } };

        UpdateStats();
    }

    int RangeSeconds()
    {
        if (_range == null) return 60;
        if (_range.Index == 1) return 300;
        if (_range.Index == 2) return 1800;
        return 60;
    }

    // Kullanicinin istedigi okuma: son 1 dk MIN/MAX, 5 dk MAX, 30 dk MAX.
    // Ortalama YAZILMIYOR -- tepe noktalarini yutar, oysa aranan sey tam da tepe.
    void UpdateStats()
    {
        if (_stats == null || _series == null) return;
        StringBuilder sb = new StringBuilder();
        int[] avail = History.Available();
        for (int i = 0; i < avail.Length; i++)
        {
            int se = avail[i];
            if ((_series.Mask & (1 << se)) == 0) continue;
            float mn, mx, last;
            if (sb.Length > 0) sb.Append(Environment.NewLine);
            sb.Append(History.Name(se)).Append("   ");
            if (!_bar.Hist.Stats(se, 60, out mn, out mx, out last)) { sb.Append("--"); continue; }
            sb.Append(T.S("now ", "simdi ")).Append(F1(last));
            sb.Append(T.S("  |  1 min ", "  |  1 dk ")).Append(F1(mn)).Append(" - ").Append(F1(mx));
            float mn2, mx2, l2;
            if (_bar.Hist.Stats(se, 300, out mn2, out mx2, out l2))
                sb.Append(T.S("  |  5 min max ", "  |  5 dk max ")).Append(F1(mx2));
            float mn3, mx3, l3;
            if (_bar.Hist.Stats(se, 1800, out mn3, out mx3, out l3))
                sb.Append(T.S("  |  30 min max ", "  |  30 dk max ")).Append(F1(mx3));
        }
        _stats.Text = sb.ToString();
    }

    static string F1(float v)
    {
        return float.IsNaN(v) ? "--" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }

    void ToggleAlarm(int bit, bool on)
    {
        if (on) _bar.AlarmCfg.Mask |= bit;
        else _bar.AlarmCfg.Mask &= ~bit;
        AlarmChanged();
    }

    // Alarm ayarlarindan biri degisti. Kaydetmenin YANINDA yeniden kurma da var:
    // tek seferlik kipte otmus bir alarm bir daha otmez, kullanici esigi ya da
    // anahtari elliyorsa niyeti "bunu yeniden izle"dir. Bu olmasaydi kullanici
    // ayari degistirir, hicbir sey olmaz ve ozelligi bozuk sanirdi.
    void AlarmChanged()
    {
        _bar.SaveCfg();
        _bar.AlarmEngine.Rearm();
        RefreshAll();
    }

    // ---- canli onizleme (koyu ve acik zemin yan yana)

    void PaintLivePreview(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Panel p = (Panel)sender;
        int half = p.Width / 2;

        // Sag yari eskiden NEREDEYSE BEYAZDI (232,233,238) ve acik temada baslik
        // cubugunun beyaziyla birbirine giriyordu -- pencerenin nerede bitip
        // onizlemenin nerede basladigi gorunmuyordu (2026-08-09 geri bildirimi).
        // Yerine SISTEM VURGU RENGI: hem kullanicinin kendi mavisi, hem de her iki
        // temada da baslik cubugundan ayirt ediliyor. Karsilastirma degeri de duruyor:
        // solda koyu, sagda orta tonlu renkli bir zemin -- cubugun okunurlugu ikisinde
        // birden gorulur. Altina ayirici cizgi de cekiliyor.
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // ZEMIN: ustten alta hafif gecis + sag ust kosede soluk vurgu isigi.
        // Isik PathGradientBrush ile; GERCEK BULANIKLIK YOK ve olmayacak --
        // WinForms'ta bulaniklik her boyamada bitmap suzgeci demek.
        Rectangle full = new Rectangle(0, 0, p.Width, p.Height);
        using (LinearGradientBrush bg = new LinearGradientBrush(
            full, Ui.RAIL, Ui.BG, LinearGradientMode.Vertical))
            g.FillRectangle(bg, full);

        using (GraphicsPath glow = new GraphicsPath())
        {
            int gw = (int)(p.Width * 0.85), gh = p.Height * 2;
            glow.AddEllipse(p.Width - gw + 60, -gh / 2, gw, gh);
            using (PathGradientBrush pg = new PathGradientBrush(glow))
            {
                pg.CenterColor = Color.FromArgb(34, Ui.ACCENT);
                pg.SurroundColors = new Color[] { Color.FromArgb(0, Ui.ACCENT) };
                g.FillPath(pg, glow);
            }
        }

        using (Pen line = new Pen(Ui.LINE))
            g.DrawLine(line, 0, p.Height - 1, p.Width, p.Height - 1);

        TextRenderer.DrawText(g, T.S("THE BAR ITSELF", "CUBUGUN KENDISI"), Ui.FSEC,
            new Point(26, 14), Ui.DIM, TextFormatFlags.NoPadding);

        // Cubuk IKI KEZ ciziliyor: koyu zeminli ve sistem vurgu rengi zeminli bir
        // kartin uzerinde. Sebep eskisiyle ayni (2026-08-09): okunurluk zemine
        // baglidir, kullanici ikisini de gormeli. Degisen sey yalniz cerceve --
        // ekrani ikiye bolmek yerine iki kucuk kart.
        int cardTop = 34, cardH = 46, cardX = 26;
        using (Bitmap bmp = BarRenderer.Render(BarRenderer.SampleReadings(), _bar.Style))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            // Kart genisligi cubuga gore, ama IKI kart + aralik sagdaki olcum
            // sutunlarina ayrilan yere giremez. Ilk yazimda sinir kart BASINA
            // "half - 40" idi: iki kart birlikte yarim paneli asiyordu ve CPU
            // sutununun buyuk sayisi kartin altinda kaliyordu (olculdu, ekran
            // goruntusu 2026-08-22).
            int maxW = Math.Max(60, (p.Width - 26 - METRICS_W - 12) / 2 - 20);
            float sc = bmp.Width > maxW && bmp.Width > 0 ? maxW / (float)bmp.Width : 1f;
            int w = (int)Math.Round(bmp.Width * sc), h = (int)Math.Round(bmp.Height * sc);
            int cardW = w + 20;
            if (cardH < h + 12) cardH = h + 12;

            for (int i = 0; i < 2; i++)
            {
                Rectangle card = new Rectangle(cardX + i * (cardW + 12), cardTop, cardW, cardH);
                using (GraphicsPath cp = BarRenderer.Rounded(card, 7))
                {
                    if (i == 0)
                    {
                        using (Brush b = new SolidBrush(Color.FromArgb(184, 8, 10, 14)))
                            g.FillPath(b, cp);
                        using (Pen pen = new Pen(Ui.TRACKB)) g.DrawPath(pen, cp);
                    }
                    else
                        using (Brush b = new SolidBrush(Chrome.Accent())) g.FillPath(b, cp);
                }
                g.DrawImage(bmp, new Rectangle(
                    card.X + (cardW - w) / 2, card.Y + (cardH - h) / 2, w, h));
            }

            TextRenderer.DrawText(g,
                T.S("Dark ground on the left, system accent on the right",
                    "Solda koyu zemin, sagda sistem vurgu rengi"), Ui.FS,
                new Point(26, cardTop + cardH + 8), Ui.FAINT, TextFormatFlags.NoPadding);
        }

        // SAG: uc buyuk olcum. Bu bant artik yalniz "cubuk neye benziyor" degil,
        // "makine su an ne durumda" sorusunu da cevapliyor -- ayar penceresi zaten
        // en cok bu iki soru icin aciliyor.
        Readings r = _bar.Current;
        int colR = p.Width - 26;
        for (int i = 2; i >= 0; i--)
        {
            string cap, big, small;
            Color col;
            if (i == 0)
            {
                cap = "CPU";
                big = Deg(r == null ? null : r.CpuTemp);
                small = Pct(r == null ? null : r.CpuLoad, T.S(" load", " yuk"));
                col = LevelColorOf(TrayTiles.CPU_TEMP, r == null ? null : r.CpuTemp);
            }
            else if (i == 1)
            {
                cap = "GPU";
                big = Deg(r == null ? null : r.GpuTemp);
                small = Pct(r == null ? null : r.GpuLoad, T.S(" load", " yuk"));
                col = LevelColorOf(TrayTiles.GPU_TEMP, r == null ? null : r.GpuTemp);
            }
            else
            {
                cap = "RAM";
                big = Pct(r == null ? null : r.RamPct, "");
                small = (r != null && r.RamUsedGb.HasValue && r.RamTotalGb.HasValue)
                    ? r.RamUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " / "
                      + r.RamTotalGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB"
                    : "--";
                col = Ui.TEXT;
            }

            Size bs = TextRenderer.MeasureText(big, Ui.FBIG);
            Size ss = TextRenderer.MeasureText(small, Ui.FNS);
            Size cs = TextRenderer.MeasureText(cap, Ui.FSEC);
            int colW = Math.Max(bs.Width, Math.Max(ss.Width, cs.Width));

            TextRenderer.DrawText(g, cap, Ui.FSEC,
                new Point(colR - cs.Width, 24), Ui.DIM, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, big, Ui.FBIG,
                new Point(colR - bs.Width, 42), col, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, small, Ui.FNS,
                new Point(colR - ss.Width, 42 + bs.Height + 2), Color.FromArgb(123, 133, 152),
                TextFormatFlags.NoPadding);

            colR -= colW + 20;
            if (i > 0)
            {
                using (Pen pen = new Pen(Color.FromArgb(40, 46, 56)))
                    g.DrawLine(pen, colR, 34, colR, 34 + 46);
                colR -= 20;
            }
        }
    }

    // Olcum yoksa "--" (kisit 5). Bicimleme tek yerde dursun ki uc sutun
    // birbirinden ayrisamasin.
    static string Deg(float? v)
    {
        return v.HasValue
            ? v.Value.ToString("0", CultureInfo.InvariantCulture) + ((char)176).ToString()
            : "--";
    }

    static string Pct(float? v, string suffix)
    {
        return v.HasValue
            ? v.Value.ToString("0", CultureInfo.InvariantCulture) + "%" + suffix
            : "--";
    }

    // Buyuk sayinin rengi cubuktaki/tepsideki ile AYNI esik katmanindan gelir
    // (tek anlam katmani, BarRenderer). Yeni bir renk mantigi eklemiyoruz.
    Color LevelColorOf(int kind, float? v)
    {
        if (!v.HasValue) return Ui.MUTED;
        return BarRenderer.LevelColor(BarRenderer.LevelOf(kind, v.Value),
            _bar.Style, BarRenderer.ToneOf(_bar.Style), false);
    }

    // Baska bir yere tiklayinca kapanir (menu gibi davransin istegi, 2026-08-09).
    // _modal korumasi sart: renk secici ShowDialog acinca bu pencere de odagi kaybediyor,
    // korumasiz olsaydi renk secerken ayarlar altindan kapanirdi.
    // ODAK KAYBINDA KAPANMA KALDIRILDI (2026-08-13, kullanici karari).
    //
    // 2026-08-09'da "menu gibi davransin" diye eklenmisti: baska yere tiklayinca
    // pencere kapaniyordu. Pratikte ters teptigi ortaya cikti -- kullanici grafige
    // bakarken baska bir pencereye gecince ayarlar kayboluyor, geri gelmek icin
    // menuyu yeniden acmak gerekiyordu. Kapatmanin GORUNUR uc yolu zaten var:
    // "Kapat" dugmesi, baslik cubugundaki X ve ESC.
    //
    // Metot BILEREK duruyor (silinmedi): HWBAR_SETTINGS notunun neden var oldugu
    // ve bu davranisin bir kez denenip geri alindigi bilgisi burada kalmali,
    // yoksa "menu gibi kapansin" onerisi ileride yeniden gelir.
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
    }

    void Apply()
    {
        _bar.Render();
        _bar.SaveCfg();
        RefreshAll();
    }

    // Menuden ya da baska bir yerden degisen her sey buradan geri yansir.
    public void RefreshAll()
    {
        // Seritteki alarm satirinda kucuk kirmizi nokta: EN AZ BIR alarm kurulu.
        // Sekmeyi acmadan "alarm acik mi" sorusuna cevap veriyor -- varsayilan
        // kapali oldugu icin bu sessizce unutulabilen bir ayar.
        if (_rail != null)
            _rail.Dots = new bool[] { false, false, false,
                _bar.AlarmCfg != null && (_bar.AlarmCfg.Mask & AlarmConfig.ALL) != 0, false };
        if (_rail != null) _rail.Invalidate();

        if (_layout != null) _layout.Index = _bar.Style.Layout;
        if (_outline != null) _outline.Index = OutlineIndex();
        if (_tone != null)
        {
            _tone.CustomArgb = _bar.Style.CustomArgb;
            _tone.Index = ToneIndex();
        }
        if (_backdrop != null) _backdrop.Value = PctOf255(_bar.Style.Backdrop);
        if (_scale != null) _scale.Value = (int)Math.Round(_bar.Style.Scale * 100);

        if (_place != null) _place.Index = PlaceIndex();
        if (_lock != null) _lock.On = _bar.PositionLocked;
        if (_grid != null && _bar.AnchorMode != BarForm.A_FREE &&
            _bar.AnchorMode != BarForm.A_TASKBAR)
            _grid.Value = _bar.AnchorMode;

        if (_trayChips != null) _trayChips.Mask = _bar.TrayMask;
        if (_iconStyle != null) _iconStyle.Index = _bar.Style.TrayStyle;
        if (_labelPct != null) _labelPct.Value = _bar.Style.TrayLabelPct;
        if (_peek != null) _peek.Invalidate();

        AlarmConfig a = _bar.AlarmCfg;
        if (_aCpu != null) _aCpu.On = (a.Mask & AlarmConfig.CPU_TEMP) != 0;
        if (_aGpu != null) _aGpu.On = (a.Mask & AlarmConfig.GPU_TEMP) != 0;
        if (_aRam != null) _aRam.On = (a.Mask & AlarmConfig.RAM_PCT) != 0;
        if (_aCpuT != null) { _aCpuT.Value = a.CpuTemp; _aCpuT.Enabled = _aCpu.On; }
        if (_aGpuT != null) { _aGpuT.Value = a.GpuTemp; _aGpuT.Enabled = _aGpu.On; }
        if (_aRamT != null) { _aRamT.Value = a.RamPct; _aRamT.Enabled = _aRam.On; }
        if (_aThr != null) _aThr.On = (a.Mask & AlarmConfig.THROTTLE) != 0;
        if (_aThrT != null) { _aThrT.Value = a.ThrottlePct; _aThrT.Enabled = _aThr.On; }
        if (_aDwell != null) _aDwell.Value = a.DwellSec;
        if (_aRepeat != null)
        {
            _aRepeat.Value = a.RepeatSec;
            // Tek seferlik acikken tekrar suresinin hicbir etkisi yok (Alarm.Step
            // o dali atliyor) -- duran bir sayi birakmak yaniltir.
            _aRepeat.Enabled = !a.Once;
        }
        if (_aOnce != null) _aOnce.On = a.Once;
        if (_aSound != null) _aSound.Index = Tone.Clamp(a.Sound);

        if (_preview != null) _preview.Invalidate();
    }
}

// ---------------------------------------------------------------- sensor dokumu

class DumpForm : Form
{
    static readonly Color BG = Color.FromArgb(22, 24, 28);
    static readonly Color TEXT = Color.FromArgb(232, 236, 244);
    static readonly Color MUTED = Color.FromArgb(138, 146, 162);

    public DumpForm(ISensorReader reader, Readings r, string error)
    {
        Text = "HWBar " + T.S("sensors", "sensorler");
        Chrome.SetIcon(this);
        BackColor = BG; ForeColor = TEXT;
        ClientSize = new Size(660, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9f);

        Panel header = new Panel();
        header.Dock = DockStyle.Top;
        header.Height = 108;   // 3 satir x 28 + ayrac (fan satiri kaldirildi, 2026-08-09)
        header.BackColor = Color.FromArgb(28, 31, 37);
        header.Paint += delegate(object s, PaintEventArgs e) { PaintHeader(e.Graphics, r); };

        TextBox tb = new TextBox();
        tb.Multiline = true; tb.ReadOnly = true; tb.ScrollBars = ScrollBars.Both;
        tb.WordWrap = false; tb.Dock = DockStyle.Fill;
        tb.BackColor = Color.FromArgb(18, 20, 24);
        tb.ForeColor = Color.FromArgb(206, 212, 224);
        tb.BorderStyle = BorderStyle.None;
        tb.Font = new Font("Consolas", 9f);
        string body = reader != null
            ? reader.Dump()
            : T.S("Sensor layer failed to open: ", "Sensor katmani acilamadi: ") + error;
        body += Environment.NewLine +
            "HVCI (Memory Integrity) = " + Diag.HvciState() + Environment.NewLine +
            "Administrator = " + Diag.IsAdmin() + Environment.NewLine +
            "CPU temp source = " + r.CpuTempSource;
        string logTail = Log.ReadTail(4000);
        if (logTail != null)
            body += Environment.NewLine + Environment.NewLine +
                    T.S("--- hwbar.log (tail) ---", "--- hwbar.log (son kisim) ---") +
                    Environment.NewLine + logTail;
        tb.Text = body.Replace("\n", Environment.NewLine);

        // WinForms dock sirasi: EN SON eklenen EN ONCE yerlesir. Once dolgu (Fill),
        // sonra ust serit eklenmeli. BringToFront cagirmak bu sirayi bozar ve baslik
        // listenin uzerine biner ("ic ice gecmis" gorunumu, 2026-08-08).
        Controls.Add(tb);
        Controls.Add(header);
    }

    // Ust ozet: hizali sutunlar - ad | yuk | sicaklik. RAM ve GPU modeli dahil.
    static void PaintHeader(Graphics g, Readings r)
    {
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (Font fKey = new Font("Segoe UI", 8f, FontStyle.Bold))
        using (Font fName = new Font("Segoe UI", 9f))
        using (Font fVal = new Font("Segoe UI Semibold", 10f, FontStyle.Bold))
        {
            string[] keys = new string[] { "RAM", "CPU", "GPU" };
            string[] names = new string[] {
                r.RamTotalGb.HasValue && r.RamUsedGb.HasValue
                    ? r.RamUsedGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " / " +
                      r.RamTotalGb.Value.ToString("0.0", CultureInfo.InvariantCulture) + " GB"
                    : "-",
                r.CpuName, r.GpuName };
            string[] vals = new string[] {
                BarRenderer.Pct(r.RamPct),
                BarRenderer.Pct(r.CpuLoad) + "   " + BarRenderer.Temp(r.CpuTemp),
                BarRenderer.Pct(r.GpuLoad) + "   " + BarRenderer.Temp(r.GpuTemp) };

            int y = 14;
            for (int i = 0; i < keys.Length; i++)
            {
                TextRenderer.DrawText(g, keys[i], fKey, new Point(18, y + 3), MUTED);
                TextRenderer.DrawText(g, names[i], fName, new Point(58, y + 1), TEXT);
                TextRenderer.DrawText(g, vals[i], fVal, new Rectangle(400, y, 240, 22), TEXT,
                    TextFormatFlags.Right | TextFormatFlags.NoPadding);
                y += 28;
            }
            using (Pen p = new Pen(Color.FromArgb(52, 57, 68)))
                g.DrawLine(p, 0, 103, 2000, 103);
        }
    }
}

// ---------------------------------------------------------------- tepsi ikonlari
// Windows 11 gorev cubuguna kendi PENCERENI gomemezsin (eski deskband API'si kaldirildi).
// O alanda desteklenen tek yol: bildirim alani ikonu. Sayiyi ikonun ICINE cizeriz -
// Core Temp / HWiNFO'nun yaptigi sey budur. Her metrik kendi 32x32 ikonu olur.

class TrayTiles : IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool DestroyIcon(IntPtr handle);

    // Ikonlar WinForms NotifyIcon ile DEGIL, dogrudan Shell_NotifyIcon ile eklenir
    // (2026-08-10). Sebep olculdu: Windows 11 "saatin yanina tasima" (IsPromoted)
    // kaydini HKCU\Control Panel\NotifyIconSettings altinda exe yolu + uID kimligine
    // baglar. WinForms uID'yi olusturma SIRASINA gore verir: oturum icinde karo
    // ac/kapat sayaci buyutur, sonraki acilista numaralar basa doner, Windows ikonlari
    // YENI sanir ve tasma paneline atar -- kullanicinin tasimasi olu kimlikte kalir
    // (gelistirme makinesinde 17 eski kayit birikmisti). Burada uID = metrik sabiti
    // (Kind), yani her calistirmada ve her ac/kapatta AYNIDIR.
    const int WM_TRAY_CB = 0x8000 + 44;   // WM_APP + 44
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONDBLCLK = 0x0203,
              WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NID
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(int msg, ref NID data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

    // Explorer coktukten / yeniden basladiktan sonra tepsiyi kurdugunu bu yayinla
    // duyurur; ikonlar o anda AYNI uID'lerle geri eklenmeli (asagida OnMessage).
    static readonly int WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");

    // Geri cagri penceresi. Mesaj-only (HWND_MESSAGE) OLAMAZ: TaskbarCreated
    // HWND_BROADCAST ile yayinlanir ve mesaj-only pencereler yayin almaz --
    // Explorer yeniden basladiginda ikonlar bir daha geri gelmezdi.
    class TrayWnd : NativeWindow
    {
        readonly TrayTiles _o;
        public TrayWnd(TrayTiles o) { _o = o; CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (_o.OnMessage(ref m)) return;
            base.WndProc(ref m);
        }
    }

    TrayWnd _wnd;

    IntPtr Hwnd()
    {
        if (_wnd == null) _wnd = new TrayWnd(this);
        return _wnd.Handle;
    }

    NID Data(int kind)
    {
        NID d = new NID();
        d.cbSize = Marshal.SizeOf(typeof(NID));
        d.hWnd = Hwnd();
        d.uID = kind;
        return d;
    }

    // NIM_ADD false IKI ayri anlama gelir ve API ikisini ayirmaz:
    //  1) ikon ZATEN var (ayni hWnd + uID). Olculdu 2026-10-30: ikonlar yerindeyken
    //     TaskbarCreated gonderildi, dort kind da ayni saniyede false dondu. Oturum
    //     acilisinda Explorer'in kendi yayini bunu dogal olarak yapar, yani eski
    //     "NIM_ADD false" gunluk satirlari cogunlukla ZARARSIZDI.
    //  2) gorev cubugu hazir degil / mesgul: ikon GERCEKTEN yok.
    // NIM_MODIFY ikisini ayirir: ikon varsa basarili olur. Yalniz ikisi de false ise
    // ikon yok sayilir ve Heal yeniden dener.
    bool Add(Tile t)
    {
        try
        {
            NID d = Data(t.Kind);
            d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            d.uCallbackMessage = WM_TRAY_CB;
            d.hIcon = t.LastHandle != IntPtr.Zero ? t.LastHandle : SystemIcons.Application.Handle;
            d.szTip = t.Tip;
            t.Shown = Shell_NotifyIcon(NIM_ADD, ref d) || Shell_NotifyIcon(NIM_MODIFY, ref d);
            if (t.Shown) return true;
            Log.Error("tray-add", "Shell_NotifyIcon ADD+MODIFY false dondu, kind=" + t.Kind);
        }
        catch (Exception ex) { t.Shown = false; Log.Error("tray-add", ex); }
        if (_nextRetry == DateTime.MinValue)
            _nextRetry = DateTime.UtcNow.AddSeconds(RETRY_MIN_SEC);
        return false;
    }

    // Eksik ikonu geri getirir (2026-10-30). Eskiden tek kurtarma yolu TaskbarCreated
    // idi: ikon baska sebeple yok olursa ne yeniden deneme vardi ne iz -- NIM_MODIFY
    // sonucu okunmuyordu. Yalniz-tepsi kipinde bu, uygulamanin tamamen gorunmez
    // kalmasi demekti (BarForm._barHidden yorumundaki "GORUNMEZ OLAMAZ" sozu).
    //
    // Geri cekilme SART: Shell_NotifyIcon mesgul gorev cubugunda UI is parcaciginda
    // saniyelerce bloklanir (hwbar.log 2026-09-16: iki kind arasi 7 sn) ve gorev cubugu
    // acilista bir dakikadan uzun mesgul kalabilir. 2 sn'den 60 sn'ye katlanir; bir
    // turda ilk basarisizlikta durulur, boylece tek deneme tek ikon kadar bekletir.
    const int RETRY_MIN_SEC = 2, RETRY_MAX_SEC = 60;
    int _retrySec = RETRY_MIN_SEC;
    DateTime _nextRetry = DateTime.MinValue;

    void Heal()
    {
        bool missing = false;
        for (int i = 0; i < _tiles.Count; i++) if (!_tiles[i].Shown) { missing = true; break; }
        if (!missing)
        {
            _retrySec = RETRY_MIN_SEC;
            _nextRetry = DateTime.MinValue;
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (now < _nextRetry) return;
        _nextRetry = now.AddSeconds(_retrySec);
        _retrySec = Math.Min(_retrySec * 2, RETRY_MAX_SEC);

        for (int i = 0; i < _tiles.Count; i++)
        {
            Tile t = _tiles[i];
            if (t.Shown) continue;
            if (!Add(t)) return;
            Log.Session("tray geri geldi, kind=" + t.Kind);
        }
    }

    // NIM_SETVERSION cagrilmiyor: eski (V0) davranista lParam dogrudan fare mesajidir,
    // wParam da uID -- ihtiyacimiz olan uc olay icin en yalin sozlesme bu.
    bool OnMessage(ref Message m)
    {
        if (m.Msg == WM_TRAY_CB)
        {
            int kind = (int)m.WParam.ToInt64();
            int ev = (int)m.LParam.ToInt64();
            if (ev == WM_LBUTTONDOWN || ev == WM_RBUTTONDOWN) _lastKind = kind;
            else if (ev == WM_RBUTTONUP)
            {
                _lastKind = kind;
                if (_menu != null)
                {
                    // Tepsi menusu kurali (KB135788): menu acilmadan once uygulamanin
                    // bir penceresi on plana alinmali; menu ayrica kendi Opened
                    // kancasinda ayni isi kendi handle'i icin yapiyor (BuildMenu).
                    try { SetForegroundWindow(Hwnd()); }
                    catch { }
                    _menu.Show(Control.MousePosition);
                }
            }
            else if (ev == WM_LBUTTONDBLCLK)
            {
                if (_onDoubleClick != null) _onDoubleClick(this, EventArgs.Empty);
            }
            return true;
        }
        if (m.Msg == WM_TASKBARCREATED)
        {
            for (int i = 0; i < _tiles.Count; i++) Add(_tiles[i]);
        }
        return false;
    }

    // 32 = FAN_RPM idi; fan urunden kaldirildi (2026-08-09). Deger BILEREK yeniden
    // kullanilmiyor: eski bir cfg'de duran 32, yeni bir metrigi kendiliginden acmasin.
    // THROTTLE = 64 (2026-08-13). 32 ATLANDI: eski FAN_RPM biti oydu ve bilerek
    // yeniden kullanilmiyor -- eski bir cfg'de duran 32, yeni bir metrigi
    // kendiliginden acmamali (ayni gerekce yukarida).
    public const int CPU_LOAD = 1, CPU_TEMP = 2, GPU_LOAD = 4, GPU_TEMP = 8,
                     RAM_LOAD = 16, THROTTLE = 64;
    public const int ALL = CPU_LOAD | CPU_TEMP | GPU_LOAD | GPU_TEMP | RAM_LOAD | THROTTLE;

    // KINDS = bu YAPIDA secilebilen karolar. Store yapisinda CPU sicakligi mimari
    // olarak yok (MSIX surucu tasiyamaz); listede birakmak, secildiginde SONSUZA
    // KADAR "--" gosteren bir karo uretirdi. Cubuk izgarasi, alarm satiri ve acilis
    // menusu Store'da zaten gizleniyordu -- tepsi listesi atlanmisti (2026-08-09).
    // AVAILABLE ayri duruyor cunku ALL hala cfg'nin gecerli bit kumesidir: Pro'da
    // yazilmis bir maske Store'da REDDEDILMEZ, maskelenir.
    // Kisilma IKI YAPIDA da var: frekans orani surucu istemeyen bir Windows
    // sayacindan geliyor (bkz. Throttle). Store'da eksik olan yalniz CPU sicakligi.
#if STORE
    public const int AVAILABLE = CPU_LOAD | GPU_LOAD | GPU_TEMP | RAM_LOAD | THROTTLE;
    public static readonly int[] KINDS = new int[] {
        CPU_LOAD, GPU_LOAD, GPU_TEMP, RAM_LOAD, THROTTLE };
#else
    public const int AVAILABLE = ALL;
    public static readonly int[] KINDS = new int[] {
        CPU_LOAD, CPU_TEMP, GPU_LOAD, GPU_TEMP, RAM_LOAD, THROTTLE };
#endif

    // Ikon icindeki kisa etiket (16x16'ya sigmasi gerekir)
    public static string ShortLabel(int kind)
    {
        switch (kind)
        {
            case CPU_LOAD: return "CPU";
            case CPU_TEMP: return "CPU";
            case GPU_LOAD: return "GPU";
            case GPU_TEMP: return "GPU";
            case THROTTLE: return "THR";
            default: return "RAM";
        }
    }

    // 16 px'te metni buyutmek yerine RENGI ayirmak calisir: hangi sayinin ne oldugu
    // yazidan degil renkten anlasilir.
    public static Color MetricColor(int kind)
    {
        return MetricColor(kind, IsLightTaskbar());
    }

    public static Color MetricColor(int kind, bool lightBar)
    {
        // Kontur olmadan okunurluk zemine bagli: acik gorev cubugunda KOYU murekkep,
        // koyu gorev cubugunda parlak renk. Tema kayit defterinden okunur.
        if (lightBar)
        {
            switch (kind)
            {
                case CPU_LOAD: return Color.FromArgb(255,   8, 106, 134);
                case CPU_TEMP: return Color.FromArgb(255, 168,  74,   0);
                case GPU_LOAD: return Color.FromArgb(255,  92,  46, 176);
                case GPU_TEMP: return Color.FromArgb(255, 170,  20,  78);
                case THROTTLE: return Color.FromArgb(255, 140,  60,  20);
                default: return Color.FromArgb(255,  16, 108,  50);   // RAM
            }
        }
        switch (kind)
        {
            case CPU_LOAD: return Color.FromArgb(255,  94, 216, 230);
            case CPU_TEMP: return Color.FromArgb(255, 255, 170,  90);
            case GPU_LOAD: return Color.FromArgb(255, 189, 154, 255);
            case GPU_TEMP: return Color.FromArgb(255, 255, 122, 160);
            case THROTTLE: return Color.FromArgb(255, 255, 196, 120);
            default: return Color.FromArgb(255, 130, 226, 160);   // RAM
        }
    }

    static bool _lightBar; static DateTime _lightChecked = DateTime.MinValue;

    public static bool IsLightTaskbar()
    {
        if ((DateTime.UtcNow - _lightChecked).TotalSeconds < 20) return _lightBar;
        _lightChecked = DateTime.UtcNow;
        try
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (k != null)
                {
                    object v = k.GetValue("SystemUsesLightTheme");
                    if (v != null) _lightBar = Convert.ToInt32(v) != 0;
                }
            }
        }
        catch { }
        return _lightBar;
    }

    // NOT: birim sembolu (% / derece) tepside CIZILMEZ. 16 px'te okunmuyor ve rakamdan
    // yer caliyordu (olcum 2026-08-09: "50" sembolle 13.0 px, sembolsuz 15.8 px).
    // Hangi metrik oldugu RENKTEN ve arac ipucundan (KindName) anlasilir. Cubukta ise
    // sembol duruyor - orada yer var.

    public static string KindName(int kind)
    {
        switch (kind)
        {
            case CPU_LOAD: return "CPU %";
            case CPU_TEMP: return "CPU " + (char)176;
            case GPU_LOAD: return "GPU %";
            case GPU_TEMP: return "GPU " + (char)176;
            case THROTTLE: return T.S("Throttle %", "Kisilma %");
            default: return "RAM %";
        }
    }

    class Tile
    {
        public int Kind;                 // ayni zamanda ikonun uID'si
        public string Tip = "HWBar";
        public string LastText = "";
        public int LastArgb;
        public int LastStyle = -1;
        public int LastLabelPct = -1;
        public bool LastLight;
        public int LastLabelArgb;
        public IntPtr LastHandle = IntPtr.Zero;
        public bool Shown;               // kabuk ikonu tutuyor mu; false ise Heal yeniden ekler
    }

    readonly List<Tile> _tiles = new List<Tile>();
    ContextMenuStrip _menu;
    EventHandler _onDoubleClick;
    int _mask;

    // Menu HANGI ikondan acildi. Tepsi ikonunu surukleyip cikarmak MUMKUN DEGIL: Windows
    // o hareketi (gorev cubugu <-> tasma paneli) kendi isler, uygulamaya bildirmez --
    // Shell_NotifyIcon geri cagrisi yalniz tiklama/menu mesajlari tasir. Kaldirmanin
    // kesfedilebilir yolu bu yuzden ikonun kendi menusu.
    int _lastKind;
    public int LastKind { get { return _lastKind; } set { _lastKind = value; } }

    public void Attach(ContextMenuStrip menu, EventHandler onDoubleClick)
    {
        _menu = menu; _onDoubleClick = onDoubleClick;
    }

    public void Sync(int mask)
    {
        if (mask == _mask && _tiles.Count > 0) return;
        _mask = mask;

        for (int i = _tiles.Count - 1; i >= 0; i--)
            if ((mask & _tiles[i].Kind) == 0) { Kill(_tiles[i]); _tiles.RemoveAt(i); }

        bool trayOk = true;
        for (int k = 0; k < KINDS.Length; k++)
        {
            if ((mask & KINDS[k]) == 0) continue;
            bool exists = false;
            for (int i = 0; i < _tiles.Count; i++) if (_tiles[i].Kind == KINDS[k]) exists = true;
            if (exists) continue;

            Tile t = new Tile();
            t.Kind = KINDS[k];
            t.Tip = "HWBar - " + KindName(t.Kind);
            // Bir ikon eklenemediyse digerleri de eklenemez: her biri ayni bloklamayi
            // yeniden yasatmasin, kalanini Heal getirir.
            if (trayOk) trayOk = Add(t);
            _tiles.Add(t);
        }
    }

    public void Update(Readings r, Style st)
    {
        Color tone = BarRenderer.ToneOf(st);
        bool light0 = IsLightTaskbar();
        for (int i = 0; i < _tiles.Count; i++)
        {
            Tile t = _tiles[i];
            string text; string tip; float? v;
            switch (t.Kind)
            {
                case CPU_LOAD:
                    v = r.CpuLoad; text = Num(v); tip = "CPU " + BarRenderer.Pct(v); break;
                case CPU_TEMP:
                    v = r.CpuTemp; text = Num(v); tip = "CPU " + BarRenderer.Temp(v); break;
                case GPU_LOAD:
                    v = r.GpuLoad; text = Num(v); tip = "GPU " + BarRenderer.Pct(v); break;
                case GPU_TEMP:
                    v = r.GpuTemp; text = Num(v); tip = "GPU " + BarRenderer.Temp(v); break;
                case THROTTLE:
                    // Yuk gecidi altinda null gelir ve karo "--" gosterir; bu DOGRU:
                    // olcum yok demek, "kisilma yok" demek degil (kisit 5).
                    //
                    // IPUCU ise HAM ORANI gosterir ve GECITSIZDIR. Sebep (2026-08-22):
                    // saglikli bir turbo dizustunde oran %130 civarindadir, yani kisilma
                    // kalici olarak 0 / "--" okunur ve kullanici olcumun HIC calismadigini
                    // sanir. Oran canli bir sayidir: olcumun ayakta oldugunu kanitlar ve
                    // 0'in "olcemedim" degil "kisilma yok" demek oldugunu gosterir.
                    // Karonun SAYISI degismedi -- yalniz ipucu.
                    v = r.CpuThrottlePct; text = Num(v);
                    tip = T.S("Throttle ", "Kisilma ") + BarRenderer.Pct(v)
                        + T.S("  (speed ", "  (hiz ") + BarRenderer.Pct(r.CpuFreqRatio) + ")";
                    break;
                default:
                    v = r.RamPct; text = Num(v); tip = "RAM " + BarRenderer.Pct(v); break;
            }

            // SAYININ rengi cubuktakiyle AYNI yerden geliyor: ayni esikler, ayni
            // renkler. Eskiden burada metrigin kimlik rengi kullaniliyordu ve serin
            // bir GPU tepside kirmizi gorunebiliyordu.
            Color c = BarRenderer.LevelColor(BarRenderer.LevelOf(t.Kind, v), st, tone, light0);

            // Etiket her zaman NOTR murekkep (karar 2026-08-09). Once metrigin kimlik
            // rengiyle boyaniyordu; kirmizi bir "GPU" etiketi, sayi yesilken bile
            // uyari gibi okunuyordu. Anlami tasiyan tek sey SAYININ rengi olmali.
            Color lab = Color.Empty;

            // Ikon yalnizca DEGISINCE yeniden uretilir: her saniye handle uretmek sizdirir.
            bool light = IsLightTaskbar();
            if (text == t.LastText && c.ToArgb() == t.LastArgb && st.TrayStyle == t.LastStyle
                && st.TrayLabelPct == t.LastLabelPct && light == t.LastLight
                && lab.ToArgb() == t.LastLabelArgb)
                continue;
            t.LastLabelArgb = lab.ToArgb();
            t.LastText = text; t.LastArgb = c.ToArgb(); t.LastStyle = st.TrayStyle;
            t.LastLabelPct = st.TrayLabelPct;
            t.LastLight = light;

            IntPtr h;
            using (Bitmap bmp = RenderIconBitmap(text, c, st.TrayStyle,
                ShortLabel(t.Kind), st.TrayLabelPct, IconPx(), lab))
                h = bmp.GetHicon();

            // NOTIFYICONDATAW.szTip 128 karakter (WinForms'un 63 siniri ANSI kalintisiydi).
            t.Tip = tip.Length > 127 ? tip.Substring(0, 127) : tip;
            NID d = Data(t.Kind);
            d.uFlags = NIF_ICON | NIF_TIP;
            d.hIcon = h;
            d.szTip = t.Tip;
            // false = ikon artik yok. Bu dongu devam eder (LastHandle tazelenir), sondaki
            // Heal ikonu GUNCEL resimle geri ekler.
            if (t.Shown && !Shell_NotifyIcon(NIM_MODIFY, ref d)) t.Shown = false;

            // Kabuk ikonu kopyalar; eski handle MODIFY'dan sonra guvenle yok edilir.
            if (t.LastHandle != IntPtr.Zero) DestroyIcon(t.LastHandle);
            t.LastHandle = h;
        }
        Heal();
    }

    // Uyari islevi korunur: esigin ustunde renk kirmiziya/sariya kayar, altinda metrik rengi.

    static string Num(float? v)
    {
        if (!v.HasValue) return "--";
        return v.Value.ToString("0", CultureInfo.InvariantCulture);
    }

    // Ikon SISTEMIN kucuk-ikon olcusunde uretilir (100%%'te 16, 150%%'te 24 px).
    // 32 px uretip Windows'a kuculttururken bulaniklasiyordu.
    // Bu boyutta KONTUR YOK: 1 px golge glifin yarisini yiyor, okunurlugu dusuruyor.
    public static int IconPx()
    {
        int px = 16;
        try { px = SystemInformation.SmallIconSize.Width; }
        catch { }
        if (px < 16) px = 16;
        if (px > 64) px = 64;
        return px;
    }

    public static Bitmap RenderIconBitmap(string text, Color color, int style,
                                          string label, int labelPct, int px)
    {
        return RenderIconBitmap(text, color, style, label, labelPct, px, Color.Empty);
    }

    // labelColor Empty ise notr murekkep (LabelInk) kullanilir.
    public static Bitmap RenderIconBitmap(string text, Color color, int style,
                                          string label, int labelPct, int px,
                                          Color labelColor)
    {
        Bitmap bmp = new Bitmap(px, px, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            if (labelColor.IsEmpty) labelColor = LabelInk();

            // IC BOSLUK. Glif kutuyu birebir doldurunca dis kenari tam piksel sinirinda
            // bitiyor: yumusama (anti-aliasing) icin yer kalmiyor, kenar sert kesiliyor ve
            // goz bunu "sagi/alti kayip" diye okuyor. Olculdu 2026-08-09: pay yokken
            // "5, 8, 44, 71, 86, 100" degerlerinin HEPSI en az iki kenara deger halde
            // ciziliyordu. px'in %3'u kadar pay (16 px'te 0.48) sorunu bitiriyor ve
            // rakamdan yalnizca ~1 px goturuyor.
            float pad = px * 0.03f;
            float inX = pad, inW = px - 2 * pad;

            if (style == 1)
            {
                // Etiket GENISLIKLE sinirli (3 harf 16 px'e sigmali), bu yuzden once
                // onun dogal yuksekligi hesaplanir; KALAN her piksel sayiya verilir.
                // Aralarinda sac teli kadar bosluk. Once px'in %5'iydi: 16 px'te 0,8
                // piksel, yani yumusama disinda HIC -- etiket ile rakam yapisik
                // gorunuyordu (2026-08-22). Taban 1 px
                // kondu; oran DPI ile buyusun diye duruyor (24 px'te 1,7 / 32 px'te 2,2).
                // Daha fazlasi rakamdan yukseklik goturur, 16 px'te en pahali sey o.
                float gap = Math.Max(1f, px * 0.07f);
                float labelH = InkAspectHeight(label, px);
                // Etiket ust siniri artik AYARDAN gelir (Style.TrayLabelPct, varsayilan %28).
                // Oran olarak tutulur ki DPI ile buyusun: 16 px kutuda 1 px = %6.25.
                float maxLabel = px * (labelPct / 100f);
                if (labelH > maxLabel) labelH = maxLabel;

                // Ikisi de GERILIR: 16 px'te kalan yeri sonuna kadar kullanmanin baska yolu yok.
                FillTight(g, label, new RectangleF(inX, pad, inW, labelH), labelColor, true);
                FillTight(g, text,
                    new RectangleF(inX, pad + labelH + gap, inW, px - pad - labelH - gap - pad),
                    color, true);
            }
            else
            {
                FillTight(g, text, new RectangleF(inX, pad, inW, px - 2 * pad), color, false);
            }
        }
        return bmp;
    }

    // Tepsi glifleri DUZ kesimle cizilir (2026-08-09 denemesi): 16 px'te kalin kesim
    // condensed ailede rakamlari birbirine yapistiriyordu ("71" -> "pi" gibi). Geri almak
    // istersen tek yer burasi.
    const FontStyle GLYPH_STYLE = FontStyle.Regular;

    // Metin verilen genislige sigdirildiginda kaplayacagi yukseklik (murekkep oranindan).
    static float InkAspectHeight(string text, float width)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        using (GraphicsPath path = new GraphicsPath())
        {
            path.AddString(text, TrayFamily(), (int)GLYPH_STYLE, 100f, PointF.Empty,
                StringFormat.GenericTypographic);
            RectangleF ink = path.GetBounds();
            if (ink.Width <= 0) return 0f;
            return width * (ink.Height / ink.Width);
        }
    }

    // 16 px'te belirleyici olan sey HARF GENISLIGI. Olculdu (2026-08-08, '85' 16 px'e
    // sigdirildiginda elde edilen rakam yuksekligi):
    //   Segoe UI 11.08 | Arial Narrow 13.69 | Bahnschrift SemiCondensed 13.47
    //   Bahnschrift Condensed 15.79  <-- kazanan
    // Yoksa sirayla geri dusulur; hicbiri yoksa Segoe UI.
    static FontFamily _trayFam;

    static FontFamily TrayFamily()
    {
        if (_trayFam != null) return _trayFam;
        string[] names = new string[] {
            "Bahnschrift Condensed", "Bahnschrift SemiCondensed", "Arial Narrow", "Segoe UI" };
        for (int i = 0; i < names.Length; i++)
        {
            try
            {
                FontFamily f = new FontFamily(names[i]);
                if (f.IsStyleAvailable(GLYPH_STYLE)) { _trayFam = f; return _trayFam; }
                f.Dispose();
            }
            catch { }
        }
        _trayFam = FontFamily.GenericSansSerif;
        return _trayFam;
    }

    static Color LabelInk()
    {
        // Acik gorev cubugunda SIYAHA yakin (karar 2026-08-09): 60,66,78 gri
        // duruyordu ve 16 px'te sayidan once etiket kayboluyordu. Koyu temada
        // ayni is icin acik gri.
        return IsLightTaskbar()
            ? Color.FromArgb(255, 24, 26, 30)
            : Color.FromArgb(255, 198, 206, 220);
    }

    // Ayar penceresindeki onizleme icin gorev cubugu zemini. Ikonlar cubugun temasina gore
    // renkleniyor; koyu ayar karti uzerine cizilince ACIK temada etiket kayboluyordu
    // (2026-08-09: SystemUsesLightTheme=1 iken etiket koyu gri, kart da koyu).
    // Onizlemeyi gercek zeminde gostermek hem dogru hem okunur.
    public static Color TaskbarBg()
    {
        return IsLightTaskbar()
            ? Color.FromArgb(255, 243, 243, 243)
            : Color.FromArgb(255, 32, 32, 32);
    }

    // Metni glif YOLU olarak alir, MUREKKEP sinir kutusunu olcer ve hedef kutuyu
    // tam dolduracak sekilde olcekler. MeasureString'in tasidigi ust/alt bosluk
    // (ascent/descent) boylece hic yer kaplamaz - "gap 0" istegi ancak boyle karsilanir.
    //
    // stretch=true ise oranti KORUNMAZ: metin kutuyu her iki eksende doldurur. 16 px'te
    // istenen bu -- "100" ile "71" ayni boyda gorunsun diye (olcum 2026-08-09: orantili
    // olcekte "100" 11.3 px'e dusuyordu, "50" 15.8 px'ti).
    static void FillTight(Graphics g, string text, RectangleF box, Color color, bool stretch)
    {
        if (string.IsNullOrEmpty(text) || box.Width < 2 || box.Height < 2) return;
        FontFamily fam = TrayFamily();
        using (GraphicsPath path = new GraphicsPath())
        {
            path.AddString(text, fam, (int)GLYPH_STYLE, 100f, PointF.Empty,
                StringFormat.GenericTypographic);
            RectangleF ink = path.GetBounds();
            if (ink.Width <= 0 || ink.Height <= 0) return;

            // Rakam yuksekligi REFERANS glife gore: "8" ile "100" ayni boyda gorunur.
            float refH = ink.Height;
            using (GraphicsPath refPath = new GraphicsPath())
            {
                refPath.AddString("0", fam, (int)GLYPH_STYLE, 100f, PointF.Empty,
                    StringFormat.GenericTypographic);
                RectangleF ri = refPath.GetBounds();
                if (ri.Height > 0) refH = ri.Height;
            }

            float sx, sy;
            if (stretch)
            {
                sx = box.Width / ink.Width;
                sy = box.Height / refH;
            }
            else
            {
                float s = box.Height / refH;
                if (ink.Width * s > box.Width) s = box.Width / ink.Width;
                sx = s; sy = s;
            }

            float drawW = ink.Width * sx, drawH = ink.Height * sy;
            float ox = box.X + (box.Width - drawW) / 2f;
            float oy = box.Y + (box.Height - drawH) / 2f;

            using (Matrix m = new Matrix())
            {
                m.Translate(ox, oy);
                m.Scale(sx, sy);
                m.Translate(-ink.X, -ink.Y);
                path.Transform(m);
            }
            using (Brush b = new SolidBrush(color)) g.FillPath(b, path);
        }
    }

    void Kill(Tile t)
    {
        try
        {
            NID d = Data(t.Kind);
            Shell_NotifyIcon(NIM_DELETE, ref d);
            if (t.LastHandle != IntPtr.Zero) DestroyIcon(t.LastHandle);
            t.LastHandle = IntPtr.Zero;
        }
        catch (Exception ex) { Log.Error("tray-kill", ex); }
    }

    public void Dispose()
    {
        for (int i = 0; i < _tiles.Count; i++) Kill(_tiles[i]);
        _tiles.Clear();
        if (_wnd != null)
        {
            try { _wnd.DestroyHandle(); }
            catch { }
            _wnd = null;
        }
    }
}

// ---------------------------------------------------------------- ilk acilis
// Tek seferlik "nasil kullanilir" penceresi. Neden var: olculdu (2026-08-09,
// tum kullanici izi silinip sifirdan calistirildi) -- Windows YENI tepsi
// ikonlarini tasma panelinin (^) arkasina koyuyor, yani urunun ana ozelligi
// ilk acilista GORUNMUYOR. Bunu duzeltecek bir API yok (sabitleme durumu
// Windows'un kendi kaydinda; oraya yazmak politika 10.2.8'e takilir), o yuzden
// tek dogru cozum kullaniciya SOYLEMEK.
//
// Video KOYULMADI: urunun iddiasi tek kucuk dosya (Store exe'si 95 KB). Video
// magaza sayfasinin trailer alanina ait, uygulamanin icine degil.
class WelcomeForm : Form
{
    const int W = 520, PAD = 26;

    readonly BarForm _bar;

    public WelcomeForm(BarForm bar)
    {
        _bar = bar;
        Text = "HWBar";
        Chrome.SetIcon(this);
        BackColor = Ui.BG;
        ForeColor = Ui.TEXT;
        Font = Ui.F;
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;

        string[] heads = new string[] {
            T.S("Your numbers live next to the clock",
                "Sayilar saatin yaninda durur"),
            T.S("Right-click for everything",
                "Her sey sag tikta"),
            T.S("Set an alarm if you want one",
                "Istersen alarm kur")
        };

        string tempWord = Sensors.IsStoreBuild
            ? T.S("GPU temperature or RAM use", "GPU sicakligi ya da RAM kullanimi")
            : T.S("CPU/GPU temperature or RAM use", "CPU/GPU sicakligi ya da RAM kullanimi");

        string[] bodies = new string[] {
            T.S("Windows hides new tray icons behind the ^ arrow. Open it once and drag CPU, GPU and RAM onto the taskbar - they stay there from then on.",
                "Windows yeni tepsi ikonlarini ^ okunun arkasina gizler. Bir kez acip CPU, GPU ve RAM'i gorev cubuguna surukle; bundan sonra orada kalirlar."),
            T.S("Right-click the bar or any tray icon: settings, screen position, hide the bar, mute the alarm, exit.",
                "Cubuga ya da herhangi bir tepsi ikonuna sag tikla: ayarlar, ekran konumu, cubugu gizle, alarmi sustur, cikis."),
            T.S("Settings > Alarm plays a short chime when " + tempWord + " stays above your limit. It is off until you turn it on.",
                "Ayarlar > Alarm, " + tempWord + " sinirinin uzerinde kalirsa kisa bir uyari sesi calar. Sen acana kadar kapalidir.")
        };

        int y = PAD;
        Label title = new Label();
        title.Text = T.S("Welcome to HWBar", "HWBar'a hos geldin");
        title.Font = new Font("Segoe UI Semibold", 14f);
        title.ForeColor = Ui.TEXT; title.BackColor = Color.Transparent;
        title.AutoSize = true;
        title.Location = new Point(PAD, y);
        Controls.Add(title);
        y += 42;

        for (int i = 0; i < heads.Length; i++)
        {
            Step s = new Step(i + 1, heads[i], bodies[i], W - 2 * PAD);
            s.Location = new Point(PAD, y);
            Controls.Add(s);
            y += s.Height + 14;
        }

        y += 6;
        Btn ok = new Btn(T.S("Got it", "Anladim"), 120);
        ok.Primary = true;
        ok.Location = new Point(W - PAD - 120, y);
        ok.Changed += delegate { Close(); };
        Controls.Add(ok);

        Btn settings = new Btn(T.S("Open settings", "Ayarlari ac"), 150);
        settings.Location = new Point(W - PAD - 120 - 14 - 150, y);
        settings.Changed += delegate { Close(); _bar.OpenSettingsPublic(); };
        Controls.Add(settings);

        ClientSize = new Size(W, y + 32 + PAD);
    }

    // Numarali madde: solda daire, sagda baslik + saran govde metni.
    class Step : Panel
    {
        readonly int _no;
        readonly string _head, _body;

        public Step(int no, string head, string body, int width)
        {
            _no = no; _head = head; _body = body;
            BackColor = Ui.BG;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Width = width;
            Height = Measure(width);
        }

        int Measure(int width)
        {
            using (Bitmap b = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(b))
            {
                SizeF sz = g.MeasureString(_body, Ui.F, width - 44);
                return 22 + (int)Math.Ceiling(sz.Height) + 6;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle dot = new Rectangle(0, 1, 22, 22);
            using (Brush b = new SolidBrush(Ui.TRACK)) g.FillEllipse(b, dot);
            using (Brush b = new SolidBrush(Ui.ACCENT))
            using (StringFormat f = new StringFormat())
            {
                f.Alignment = StringAlignment.Center;
                f.LineAlignment = StringAlignment.Center;
                g.DrawString(_no.ToString(CultureInfo.InvariantCulture), Ui.FB, b, dot, f);
            }

            using (Brush b = new SolidBrush(Ui.TEXT))
                g.DrawString(_head, Ui.FB, b, new PointF(34, 3));
            using (Brush b = new SolidBrush(Ui.MUTED))
                g.DrawString(_body, Ui.F, b,
                    new RectangleF(34, 22, Width - 44, Height - 22));
        }
    }
}
