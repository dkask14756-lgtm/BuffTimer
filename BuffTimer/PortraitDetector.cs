using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>머리 위에 뜬 대상 초상화 1개</summary>
    public class PortraitHit
    {
        public int X, Y, W, H;          // 화면 좌표(실제 픽셀)
        public byte[] Bgr;              // 초상화 그림 (W x H, 3바이트)
        public double[] Feature;        // 같은 학생인지 비교용 (32x32 고주파)
        public RosterEntry Student;     // 누구인지 (일시정지 화면 아이콘과 비교해서). 모르면 null
        public double IdentifyScore;
    }

    /// <summary>
    /// EX 카드를 고르는 동안 머리 위에 뜨는 하얀 테두리 초상화(말풍선 모양)를 찾는다.
    /// 2560 기준으로 약 112x107, 테두리는 하얗고 안쪽은 얼굴 그림.
    /// 겹친 초상화(범위형 EX)도 찾도록 조건을 넓혔다. 녹화 2판에서 잘못 찾은 것은 전부 사용 직후 화면 왼쪽 끝 연출이라 그 자리는 뺀다.
    /// </summary>
    public static class PortraitDetector
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        // 찾는 범위 (2560 기준 세로). 위쪽 보스 체력바, 아래쪽 카드 영역은 뺀다.
        public const int Y0 = 140, Y1 = 1300;

        public static List<PortraitHit> Capture()
        {
            // 전투 화면은 창 비율이 16:9보다 세로로 길면 위아래로 넓어진다 → 찾는 범위 아래쪽과 카드 영역도 그만큼 내려감
            double extra = GameWindow.ExtraY;
            double k;
            int y0c = Y0, y1c = (int)(Y1 + extra);
            using (var bmp = GameWindow.CaptureCanvasRows(y0c, y1c, out k))
            {
                int sw = bmp.Width, h = bmp.Height;
                if (sw <= 0 || h <= 0) return new List<PortraitHit>();
                var data = bmp.LockBits(new Rectangle(0, 0, sw, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                var px = new byte[data.Stride * h];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                int stride = data.Stride;
                bmp.UnlockBits(data);
                var list = Find(px, stride, sw, h, k, extra);
                int y0 = (int)Math.Floor(y0c * k);
                foreach (var p in list) p.Y += y0;
                return list;
            }
        }

        /// <summary>
        /// px: 24비트 BGR 그림 (화면의 Y0~Y1 부분), k: 화면 가로 / 2560.
        /// 돌려주는 Y는 이 그림 안의 좌표.
        /// </summary>
        public static List<PortraitHit> Find(byte[] px, int stride, int w, int h, double k, double extraY = 0)
        {
            var result = new List<PortraitHit>();
            int st = k >= 0.95 ? 2 : 1;        // 2560이면 절반 크기로 훑어서 빠르게
            double u = k / st;                  // 2560 기준 1픽셀 → 훑는 그림의 픽셀
            int W = w / st, H = h / st;

            // 1) 하얀 픽셀
            var m = new bool[W * H];
            int cutY = (int)((1180 + extraY - Y0) * k / st), cutX = (int)(1500 * k / st);
            for (int y = 0; y < H; y++)
            {
                int row = y * st * stride;
                for (int x = 0; x < W; x++)
                {
                    if (y >= cutY && x >= cutX) continue;   // 오른쪽 아래 카드·버튼 영역
                    int i = row + x * st * 3;
                    int b = px[i], g = px[i + 1], r = px[i + 2];
                    int mn = Math.Min(r, Math.Min(g, b)), mx = Math.Max(r, Math.Max(g, b));
                    m[y * W + x] = mn > 205 && mx - mn < 40;
                }
            }

            // 2) 이어진 덩어리 (4방향)
            var lab = new int[W * H];
            var parent = new List<int> { 0 };
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    if (!m[i]) continue;
                    int best = 0;
                    int[] nb = { x > 0 ? lab[i - 1] : 0, y > 0 ? lab[i - W] : 0 };   // 4방향
                    foreach (int n in nb)
                    {
                        if (n == 0) continue;
                        int rn = Root(parent, n);
                        if (best == 0) best = rn;
                        else if (rn != best) { int a = Math.Min(rn, best), c = Math.Max(rn, best); parent[c] = a; best = a; }
                    }
                    if (best == 0) { best = parent.Count; parent.Add(best); }
                    lab[i] = best;
                }
            int nl = parent.Count;
            var minX = new int[nl]; var minY = new int[nl]; var maxX = new int[nl]; var maxY = new int[nl];
            for (int l = 0; l < nl; l++) { minX[l] = minY[l] = int.MaxValue; maxX[l] = maxY[l] = -1; }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int l = lab[y * W + x];
                    if (l == 0) continue;
                    l = Root(parent, l); lab[y * W + x] = l;
                    if (x < minX[l]) minX[l] = x; if (x > maxX[l]) maxX[l] = x;
                    if (y < minY[l]) minY[l] = y; if (y > maxY[l]) maxY[l] = y;
                }

            // 3) 크기와 모양(네 변이 하얗고 가운데는 비어 있음)
            for (int l = 1; l < nl; l++)
            {
                if (maxX[l] < 0 || Root(parent, l) != l) continue;
                int bw = maxX[l] - minX[l] + 1, bh = maxY[l] - minY[l] + 1;
                // 크기는 보스·맵마다 카메라 거리에 따라 달라짐 (보통 112x107, 멀리 보는 맵은 약 94x92까지 작아짐)
                if (bw < 72 * u || bw > 125 * u || bh < 78 * u || bh > 115 * u) continue;
                // 보통 크기(높이 95 이상)는 예전 기준 그대로, 작은 것만 크기 배율에 맞춰 기준을 줄인다
                double q = bh >= 95 * u ? 1.0 : Math.Max(0.75, bh / (107.0 * u));
                double v = u * q;
                if (q < 1.0 && (bw > 125 * v || bw < 85 * v)) continue;   // 작은 것은 높이에 비해 폭이 맞아야 함
                if (q >= 1.0 && bw < 90 * u) continue;
                int x0 = minX[l], y0 = minY[l];
                if (x0 * st < 220 * k) continue;   // 왼쪽 끝은 스페셜 학생 EX 연출이 지나가는 자리
                Func<int, int, bool> C = (xx, yy) => lab[(y0 + yy) * W + x0 + xx] == l;
                int mg = (int)Math.Round(15 * v), bb = (int)Math.Round(18 * v);
                double top = ColAny(C, mg, bw - mg, 0, Math.Max(1, (int)(10 * v)));
                double bot = ColAny(C, mg, bw - mg, bh - (int)(35 * v), bh - (int)(12 * v));
                double left = RowAny(C, mg, bh - (int)(35 * v), 0, bb);
                double right = RowAny(C, mg, bh - (int)(35 * v), bw - bb, bw);
                double inner = Fill(C, (int)(25 * v), bw - (int)(25 * v), (int)(25 * v), bh - (int)(40 * v));
                double tail = ColAny(C, 0, bw, bh - (int)(12 * v), bh);   // 아래 말풍선 꼬리는 좁다
                // 초상화끼리 겹치면 뒤쪽 것은 오른쪽이 가려지고(폭이 줄어듦), 머리색이 밝으면 안쪽이 하얗게 잡힌다
                bool ok = top > 0.8 && left > 0.8 && bot > 0.6 && (right > 0.5 || bw < 105 * v) && inner < 0.9 && tail < 0.6;
                if (!ok) continue;

                var hit = new PortraitHit { X = x0 * st, Y = y0 * st, W = bw * st, H = bh * st };
                hit.Bgr = new byte[hit.W * hit.H * 3];
                for (int yy = 0; yy < hit.H && hit.Y + yy < h; yy++)
                    for (int xx = 0; xx < hit.W && hit.X + xx < w; xx++)
                    {
                        int s = (hit.Y + yy) * stride + (hit.X + xx) * 3, d = (yy * hit.W + xx) * 3;
                        hit.Bgr[d] = px[s]; hit.Bgr[d + 1] = px[s + 1]; hit.Bgr[d + 2] = px[s + 2];
                    }
                hit.Feature = MakeFeature(hit);
                result.Add(hit);
            }
            result.Sort((a, b) => a.X.CompareTo(b.X));
            return result;
        }

        private static int Root(List<int> p, int x)
        {
            while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; }
            return x;
        }

        private static double ColAny(Func<int, int, bool> c, int xa, int xb, int ya, int yb)
        {
            if (xb <= xa || yb <= ya) return 0;
            int n = 0;
            for (int x = xa; x < xb; x++)
                for (int y = ya; y < yb; y++) if (c(x, y)) { n++; break; }
            return (double)n / (xb - xa);
        }

        private static double RowAny(Func<int, int, bool> c, int ya, int yb, int xa, int xb)
        {
            if (xb <= xa || yb <= ya) return 0;
            int n = 0;
            for (int y = ya; y < yb; y++)
                for (int x = xa; x < xb; x++) if (c(x, y)) { n++; break; }
            return (double)n / (yb - ya);
        }

        private static double Fill(Func<int, int, bool> c, int xa, int xb, int ya, int yb)
        {
            if (xb <= xa || yb <= ya) return 1;
            int n = 0;
            for (int y = ya; y < yb; y++) for (int x = xa; x < xb; x++) if (c(x, y)) n++;
            return (double)n / ((xb - xa) * (yb - ya));
        }

        /// <summary>얼굴 부분(테두리 안쪽)을 32x32로 줄이고 흐린 그림을 빼서 정규화. 같은 학생 0.9 이상, 다른 학생 0.3 이하.</summary>
        public static double[] MakeFeature(PortraitHit p)
        {
            double sx = p.W / 112.0, sy = p.H / 107.0;
            int xa = (int)(16 * sx), xb = p.W - (int)(14 * sx), ya = (int)(12 * sy), yb = (int)(80 * sy);
            const int N = 32;
            var g = new double[N * N];
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int x1 = xa + (xb - xa) * i / N, x2 = Math.Max(x1 + 1, xa + (xb - xa) * (i + 1) / N);
                    int y1 = ya + (yb - ya) * j / N, y2 = Math.Max(y1 + 1, ya + (yb - ya) * (j + 1) / N);
                    double s = 0; int n = 0;
                    for (int y = y1; y < y2; y++)
                        for (int x = x1; x < x2; x++)
                        {
                            int d = (y * p.W + x) * 3;
                            s += p.Bgr[d + 2] * 0.299 + p.Bgr[d + 1] * 0.587 + p.Bgr[d] * 0.114; n++;
                        }
                    g[j * N + i] = s / n;
                }
            var blur = Gauss(g, N, 4.0);
            double mean = 0;
            for (int i = 0; i < g.Length; i++) { g[i] -= blur[i]; mean += g[i]; }
            mean /= g.Length;
            double norm = 0;
            for (int i = 0; i < g.Length; i++) { g[i] -= mean; norm += g[i] * g[i]; }
            norm = Math.Sqrt(norm) + 1e-9;
            for (int i = 0; i < g.Length; i++) g[i] /= norm;
            return g;
        }

        public static double Similarity(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        private static double[] Gauss(double[] src, int n, double sigma)
        {
            int r = (int)Math.Ceiling(sigma * 3);
            var ker = new double[2 * r + 1]; double sum = 0;
            for (int i = -r; i <= r; i++) { ker[i + r] = Math.Exp(-i * i / (2 * sigma * sigma)); sum += ker[i + r]; }
            for (int i = 0; i < ker.Length; i++) ker[i] /= sum;
            var tmp = new double[n * n]; var dst = new double[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double s = 0;
                    for (int i = -r; i <= r; i++) { int xx = Math.Min(n - 1, Math.Max(0, x + i)); s += src[y * n + xx] * ker[i + r]; }
                    tmp[y * n + x] = s;
                }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double s = 0;
                    for (int i = -r; i <= r; i++) { int yy = Math.Min(n - 1, Math.Max(0, y + i)); s += tmp[yy * n + x] * ker[i + r]; }
                    dst[y * n + x] = s;
                }
            return dst;
        }
    }
}
