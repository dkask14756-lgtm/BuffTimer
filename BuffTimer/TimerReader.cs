using System;
using System.Collections.Generic;

namespace BuffTimer
{
    /// <summary>
    /// 화면 오른쪽 위 보스 타이머(mm:ss.fff)를 읽는다.
    /// 영상(클로드1~4)에서 뽑은 숫자 모양과 비교하는 방식. 해상도와 상관없이 화면 비율로 위치를 잡는다.
    /// </summary>
    public static class TimerReader
    {
        // 1920x1080 기준 타이머 글자 영역을 화면 비율로 나타낸 값
        public const double BoxLeft = 1654.0 / 1920, BoxTop = 39.0 / 1080, BoxRight = 1806.0 / 1920, BoxBottom = 67.0 / 1080;

        private const int TW = 12, TH = 18;

        // 숫자 0~9 모양 (12x18, 각 칸 0~9 농도)
        private static readonly string[] TemplateText =
        {
            "000014487430000279999983001799888997006996306999018982002899039950001899169920001898289710003897299500003994599300006993798200017982898100018961998100049950998100279820999503699500799888997100489999962000035896410000", // 0
            "000048999994000069999995000034589995000000169994000000169991000000179961000000399940000000599820000000699710000001899510000003998400000004998200000007997100000038996100000158995100344689998644899999999999999999999997", // 1
            "000022367320000299999982000599999996000587116999000000003999000000003997000000007994000000029971000000179930000000799500000027996000000199970000001799710000007998200000059993000000599995333300999999999800999999999400", // 2
            "000133487320000599999984001788888997000451005899000000001798000000002897000000138982000255799930000599999600000477899800000000389930000000059940000000059930000000289800150002799500788888996100999999961000337984310000", // 3
            "000000001899000000006998000000049998000000389996000002899994000017999992000069968982000499628982002898129950018982039940179940069930499965589951899999999982899999999982255555899720000000599200000000798200000000896000", // 4
            "000199999999000399999998000599743333000798100000002898000000003996000000004997620000006999988300005999999810001444699950000000179950000000049950000000069930000000289810161113899500788889996100999999961000338984310000", // 5
            "000002349633000058999998000599988886003998500041007984000000029970000000059973333100179999999710179999999961399861169971599500019971699300019971798200049950998200179920899602799700599988998200389999973000023796320000", // 6
            "028999999999059999999999024444459995000000018992000000039950000000299720000000699300000003897100000007994000000039950000000289700000000599300000003897100000018973000000049950000000289710000000699400000000996100000000", // 7
            "000014599641000279999995002898777899004996002799008971000799009970002897008995138982004999899930001799999400015999999500159975699920289610059940897100019960997000039940997100489900998777899400599999995000145897530000", // 8
            "000022497210000399999971002899999993009987007996039960003997069920003994069900003993069900006993069977779971049999999960006999999950001222279910000000499700000003897200000178996000499999970000999999410000489622000000", // 9
        };

        private static readonly double[][] Templates = BuildTemplates();

        private static double[][] BuildTemplates()
        {
            var t = new double[10][];
            for (int d = 0; d < 10; d++)
            {
                t[d] = new double[TW * TH];
                for (int i = 0; i < TW * TH; i++) t[d][i] = (TemplateText[d][i] - '0') / 9.0;
            }
            return t;
        }

        public static void GetBox(int screenWidth, int screenHeight, out int x, out int y, out int w, out int h)
        {
            x = (int)Math.Round(BoxLeft * screenWidth);
            y = (int)Math.Round(BoxTop * screenHeight);
            w = (int)Math.Round(BoxRight * screenWidth) - x;
            h = (int)Math.Round(BoxBottom * screenHeight) - y;
        }

        /// <summary>밝기 배열(0~255, w*h)을 읽어 남은 초를 돌려준다. 못 읽으면 null.</summary>
        public static double? Read(byte[] lum, int w, int h)
        {
            int t0 = Math.Max(Otsu(lum), 60);
            // 창모드(작은 화면을 키워서 읽음)에서는 글자가 번져서 붙으므로, 못 읽으면 기준을 높여 한 번 더
            var v = ReadAt(lum, w, h, t0);
            if (v == null && t0 + 35 < 240) v = ReadAt(lum, w, h, t0 + 35);
            if (v == null && t0 + 70 < 240) v = ReadAt(lum, w, h, t0 + 70);
            return v;
        }

