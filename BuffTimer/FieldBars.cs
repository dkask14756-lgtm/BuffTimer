using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 필드 위 적(쫄몹) 머리 위의 작은 빨간 체력바를 찾는다.
    /// 보스는 필드에 체력바가 없고(화면 위쪽 큰 체력바만), 아군은 초록 체력바라서
    /// "조준한 곳 근처에 빨간 체력바가 있으면 쫄몹"으로 보스와 구분한다.
    /// 2560 기준: 높이 약 12~13, 폭 약 140 (체력이 줄면 빨간 부분이 짧아짐). 카드 선택 중 화면이 어두워져도 잡히게 기준을 낮게.
    /// </summary>
    public static class FieldBars
    {
        /// <summary>px: 24비트 BGR 그림, k: 실제 픽셀 / 2560 기준 픽셀. 찾은 체력바(그림 좌표)</summary>
        public static List<Rectangle> Find(byte[] px, int stride, int w, int h, double k)
        {
            var m = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * stride + x * 3;
                    int b = px[i], g = px[i + 1], r = px[i + 2];
                    m[y * w + x] = r >= 70 && r - g >= 45 && r - b >= 40 && g * 100 <= r * 45 && b * 100 <= r * 55;   // 빨강 (주황·분홍 빼고)
                }
            var result = new List<Rectangle>();
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            int minW = (int)Math.Max(4, 15 * k), maxW = (int)Math.Ceiling(165 * k), minH = (int)Math.Max(2, 5 * k), maxH = (int)Math.Ceiling(15 * k);
            for (int s = 0; s < m.Length; s++)
            {
                if (!m[s] || seen[s]) continue;
                int x0 = s % w, x1 = x0, y0 = s / w, y1 = y0, n = 0;
                seen[s] = true; stack.Push(s);
                while (stack.Count > 0)
                {
                    int p = stack.Pop(); n++;
                    int px0 = p % w, py0 = p / w;
                    if (px0 < x0) x0 = px0; if (px0 > x1) x1 = px0;
                    if (py0 < y0) y0 = py0; if (py0 > y1) y1 = py0;
                    if (px0 > 0 && m[p - 1] && !seen[p - 1]) { seen[p - 1] = true; stack.Push(p - 1); }
                    if (px0 < w - 1 && m[p + 1] && !seen[p + 1]) { seen[p + 1] = true; stack.Push(p + 1); }
                    if (py0 > 0 && m[p - w] && !seen[p - w]) { seen[p - w] = true; stack.Push(p - w); }
                    if (py0 < h - 1 && m[p + w] && !seen[p + w]) { seen[p + w] = true; stack.Push(p + w); }
                }
                int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
                if (bh < minH || bh > maxH || bw < minW || bw > maxW || bw < 1.2 * bh) continue;   // 납작한 가로 막대만 (체력이 줄면 짧아짐)
                if (n < 0.8 * bw * bh) continue;                                     // 꽉 찬 사각형
                result.Add(new Rectangle(x0, y0, bw, bh));
            }
            return result;
        }

        /// <summary>실제 화면 사각형을 캡처해서 체력바를 찾는다. 돌려주는 사각형은 실제 화면 좌표</summary>
        public static List<Rectangle> FindOnScreen(Rectangle screen)
        {
            var list = new List<Rectangle>();
            var c = GameWindow.Client;
            screen.Intersect(c);
            if (screen.Width < 10 || screen.Height < 10) return list;
            using (var bmp = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(screen.X, screen.Y, 0, 0, screen.Size, CopyPixelOperation.SourceCopy);
                var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                var px = new byte[data.Stride * bmp.Height];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                int stride = data.Stride;
                bmp.UnlockBits(data);
                foreach (var r in Find(px, stride, bmp.Width, bmp.Height, GameWindow.Scale))
                    list.Add(new Rectangle(r.X + screen.X, r.Y + screen.Y, r.Width, r.Height));
            }
            return list;
        }

        /// <summary>
        /// 화면 좌표 (cx, cy)를 조준했을 때 그 적의 체력바. 체력바는 몸 위쪽에 있으므로 위로 넓게 찾는다. 없으면 null
        /// </summary>
        public static Rectangle? NearTarget(int cx, int cy)
        {
            double s = GameWindow.Scale;
            var area = new Rectangle((int)(cx - 230 * s), (int)(cy - 480 * s), (int)(460 * s), (int)(560 * s));
            // 이펙트 조각이 잠깐 빨간 막대처럼 보일 수 있으므로 0.1초 간격 3번 찍어서 계속 같은 자리에 있는 것만
            var shots = new List<List<Rectangle>>();
            for (int t = 0; t < 3; t++)
            {
                if (t > 0) System.Threading.Thread.Sleep(50);
                shots.Add(FindOnScreen(area));
            }
            var stable = new List<Rectangle>();
            foreach (var r in shots[0])
            {
                bool all = true;
                for (int t = 1; t < shots.Count && all; t++)
                {
                    bool any = false;
                    foreach (var q in shots[t])
                        if (Math.Abs(q.X - r.X) <= 12 * s + 2 && Math.Abs(q.Y - r.Y) <= 12 * s + 2) { any = true; break; }
                    all = any;
                }
                if (all) stable.Add(r);
            }
            Rectangle? best = null; double bestD = double.MaxValue;
            foreach (var r in stable)
            {
                double dx = (r.X + r.Width / 2.0) - cx, dy = (r.Y + r.Height / 2.0) - cy;
                double d = dx * dx + dy * dy * 0.5;
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        /// <summary>전에 찾은 체력바가 아직 그 근처에 있는지 (움직이는 쫄몹도 따라가게 근처에서 가장 가까운 것). 없으면 null</summary>
        public static Rectangle? Follow(Rectangle bar)
        {
            double s = GameWindow.Scale;
            int cx = bar.X + bar.Width / 2, cy = bar.Y + bar.Height / 2;
            var area = new Rectangle((int)(cx - 260 * s), (int)(cy - 140 * s), (int)(520 * s), (int)(280 * s));
            Rectangle? best = null; double bestD = double.MaxValue;
            foreach (var r in FindOnScreen(area))
            {
                double dx = (r.X + r.Width / 2.0) - cx, dy = (r.Y + r.Height / 2.0) - cy;
                double d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }
    }
}
