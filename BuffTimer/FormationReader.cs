using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>출격 편성 화면 한 자리(스트라이커 4 + 스페셜 2)의 정보</summary>
    public class FormationMember
    {
        public int Position;        // 0~3 스트라이커, 4~5 스페셜
        public bool BlueStar;       // 파란 별 = 전무 있음
        public int WeaponStar;      // 파란 별 숫자 (2~4를 읽음, 못 읽으면 1로 봄), 노란 별이면 0
        public byte[] NameBgra;     // 이름표 글자 부분 (문자 인식용, 2배 확대)
        public int NameW, NameH;
        public int[] NameProfile;    // 편성이 바뀌었는지 비교용 (10픽셀 열마다 글자 픽셀 수)
        public byte[] NameGray;      // 이름표 원래 밝기 (1배) — 문자 인식을 다른 방식으로 다시 해 볼 때
        public int NameGrayW, NameGrayH;
        public string PositionText;  // 스트라이커 이름표 위 FRONT/MIDDLE/BACK → "Front"/"Middle"/"Back", 모르면 null
    }

    /// <summary>
    /// 출격 편성 화면에서 자리별 파란 별(전무 성급)과 이름표를 읽는다.
    /// 좌표는 2560x1440 기준이고 다른 해상도는 비율로 맞춘다.
    /// </summary>
    public sealed class FormationReader : IDisposable
    {
        private const int BaseW = 2560, BaseH = 1440;
        private Bitmap _shot = new Bitmap(BaseW, BaseH, PixelFormat.Format24bppRgb);

        private static readonly Rectangle StartButton = new Rectangle(2200, 1240, 320, 160);
        private static readonly Rectangle StrikerLabel = new Rectangle(120, 1110, 180, 65);
        private static Rectangle StarBox(int pos) { return pos < 4 ? new Rectangle(425 + 448 * pos, 1040, 65, 65) : new Rectangle(834 + 699 * (pos - 4), 1303, 65, 65); }
        private static Rectangle NameBox(int pos) { return pos < 4 ? new Rectangle(520 + 448 * pos, 1058, 280, 60) : new Rectangle(920 + 699 * (pos - 4), 1320, 260, 75); }

        private const int TW = 12, TH = 18;
        private static readonly Dictionary<int, string> TemplateText = new Dictionary<int, string>
        {
            { 2, "004999999930004999999982000111116995000000001999000000002994000000007993000000007993000000069982000002699930000169996000003699931000029997300000289960000000399710000000399400000000899611111100999999999910999999999910" },
            { 3, "004999999930004999999982000111116999000000001999000000001999000000001999000000016994002333499940018999999910016666679971000000018993000000018993000000049982000000059970000000399940111113899500999999995000999999931000" },
            { 4, "000000004999000000039998000000069997000000499995000003999993000019999993000049989982000499628981002997139970005991039970049960059950399710069920799866699986899999999998566666899974000000399610000000599500000000599500" },
        };

        /// <summary>화면을 찍어서 출격 편성 화면이면 6자리 정보를, 아니면 null을 돌려준다.</summary>
        /// <summary>편성 화면에서 스트라이커 이름표 줄(별·위치 글자·이름). 창이 16:9보다 세로로 길면 이 줄은 남는 공간의 3/4만큼 내려감</summary>
        private static readonly Rectangle StrikerBand = new Rectangle(380, 940, 1900, 200);

        public List<FormationMember> Read()
        {
            GameWindow.Update();
            using (var raw = GameWindow.CaptureClient())
                GameWindow.DrawFrame(raw, _shot, 1.0, Tuple.Create(StrikerBand, 0.75));

            var data = _shot.LockBits(new Rectangle(0, 0, BaseW, BaseH), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            byte[] px;
            int stride = data.Stride;
            try
            {
                px = new byte[stride * BaseH];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
            }
            finally { _shot.UnlockBits(data); }

            return ReadFrom(px, stride);
        }

        /// <summary>2560x1440 BGR 화면 데이터에서 읽기 (테스트용으로 따로 분리)</summary>
        public static List<FormationMember> ReadFrom(byte[] px, int stride)
        {
            // 1) 노란 출격 버튼
            // 출격 화면(노란 출격 버튼) 또는 메인 메뉴 부대 편성 화면(왼쪽 아래 빨간 "STRIKER" 글자)
            bool start = Fraction(px, stride, StartButton, (r, g, b) => r > 220 && g > 190 && b < 120) >= 0.6;
            bool strikerLabel = Fraction(px, stride, StrikerLabel, (r, g, b) => r > 180 && g < 90) > 0.1;
            if (!start && !strikerLabel) return null;
            // 2) 이름표 흰 바탕 (스트라이커 4자리 중 3자리 이상)
            int plates = 0;
            for (int pos = 0; pos < 4; pos++)
                if (Fraction(px, stride, NameBox(pos), (r, g, b) => (r * 299 + g * 587 + b * 114) / 1000 > 225) > 0.7) plates++;
            if (plates < 3) return null;

            var list = new List<FormationMember>();
            for (int pos = 0; pos < 6; pos++)
            {
                var m = new FormationMember { Position = pos };
                ReadStar(px, stride, StarBox(pos), m);
                // 스트라이커 이름표 오른쪽 위에는 리더(L)·조력자(A) 배지가 걸쳐서 이름 글자로 잘못 섞이므로 오른쪽 25픽셀은 뺀다
                // (가장 긴 이름 '주리(아르바이트)'도 236픽셀 안에 끝남)
                var nb = NameBox(pos);
                if (pos < 4) nb = new Rectangle(nb.X, nb.Y, 255, nb.Height);
                CutName(px, stride, nb, m);
                if (pos < 4) m.PositionText = ReadPositionWord(px, stride, pos);
                list.Add(m);
            }
            return list;
        }

        /// <summary>
        /// 이름표 위 FRONT / MIDDLE / BACK 글자. 오른쪽 정렬이라 글자가 시작하는 위치로 구분한다
        /// (2560 기준 상자 안에서 MIDDLE 5, FRONT 14, BACK 23픽셀부터 시작). 같은 오인식 이름 중에서 고를 때 씀.
        /// </summary>
        private static string ReadPositionWord(byte[] px, int stride, int pos)
        {
            int x0 = 475 + 448 * pos, y0 = 995, w = 180, h = 38;
            int tag = w;   // 오른쪽 색깔 태그(무기 종류) 시작
            for (int x = 0; x < w; x++)
            {
                int n = 0;
                for (int y = 0; y < h; y++)
                {
                    int i = (y0 + y) * stride + (x0 + x) * 3;
                    int b = px[i], g = px[i + 1], r = px[i + 2];
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 80) n++;
                }
                if (n > 15) { tag = x; break; }
            }
            int first = -1, dark = 0;
            for (int x = 0; x < tag - 2; x++)
            {
                int n = 0;
                for (int y = 0; y < h; y++)
                {
                    int i = (y0 + y) * stride + (x0 + x) * 3;
                    int b = px[i], g = px[i + 1], r = px[i + 2];
                    if (Math.Max(r, Math.Max(g, b)) < 130 && b >= r && b - r < 80) n++;
                }
                dark += n;
                if (n >= 3 && first < 0) first = x;
            }
            if (first < 0 || dark < 400) return null;
            if (first < 10) return "Middle";
            if (first < 19) return "Front";
            if (first < 30) return "Back";
            return null;
        }

        private static double Fraction(byte[] px, int stride, Rectangle r, Func<int, int, int, bool> test)
        {
            int hit = 0, n = 0;
            for (int y = r.Top; y < r.Bottom; y += 2)
                for (int x = r.Left; x < r.Right; x += 2)
                {
                    int i = y * stride + x * 3;
                    if (test(px[i + 2], px[i + 1], px[i])) hit++;
                    n++;
                }
            return n == 0 ? 0 : (double)hit / n;
        }

        private static void ReadStar(byte[] px, int stride, Rectangle r, FormationMember m)
        {
            // 별 색: 채도 있는 픽셀에서 (파랑 - 빨강) 평균
            long br = 0; int n = 0;
            var lum = new byte[r.Width * r.Height];
            for (int y = 0; y < r.Height; y++)
                for (int x = 0; x < r.Width; x++)
                {
                    int i = (r.Top + y) * stride + (r.Left + x) * 3;
                    int b = px[i], g = px[i + 1], rr = px[i + 2];
                    lum[y * r.Width + x] = (byte)((rr * 299 + g * 587 + b * 114 + 500) / 1000);
                    if (Math.Max(rr, Math.Max(g, b)) - Math.Min(rr, Math.Min(g, b)) > 60) { br += b - rr; n++; }
                }
            m.BlueStar = n > 50 && (double)br / n > 40;
            if (!m.BlueStar) { m.WeaponStar = 0; return; }
            m.WeaponStar = ClassifyDigit(lum, r.Width, r.Height);
        }

        /// <summary>별 안의 어두운 숫자(가장 큰 덩어리)를 12x18로 줄여 2·3·4와 비교. 아니면 1로 봄</summary>
        private static int ClassifyDigit(byte[] lum, int w, int h)
        {
            var bin = new bool[w * h];
            for (int i = 0; i < bin.Length; i++) bin[i] = lum[i] < 85;
            var label = new int[w * h];
            int next = 0, bestId = 0, bestN = 0, bx0 = 0, bx1 = 0, by0 = 0, by1 = 0;
            var stack = new Stack<int>();
            for (int p = 0; p < bin.Length; p++)
            {
                if (!bin[p] || label[p] != 0) continue;
                int id = ++next, n = 0, x0 = w, x1 = -1, y0 = h, y1 = -1;
                label[p] = id; stack.Push(p);
                while (stack.Count > 0)
                {
                    int q = stack.Pop(), qx = q % w, qy = q / w; n++;
                    if (qx < x0) x0 = qx; if (qx > x1) x1 = qx; if (qy < y0) y0 = qy; if (qy > y1) y1 = qy;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = qx + dx, ny = qy + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int np = ny * w + nx;
                            if (bin[np] && label[np] == 0) { label[np] = id; stack.Push(np); }
                        }
                }
                if (n > bestN) { bestN = n; bestId = id; bx0 = x0; bx1 = x1; by0 = y0; by1 = y1; }
            }
            if (bestN < 30) return 1;

            int pw = bx1 - bx0 + 1, ph = by1 - by0 + 1;
            var f = new double[TW * TH];
            double sx = (double)pw / TW, sy = (double)ph / TH;
            for (int ty = 0; ty < TH; ty++)
            {
                double fy0 = ty * sy, fy1 = fy0 + sy;
                for (int tx = 0; tx < TW; tx++)
                {
                    double fx0 = tx * sx, fx1 = fx0 + sx, acc = 0;
                    for (int yy = (int)fy0; yy < Math.Min(ph, (int)Math.Ceiling(fy1)); yy++)
                    {
                        double fy = Math.Min(fy1, yy + 1) - Math.Max(fy0, yy);
                        if (fy <= 0) continue;
                        for (int xx = (int)fx0; xx < Math.Min(pw, (int)Math.Ceiling(fx1)); xx++)
                        {
                            double fx = Math.Min(fx1, xx + 1) - Math.Max(fx0, xx);
                            if (fx > 0 && label[(by0 + yy) * w + bx0 + xx] == bestId) acc += fx * fy;
                        }
                    }
                    f[ty * TW + tx] = acc / (sx * sy);
                }
            }
            int best = 1; double bestD = 0.18;   // 2·3·4 어느 것과도 가깝지 않으면 1
            foreach (var kv in TemplateText)
            {
                double s = 0;
                for (int i = 0; i < f.Length; i++) s += Math.Abs(f[i] - (kv.Value[i] - '0') / 9.0);
                s /= f.Length;
                if (s < bestD) { bestD = s; best = kv.Key; }
            }
            return best;
        }

        /// <summary>
        /// 이름표 부분: 남색 글자만 검게, 나머지는 하얗게 만든 뒤 3배로 키워 BGRA로 (문자 인식이 더 정확해짐).
        /// 해시는 글자 모양만으로 계산해서 별 표시가 바뀌어도 같은 편성으로 본다.
        /// </summary>
        private static void CutName(byte[] px, int stride, Rectangle r, FormationMember m)
        {
            const int S = 3;
            int w = r.Width * S, h = r.Height * S;
            var outp = new byte[w * h * 4];
            var colDark = new int[r.Width / 10 + 1];
            var gray = new byte[r.Width * r.Height];
            for (int y = 0; y < r.Height; y++)
                for (int x = 0; x < r.Width; x++)
                {
                    int i = (r.Top + y) * stride + (r.Left + x) * 3;
                    int l = (px[i + 2] * 299 + px[i + 1] * 587 + px[i] * 114) / 1000;
                    gray[y * r.Width + x] = (byte)l;
                    // 글자(어두움)는 그대로 진하게, 밝은 배경은 흰색으로
                    byte v = (byte)(l < 140 ? Math.Max(0, (l - 40) * 255 / 100) : 255);
                    if (l < 140 && v > 120) v = 120;
                    for (int dy = 0; dy < S; dy++)
                        for (int dx = 0; dx < S; dx++)
                        {
                            int o = ((y * S + dy) * w + x * S + dx) * 4;
                            outp[o] = v; outp[o + 1] = v; outp[o + 2] = v; outp[o + 3] = 255;
                        }
                    if (l < 140) colDark[x / 10]++;
                }
            m.NameBgra = outp; m.NameW = w; m.NameH = h; m.NameProfile = colDark;
            m.NameGray = gray; m.NameGrayW = r.Width; m.NameGrayH = r.Height;
        }

        /// <summary>
        /// 문자 인식을 다른 방식으로 다시 해 볼 그림. 1: 원래 밝기 그대로 2배, 2: 진하게 이진화 4배 + 여백.
        /// (같은 이름표도 처리 방식에 따라 인식이 갈려서, 첫 결과가 학생 이름과 안 맞으면 이것들로 다시 읽음)
        /// </summary>
        public static byte[] NameVariant(FormationMember m, int variant, out int w, out int h)
        {
            if (variant == 3) return DoubledName(m, out w, out h);
            int S = variant == 1 ? 2 : 4, pad = variant == 1 ? 0 : 24;
            int gw = m.NameGrayW, gh = m.NameGrayH;
            w = gw * S + pad * 2; h = gh * S + pad * 2;
            var outp = new byte[w * h * 4];
            for (int i = 0; i < outp.Length; i++) outp[i] = 255;
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int l = m.NameGray[y * gw + x];
                    byte v = variant == 1 ? (byte)l : (byte)(l < 150 ? 0 : 255);
                    for (int dy = 0; dy < S; dy++)
                        for (int dx = 0; dx < S; dx++)
                        {
                            int o = ((pad + y * S + dy) * w + pad + x * S + dx) * 4;
                            outp[o] = v; outp[o + 1] = v; outp[o + 2] = v; outp[o + 3] = 255;
                        }
                }
            return outp;
        }

        /// <summary>
        /// 3번 방식: 글자 부분만 딱 잘라 글자 높이 40픽셀로 맞추고, 같은 이름을 두 번 나란히 붙인 그림.
        /// 윈도우 문자 인식이 '슌', '아루', '유즈'처럼 짧은 이름은 글자로 안 보고 빈 결과를 내는 경우가 많아서
        /// 줄을 길게 만들어 준다. 결과는 UndoubleName으로 반만 쓴다.
        /// </summary>
        private static byte[] DoubledName(FormationMember m, out int w, out int h)
        {
            int gw = m.NameGrayW, gh = m.NameGrayH;
            int x0 = gw, x1 = -1, y0 = gh, y1 = -1;
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                    if (m.NameGray[y * gw + x] < 150)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 < x0) { x0 = 0; x1 = gw - 1; y0 = 0; y1 = gh - 1; }
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
            const int TH = 40, PAD = 30;
            double sc = (double)TH / bh;
            int tw = Math.Max(1, (int)Math.Round(bw * sc));
            int gap = TH;   // 한 글자 정도 띄움
            w = PAD * 2 + tw * 2 + gap; h = PAD * 2 + TH;
            var outp = new byte[w * h * 4];
            for (int i = 0; i < outp.Length; i++) outp[i] = 255;
            for (int copy = 0; copy < 2; copy++)
            {
                int ox = PAD + copy * (tw + gap);
                for (int y = 0; y < TH; y++)
                    for (int x = 0; x < tw; x++)
                    {
                        int sx = Math.Min(gw - 1, x0 + (int)(x / sc)), sy = Math.Min(gh - 1, y0 + (int)(y / sc));
                        byte v = m.NameGray[sy * gw + sx] < 150 ? (byte)0 : (byte)255;
                        int o = ((PAD + y) * w + ox + x) * 4;
                        outp[o] = v; outp[o + 1] = v; outp[o + 2] = v;
                    }
            }
            return outp;
        }

        /// <summary>"아루 아루" → "아루". 두 번 읽힌 게 아니면 그대로</summary>
        public static string UndoubleName(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            var parts = text.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts.Length % 2 == 0)
            {
                int half = parts.Length / 2;
                return string.Join(" ", parts, 0, half);   // 앞쪽 절반 (뒤쪽과 조금 달라도 앞쪽을 씀)
            }
            var t = text.Replace(" ", "");
            if (t.Length % 2 == 0 && t.Length >= 2 && t.Substring(0, t.Length / 2) == t.Substring(t.Length / 2)) return t.Substring(0, t.Length / 2);
            return text;
        }

        /// <summary>두 번 읽은 이름표가 같은 글자인지 (반짝임·경계 몇 픽셀 차이는 허용)</summary>
        public static bool SameNames(List<FormationMember> a, List<FormationMember> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var p = a[i].NameProfile; var q = b[i].NameProfile;
                if (p.Length != q.Length) return false;
                int diff = 0, total = 0;
                for (int k = 0; k < p.Length; k++) { diff += Math.Abs(p[k] - q[k]); total += p[k]; }
                if (diff > Math.Max(40, total / 7)) return false;
            }
            return true;
        }

        public void Dispose()
        {
            if (_shot != null) _shot.Dispose();
            _shot = null;
        }
    }
}