        private static double? ReadAt(byte[] lum, int w, int h, int t)
        {
            var bin = new bool[w * h];
            for (int i = 0; i < bin.Length; i++) bin[i] = lum[i] > t;

            var label = new int[w * h];
            var comps = Components(bin, label, w, h);

            var digits = new List<Comp>();
            foreach (var c in comps)
                // 상자 왼쪽/오른쪽 끝에 닿은 덩어리는 글자가 아님 (비나 스테이지처럼 타이머 옆 배경이 밝으면 잡힘)
                if (c.N >= 3 && (c.Y1 - c.Y0 + 1) >= h * 0.5 && c.X0 > 0 && c.X1 < w - 1) digits.Add(c);
            digits.Sort((a, b) => a.X0.CompareTo(b.X0));

            var glyphs = new List<double[]>();
            foreach (var c in digits)
            {
                int cw = c.X1 - c.X0 + 1, ch = c.Y1 - c.Y0 + 1;
                var mask = new bool[cw * ch];
                for (int yy = 0; yy < ch; yy++)
                    for (int xx = 0; xx < cw; xx++)
                        mask[yy * cw + xx] = label[(c.Y0 + yy) * w + c.X0 + xx] == c.Id;

                // 이탤릭 글자 두 개가 붙어 하나로 잡힌 경우 나눈다
                double unit = ch * 0.72;
                int k = Math.Max(1, (int)Math.Round(cw / unit));
                var cuts = new List<int> { 0 };
                for (int j = 1; j < k; j++)
                {
                    int center = (int)(cw * (double)j / k);
                    int lo = Math.Max(1, center - 3), hi = Math.Min(cw - 1, center + 4);
                    int best = lo, bestSum = int.MaxValue;
                    for (int xx = lo; xx < hi; xx++)
                    {
                        int s = 0;
                        for (int yy = 0; yy < ch; yy++) if (mask[yy * cw + xx]) s++;
                        if (s < bestSum) { bestSum = s; best = xx; }
                    }
                    cuts.Add(best);
                }
                cuts.Add(cw);

                for (int j = 0; j < k; j++)
                {
                    var g = Normalize(mask, cw, ch, cuts[j], cuts[j + 1]);
                    if (g != null) glyphs.Add(g);
                }
            }

            if (glyphs.Count != 7) return null;

            var digitsRead = new int[7];
            for (int i = 0; i < 7; i++) digitsRead[i] = Classify(glyphs[i]);

            int minutes = digitsRead[0] * 10 + digitsRead[1];
            int seconds = digitsRead[2] * 10 + digitsRead[3];
            int millis = digitsRead[4] * 100 + digitsRead[5] * 10 + digitsRead[6];
            if (seconds > 59) return null;
            return minutes * 60 + seconds + millis / 1000.0;
        }

        private class Comp { public int Id, X0, X1, Y0, Y1, N; }

        private static List<Comp> Components(bool[] bin, int[] label, int w, int h)
        {
            var list = new List<Comp>();
            var stack = new Stack<int>();
            int next = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = y * w + x;
                    if (!bin[p] || label[p] != 0) continue;
                    var c = new Comp { Id = ++next, X0 = x, X1 = x, Y0 = y, Y1 = y };
                    label[p] = c.Id;
                    stack.Push(p);
                    while (stack.Count > 0)
                    {
                        int q = stack.Pop();
                        int qy = q / w, qx = q % w;
                        c.N++;
                        if (qx < c.X0) c.X0 = qx; if (qx > c.X1) c.X1 = qx;
                        if (qy < c.Y0) c.Y0 = qy; if (qy > c.Y1) c.Y1 = qy;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int ny = qy + dy, nx = qx + dx;
                                if (ny < 0 || ny >= h || nx < 0 || nx >= w) continue;
                                int np = ny * w + nx;
                                if (bin[np] && label[np] == 0) { label[np] = c.Id; stack.Push(np); }
                            }
                    }
                    list.Add(c);
                }
            return list;
        }

        /// <summary>글자 조각을 잘라 여백을 없애고 12x18로 면적 평균 축소</summary>
        private static double[] Normalize(bool[] mask, int cw, int ch, int xFrom, int xTo)
        {
            int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue, y1 = -1;
            for (int yy = 0; yy < ch; yy++)
                for (int xx = xFrom; xx < xTo; xx++)
                    if (mask[yy * cw + xx])
                    {
                        if (xx < x0) x0 = xx; if (xx > x1) x1 = xx;
                        if (yy < y0) y0 = yy; if (yy > y1) y1 = yy;
                    }
            if (x1 < 0) return null;
            int pw = x1 - x0 + 1, ph = y1 - y0 + 1;
            var outp = new double[TW * TH];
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
                            if (fx > 0 && mask[(y0 + yy) * cw + x0 + xx]) acc += fx * fy;
                        }
                    }
                    outp[ty * TW + tx] = acc / (sx * sy);
                }
            }
            return outp;
        }

        private static int Classify(double[] g)
        {
            int best = 0; double bestDiff = double.MaxValue;
            for (int d = 0; d < 10; d++)
            {
                double s = 0;
                for (int i = 0; i < g.Length; i++) s += Math.Abs(g[i] - Templates[d][i]);
                if (s < bestDiff) { bestDiff = s; best = d; }
            }
            return best;
        }

        private static int Otsu(byte[] lum)
        {
            var hist = new double[256];
            foreach (var v in lum) hist[v]++;
            double total = lum.Length, mt = 0;
            for (int i = 0; i < 256; i++) mt += i * hist[i] / total;
            double w = 0, m = 0, best = -1; int bestT = 0;
            for (int i = 0; i < 256; i++)
            {
                w += hist[i] / total; m += i * hist[i] / total;
                double s = (mt * w - m) * (mt * w - m) / (w * (1 - w) + 1e-9);
                if (s > best) { best = s; bestT = i; }
            }
            return bestT;
        }
    }
}
