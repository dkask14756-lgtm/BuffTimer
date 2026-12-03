using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 출격 화면 이름표 그림 기억장.
    /// 이름표는 늘 같은 글꼴·같은 크기로 그려지므로, 한 번 누구인지 알게 된 이름표(문자 인식 성공 또는 사용자가 칸에서 직접 고름)는
    /// 그림을 저장해 두고 다음부터는 문자 인식 없이 그림 비교로 바로 알아본다.
    /// </summary>
    public class PlateBook
    {
        private const int W = 120, H = 28;
        private readonly List<Tuple<int, double[]>> _plates = new List<Tuple<int, double[]>>();
        private readonly object _lock = new object();

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuffTimer", "plates2"); }
        }
        public static string BundledFolder
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plates2"); }
        }

        /// <summary>이름표 글자 부분만 잘라 120x28로 맞추고 정규화. 글자가 없으면 null</summary>
        public static double[] Normalize(byte[] gray, int gw, int gh)
        {
            if (gray == null) return null;
            int x0 = gw, x1 = -1, y0 = gh, y1 = -1;
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                    if (gray[y * gw + x] < 150)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 - x0 < 8 || y1 - y0 < 8) return null;
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
            var v = new double[W * H];
            for (int ty = 0; ty < H; ty++)
                for (int tx = 0; tx < W; tx++)
                {
                    // 글자 높이를 28로 맞추고, 폭은 비율 유지(왼쪽 정렬). 넘치면 자름
                    double sx = x0 + tx * (double)bh / H, sy = y0 + ty * (double)bh / H;
                    int ix = (int)sx, iy = (int)sy;
                    double val = 255;
                    if (ix <= x1 && iy <= y1 && ix < gw && iy < gh) val = gray[iy * gw + ix];
                    v[ty * W + tx] = 255 - val;
                }
            double m = 0; foreach (var a in v) m += a; m /= v.Length;
            double n = 0; for (int i = 0; i < v.Length; i++) { v[i] -= m; n += v[i] * v[i]; }
            n = Math.Sqrt(n); if (n < 1e-6) return null;
            for (int i = 0; i < v.Length; i++) v[i] /= n;
            return v;
        }

        /// <summary>가장 비슷한 이름표의 학생 ID (0.9 이상일 때만), 없으면 0</summary>
        public int Find(double[] v, out double score)
        {
            score = 0; int best = 0;
            if (v == null) return 0;
            lock (_lock)
                foreach (var p in _plates)
                {
                    double s = 0; for (int i = 0; i < v.Length; i++) s += v[i] * p.Item2[i];
                    if (s > score) { score = s; best = p.Item1; }
                }
            return score >= 0.97 ? best : 0;   // 같은 학생 0.99~1.00, 비슷한 다른 이름(레이/케이) 0.91
        }

        public void Add(int id, double[] v, bool save)
        {
            if (v == null || id <= 0) return;
            lock (_lock)
            {
                foreach (var p in _plates)
                {
                    double s = 0; for (int i = 0; i < v.Length; i++) s += v[i] * p.Item2[i];
                    if (s > 0.97 && p.Item1 == id) return;   // 이미 같은 그림
                }
                _plates.RemoveAll(p => p.Item1 == id);    // 학생마다 한 장 (최신으로)
                _plates.Add(Tuple.Create(id, v));
            }
            if (!save) return;
            try
            {
                Directory.CreateDirectory(Folder);
                var lines = new string[v.Length];
                for (int i = 0; i < v.Length; i++) lines[i] = v[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(Folder, id + ".txt"), string.Join(",", lines));
            }
            catch (Exception) { }
        }

        public void LoadAll()
        {
            foreach (var folder in new[] { BundledFolder, Folder })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var f in Directory.GetFiles(folder, "*.txt"))
                {
                    int id;
                    if (!int.TryParse(Path.GetFileNameWithoutExtension(f), out id)) continue;
                    try
                    {
                        var parts = File.ReadAllText(f).Split(',');
                        if (parts.Length != W * H) continue;
                        var v = new double[W * H];
                        for (int i = 0; i < v.Length; i++) v[i] = double.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
                        Add(id, v, false);
                    }
                    catch (Exception) { }
                }
            }
        }
    }
}
