using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 일시정지 화면(부대 정보)의 학생 아이콘 = 전투 중 머리 위 초상화와 같은 그림.
    /// 일시정지를 한 번 열면 편성 순서대로 아이콘에 이름을 붙여 저장해 두고,
    /// 전투 중 초상화가 누구인지 아이콘과 비교해서 알아낸다.
    /// </summary>
    public static class PauseReader
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        // 2560 기준
        public const int IconW = 190, IconH = 160;
        /// <summary>편성 순서(1~6)별 아이콘 위치: 스트라이커 1·2 / 3·4, 스페셜 5 / 6</summary>
        public static readonly Point[] IconPos = {
            new Point(595, 585), new Point(1077, 585), new Point(595, 797), new Point(1077, 797),
            new Point(1580, 585), new Point(1580, 797) };

        // 빠른 편성 창 아래쪽 부대 줄 (2560 기준, 아이콘 크기 194x163 → 190x160으로 맞춤)
        private static readonly PointF[] QuickPos = {
            new PointF(46.5f, 1118.5f), new PointF(225.5f, 1118.5f), new PointF(404.7f, 1118.5f), new PointF(585.5f, 1118.5f),
            new PointF(772.6f, 1118.5f), new PointF(952.6f, 1118.5f) };
        private const float QuickW = 194f, QuickH = 163.3f;

        /// <summary>
        /// 화면을 한 번 찍어서 일시정지 화면 또는 빠른 편성 창이면 편성 순서(1~6)대로 아이콘(190x160, BGR)을 돌려준다.
        /// source: "pause" / "quick". 둘 다 아니면 null
        /// </summary>
        public static byte[][] Read(out string source)
        {
            source = null;
            // 일시정지 창·빠른 편성 창은 화면 가운데에 뜸 (창이 16:9보다 세로로 길면 남는 공간의 절반만큼 내려감)
            GameWindow.Update();
            using (var bmp = GameWindow.CaptureFrame(0.5))
                return ReadFrom(bmp, out source);
        }

        public static byte[][] ReadFrom(Bitmap bmp)
        {
            string s;
            return ReadFrom(bmp, out s);
        }

        public static byte[][] ReadFrom(Bitmap bmp, out string source)
        {
            source = null;
            int sw = bmp.Width, sh = bmp.Height;
            double k = sw / 2560.0;
            var data = bmp.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var px = new byte[data.Stride * sh];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            int stride = data.Stride;
            bmp.UnlockBits(data);
            LastGrid = new List<GridCard>();
            var r = ReadPause(px, stride, sw, sh, k);
            if (r != null) { source = "pause"; return r; }
            r = ReadQuick(px, stride, sw, sh, k);
            if (r != null) { source = "quick"; return r; }
            return null;
        }

        private static double Area(byte[] px, int stride, double k, int x0, int y0, int x1, int y1, int r, int g, int b, int tol = 18)
        {
            int n = 0, ok = 0;
            for (int y = (int)(y0 * k); y < (int)(y1 * k); y += 2)
                for (int x = (int)(x0 * k); x < (int)(x1 * k); x += 3)
                {
                    int i = y * stride + x * 3;
                    n++;
                    if (Math.Abs(px[i + 2] - r) < tol && Math.Abs(px[i + 1] - g) < tol && Math.Abs(px[i] - b) < tol) ok++;
                }
            return n == 0 ? 0 : (double)ok / n;
        }

        /// <summary>빠른 편성 창: 아래쪽 빨간 줄(스트라이커)·파란 줄(스페셜), 흰 판</summary>
        private static byte[][] ReadQuick(byte[] px, int stride, int sw, int sh, double k)
        {
            // 줄 위아래 끝과 왼쪽은 색이 살짝 번져서 가운데 줄만, 허용 오차 넉넉히
            // 창모드(작은 창을 늘려서 읽음)에서는 얇은 줄 가장자리가 번져서 기준을 조금 낮춤
            if (Area(px, stride, k, 90, 1102, 770, 1107, 181, 52, 56, 30) < 0.7) return null;
            if (Area(px, stride, k, 810, 1101, 1145, 1106, 9, 108, 250, 30) < 0.7) return null;
            if (Area(px, stride, k, 500, 250, 1000, 300, 247, 247, 246) < 0.9) return null;
            var icons = new byte[6][];
            for (int p = 0; p < 6; p++)
            {
                var ic = CutIcon(px, stride, sw, sh, k, QuickPos[p].X, QuickPos[p].Y);
                icons[p] = IsEmptySlot(ic) ? null : ic;   // 빈 자리(EMPTY 회색 칸)는 배우지 않음
            }
            LastGrid = ReadGrid(px, stride, sw, sh, k);
            return icons;
        }

        /// <summary>빠른 편성 창 아이콘 한 칸(2560 기준 194x163)을 190x160으로 잘라 옴</summary>
        private static byte[] CutIcon(byte[] px, int stride, int sw, int sh, double k, double ox, double oy)
        {
            var ic = new byte[IconW * IconH * 3];
            for (int y = 0; y < IconH; y++)
                for (int x = 0; x < IconW; x++)
                {
                    double qx = ox + (x + 0.5) * QuickW / IconW, qy = oy + (y + 0.5) * QuickH / IconH;
                    int sx = Math.Max(0, Math.Min(sw - 1, (int)(qx * k))), sy = Math.Max(0, Math.Min(sh - 1, (int)(qy * k)));
                    int s = sy * stride + sx * 3, d = (y * IconW + x) * 3;
                    ic[d] = px[s]; ic[d + 1] = px[s + 1]; ic[d + 2] = px[s + 2];
                }
            return ic;
        }

        /// <summary>
        /// EMPTY 칸: 가운데가 회색 한 가지 색(채도도 낮고 밝기 차이도 작음).
        /// 히마리처럼 머리·옷이 하얀 학생은 채도가 낮아서(약 14) 채도만 보면 빈 칸으로 잘못 봄 → 밝기 차이(EMPTY 약 12, 히마리 약 24)도 같이 본다
        /// </summary>
        private static bool IsEmptySlot(byte[] ic)
        {
            long sat = 0, sum = 0, sum2 = 0; int n = 0;
            for (int y = 40; y < 130; y += 3)
                for (int x = 40; x < 150; x += 3)
                {
                    int d = (y * IconW + x) * 3;
                    int b = ic[d], g = ic[d + 1], r = ic[d + 2];
                    sat += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)); n++;
                    int l = (r + g + b) / 3; sum += l; sum2 += l * l;
                }
            double mean = sum / (double)n, std = Math.Sqrt(Math.Max(0, sum2 / (double)n - mean * mean));
            return sat / (double)n < 18 && std < 18;
        }

        /// <summary>빠른 편성 창 "내 학생" 목록의 카드 1장: 아이콘 + 이름표(문자 인식용)</summary>
        public class GridCard
        {
            public byte[] Icon;          // 190x160 BGR
            public byte[] NameBgra;      // 흰 바탕에 검은 글자로 바꾸고 3배 확대
            public int NameW, NameH;
            public bool SpecialTab;      // SPECIAL 탭이면 true
            public string Key;           // 같은 카드를 또 읽지 않으려고 쓰는 간단한 그림 요약
        }

        /// <summary>마지막으로 읽은 빠른 편성 창의 학생 목록 (빠른 편성 창이 아니면 빈 목록)</summary>
        public static List<GridCard> LastGrid = new List<GridCard>();

        /// <summary>
        /// "내 학생" 목록: 6열, 열 간격 222.4, 이름표(남색 67,82,102) 높이 약 73, 아이콘은 이름표 위 185 (2560 기준).
        /// 목록 보이는 범위는 세로 482~1035. 아이콘과 이름표가 다 보이는 카드만.
        /// </summary>
        private static List<GridCard> ReadGrid(byte[] px, int stride, int sw, int sh, double k)
        {
            var list = new List<GridCard>();
            // 탭: SPECIAL이 파랗게 켜져 있으면 스페셜 목록
            int blue = 0, tot = 0;
            for (int y = 395; y < 435; y += 2)
                for (int x = 1395; x < 1600; x += 3)
                {
                    int i = (int)(y * k) * stride + (int)(x * k) * 3;
                    tot++;
                    if (px[i + 2] < 80 && px[i] > 200) blue++;   // 진한 파랑 (켜진 SPECIAL 탭)
                }
            bool special = blue > tot * 0.25;
            Func<int, int, bool> navy = (x, y) =>
            {
                int i = (int)(y * k) * stride + (int)(x * k) * 3;
                return Math.Abs(px[i + 2] - 67) < 16 && Math.Abs(px[i + 1] - 82) < 16 && Math.Abs(px[i] - 102) < 16;
            };
            const int ViewTop = 482, ViewBottom = 1035;
            for (int c = 0; c < 6; c++)
            {
                int x0 = (int)Math.Round(1167 + 222.4 * c);
                // 글자가 없는 이름표 양 끝(왼쪽·오른쪽 14픽셀)만 본다. 긴 이름은 가운데가 거의 흰 글자라서
                Func<int, double> rowFrac = y =>
                {
                    int n = 0;
                    for (int x = x0 + 3; x < x0 + 17; x += 2) if (navy(x, y)) n++;
                    for (int x = x0 + 158; x < x0 + 172; x += 2) if (navy(x, y)) n++;
                    return n / 14.0;
                };
                double prev = rowFrac(ViewTop);
                for (int y = ViewTop + 1; y < ViewBottom; y++)
                {
                    double f = rowFrac(y);
                    if (f > 0.6 && prev < 0.3)   // 이름표 윗변 (모서리가 둥글어서 첫 줄은 덜 찰 수 있음)
                    {
                        // 긴 이름은 글자가 이름표 끝까지 와서(창모드에서 번지면 더) 몇 줄 끊길 수 있음 → 20줄 이내 끊김은 이어 붙임
                        int h = 0;
                        while (y + h < ViewBottom + 10)
                        {
                            if (rowFrac(y + h) > 0.6) { h++; continue; }
                            int gap = 1;
                            while (gap <= 20 && y + h + gap < ViewBottom + 10 && rowFrac(y + h + gap) <= 0.6) gap++;
                            if (gap <= 20 && y + h + gap < ViewBottom + 10) { h += gap; continue; }
                            break;
                        }
                        double iy = y - 185.1, ix = 1157.6 + 222.4 * c;
                        if (h >= 65 && h <= 80 && iy >= ViewTop && y + h <= ViewBottom + 5)
                        {
                            var card = new GridCard { Icon = CutIcon(px, stride, sw, sh, k, ix, iy), SpecialTab = special };
                            CutPlate(px, stride, k, x0 + 8, y + 6, 159, 61, card);
                            card.Key = KeyOf(card.Icon);
                            list.Add(card);
                        }
                        y += Math.Max(h, 1);
                        prev = 0;
                        continue;
                    }
                    prev = f;
                }
            }
            return list;
        }

        /// <summary>남색 바탕의 흰 글자 → 흰 바탕의 검은 글자, 3배 확대 (윈도우 문자 인식용)</summary>
        private static void CutPlate(byte[] px, int stride, double k, int bx, int by, int bw, int bh, GridCard card)
        {
            const int S = 3;
            int w = bw * S, h = bh * S;
            var outp = new byte[w * h * 4];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                {
                    int i = (int)((by + y) * k) * stride + (int)((bx + x) * k) * 3;
                    int l = (px[i + 2] * 299 + px[i + 1] * 587 + px[i] * 114) / 1000;
                    byte v = (byte)(l > 130 ? Math.Max(0, Math.Min(120, (255 - l) * 2)) : 255);
                    for (int dy = 0; dy < S; dy++)
                        for (int dx = 0; dx < S; dx++)
                        {
                            int o = ((y * S + dy) * w + x * S + dx) * 4;
                            outp[o] = v; outp[o + 1] = v; outp[o + 2] = v; outp[o + 3] = 255;
                        }
                }
            card.NameBgra = outp; card.NameW = w; card.NameH = h;
        }

        /// <summary>아이콘 가운데를 8x8 밝기로 줄인 요약 (같은 카드인지 빠르게 비교)</summary>
        private static string KeyOf(byte[] ic)
        {
            var sb = new System.Text.StringBuilder();
            for (int gy = 0; gy < 8; gy++)
                for (int gx = 0; gx < 8; gx++)
                {
                    int sum = 0, n = 0;
                    for (int y = 40 + gy * 11; y < 40 + (gy + 1) * 11; y += 2)
                        for (int x = 40 + gx * 14; x < 40 + (gx + 1) * 14; x += 2)
                        {
                            int d = (y * IconW + x) * 3;
                            sum += (ic[d] + ic[d + 1] * 2 + ic[d + 2]) / 4; n++;
                        }
                    sb.Append((char)('a' + sum / n / 16));
                }
            return sb.ToString();
        }

        private static byte[][] ReadPause(byte[] px, int stride, int sw, int sh, double k)
        {
            Func<int, int, int, int, int, int, int, double> area = (x0, y0, x1, y1, r, g, b) => Area(px, stride, k, x0, y0, x1, y1, r, g, b);

            // "부대 정보" 남색 띠, 위쪽 흰 판, 스트라이커 빨간 줄, 스페셜 파란 줄
            if (area(700, 470, 1150, 510, 45, 76, 114) < 0.9) return null;
            if (area(1400, 470, 1950, 510, 45, 76, 114) < 0.9) return null;
            if (area(860, 250, 1100, 320, 240, 242, 244) < 0.9) return null;
            if (area(560, 544, 1500, 552, 208, 80, 51) < 0.8) return null;
            if (area(1545, 544, 2005, 552, 10, 131, 253) < 0.8) return null;

            var icons = new byte[6][];
            for (int p = 0; p < 6; p++)
            {
                var ic = new byte[IconW * IconH * 3];
                for (int y = 0; y < IconH; y++)
                    for (int x = 0; x < IconW; x++)
                    {
                        int sx = Math.Min(sw - 1, (int)((IconPos[p].X + x) * k)), sy = Math.Min(sh - 1, (int)((IconPos[p].Y + y) * k));
                        int s = sy * stride + sx * 3, d = (y * IconW + x) * 3;
                        ic[d] = px[s]; ic[d + 1] = px[s + 1]; ic[d + 2] = px[s + 2];
                    }
                icons[p] = ic;
            }
            return icons;
        }
    }

    public class PortraitBook
    {
        private class Entry
        {
            public RosterEntry Student;
            public byte[] Icon;                 // 190x160 BGR
            public List<double[]> Scaled = new List<double[]>();   // 배율별 (고주파) 그림
            public List<int> SW = new List<int>(), SH = new List<int>();
        }

        // 초상화 얼굴 부분(2560 기준 82x68)이 아이콘의 0.57~0.71배 크기에 해당
        private const int PW = 82, PH = 68;
        private static readonly double[] Scales = { 0.57, 0.59, 0.61, 0.63, 0.65, 0.67, 0.69, 0.71 };
        public const double Accept = 0.33, Margin = 0.12;   // 녹화 2판: 같은 학생 0.43 이상, 다른 학생 0.23 이하

        private readonly object _lock = new object();
        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
        private readonly List<Tuple<double[], int, double>> _cache = new List<Tuple<double[], int, double>>();

        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuffTimer", "portraits"); }
        }

        public int Count { get { lock (_lock) return _entries.Count; } }

        public bool Knows(int id) { lock (_lock) return _entries.ContainsKey(id); }

        /// <summary>저장해 둔 아이콘 불러오기 (파일 이름: 학생ID_이름.png)</summary>
        /// <summary>배포용: exe 옆 portraits 폴더 (있으면 먼저 읽고, 내 PC에서 배운 것으로 덮어씀)</summary>
        public static string BundledFolder
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portraits"); }
        }

        public void LoadAll(List<RosterEntry> roster)
        {
            LoadFolder(BundledFolder, roster);
            LoadFolder(Folder, roster);
        }

        private void LoadFolder(string folder, List<RosterEntry> roster)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.GetFiles(folder, "*.png"))
            {
                int id;
                var name = Path.GetFileNameWithoutExtension(f);
                int us = name.IndexOf('_');
                if (!int.TryParse(us > 0 ? name.Substring(0, us) : name, out id)) continue;
                var st = roster.FirstOrDefault(r => r.Id == id);
                if (st == null) continue;
                try
                {
                    using (var bmp = new Bitmap(f))
                    {
                        if (bmp.Width != PauseReader.IconW || bmp.Height != PauseReader.IconH) continue;
                        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                        var ic = new byte[PauseReader.IconW * PauseReader.IconH * 3];
                        for (int y = 0; y < PauseReader.IconH; y++)
                            Marshal.Copy(data.Scan0 + y * data.Stride, ic, y * PauseReader.IconW * 3, PauseReader.IconW * 3);
                        bmp.UnlockBits(data);
                        Add(st, ic, false);
                    }
                }
                catch (Exception) { }
            }
        }

        /// <summary>아이콘에 학생 이름을 붙여 기억 (같은 학생은 새 그림으로 교체)</summary>
        public void Add(RosterEntry st, byte[] icon, bool save)
        {
            var e = new Entry { Student = st, Icon = icon };
            var gray = new double[PauseReader.IconW * PauseReader.IconH];
            for (int i = 0; i < gray.Length; i++)
                gray[i] = icon[i * 3 + 2] * 0.299 + icon[i * 3 + 1] * 0.587 + icon[i * 3] * 0.114;
            foreach (var sc in Scales)
            {
                int w = (int)Math.Round(PauseReader.IconW * sc), h = (int)Math.Round(PauseReader.IconH * sc);
                var z = Img.Resize(gray, PauseReader.IconW, PauseReader.IconH, w, h);
                e.Scaled.Add(Img.HighPass(z, w, h, 3.0)); e.SW.Add(w); e.SH.Add(h);
            }
            lock (_lock)
            {
                _entries[st.Id] = e;
                _cache.RemoveAll(c => c.Item2 == st.Id);
            }
            if (save)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    foreach (var old in Directory.GetFiles(Folder, st.Id + "_*.png")) File.Delete(old);
                    using (var bmp = new Bitmap(PauseReader.IconW, PauseReader.IconH, PixelFormat.Format24bppRgb))
                    {
                        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                        for (int y = 0; y < PauseReader.IconH; y++)
                            Marshal.Copy(icon, y * PauseReader.IconW * 3, data.Scan0 + y * data.Stride, PauseReader.IconW * 3);
                        bmp.UnlockBits(data);
                        string safe = new string(st.Name.Where(ch => Array.IndexOf(Path.GetInvalidFileNameChars(), ch) < 0).ToArray());
                        bmp.Save(Path.Combine(Folder, st.Id + "_" + safe + ".png"), ImageFormat.Png);
                    }
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// 초상화가 누구인지. candidates가 있으면 그 학생들 중에서만 찾는다(지금 편성).
        /// 확실하지 않으면 hit.Student는 null. 다른 스레드에서 불러도 된다.
        /// </summary>
        public void Identify(PortraitHit hit, ICollection<int> candidates)
        {
            // 이미 알아본 초상화와 같은 그림이면 바로
            lock (_lock)
            {
                foreach (var c in _cache)
                    if ((candidates == null || candidates.Contains(c.Item2)) && PortraitDetector.Similarity(c.Item1, hit.Feature) > 0.75)
                    {
                        hit.Student = _entries.ContainsKey(c.Item2) ? _entries[c.Item2].Student : null;
                        hit.IdentifyScore = c.Item3;
                        if (hit.Student != null) return;
                    }
            }
            List<Entry> list;
            lock (_lock) list = _entries.Values.Where(e => candidates == null || candidates.Contains(e.Student.Id)).ToList();
            if (list.Count == 0) return;

            // 초상화 얼굴 부분을 2560 기준 크기(82x68)로
            double sx = hit.W / 112.0, sy = hit.H / 107.0;
            int xa = (int)(16 * sx), ya = (int)(12 * sy);
            int cw = Math.Min((int)(PW * sx), hit.W - xa), ch = Math.Min((int)(PH * sy), hit.H - ya);
            var g = new double[cw * ch];
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++)
                {
                    int d = ((ya + y) * hit.W + xa + x) * 3;
                    g[y * cw + x] = hit.Bgr[d + 2] * 0.299 + hit.Bgr[d + 1] * 0.587 + hit.Bgr[d] * 0.114;
                }
            var p = Img.HighPass(Img.Resize(g, cw, ch, PW, PH), PW, PH, 3.0);
            Img.Normalize(p);

            double best = -1, second = -1; Entry bestE = null;
            foreach (var e in list)
            {
                double s = BestScore(e, p);
                if (s > best) { second = best; best = s; bestE = e; }
                else if (s > second) second = s;
            }
            hit.IdentifyScore = best;
            if (bestE != null && best >= Accept && best - Math.Max(0, second) >= Margin)
            {
                hit.Student = bestE.Student;
                lock (_lock) _cache.Add(Tuple.Create(hit.Feature, bestE.Student.Id, best));
            }
        }

        private static double BestScore(Entry e, double[] p)
        {
            double best = -1;
            for (int k = 0; k < e.Scaled.Count; k++)
            {
                var z = e.Scaled[k]; int w = e.SW[k], h = e.SH[k];
                for (int dy = 0; dy + PH <= h; dy += 2)
                    for (int dx = 0; dx + PW <= w; dx += 2)
                    {
                        double s = Img.WindowCorr(z, w, dx, dy, p, PW, PH);
                        if (s > best) best = s;
                    }
            }
            return best;
        }
    }

    /// <summary>작은 흑백 그림 도구</summary>
    public static class Img
    {
        public static double[] Resize(double[] src, int sw, int sh, int dw, int dh)
        {
            var dst = new double[dw * dh];
            for (int y = 0; y < dh; y++)
            {
                double fy = (y + 0.5) * sh / dh - 0.5; int y0 = (int)Math.Floor(fy); double ty = fy - y0;
                int ya = Math.Max(0, Math.Min(sh - 1, y0)), yb = Math.Max(0, Math.Min(sh - 1, y0 + 1));
                for (int x = 0; x < dw; x++)
                {
                    double fx = (x + 0.5) * sw / dw - 0.5; int x0 = (int)Math.Floor(fx); double tx = fx - x0;
                    int xa = Math.Max(0, Math.Min(sw - 1, x0)), xb = Math.Max(0, Math.Min(sw - 1, x0 + 1));
                    dst[y * dw + x] = (src[ya * sw + xa] * (1 - tx) + src[ya * sw + xb] * tx) * (1 - ty) + (src[yb * sw + xa] * (1 - tx) + src[yb * sw + xb] * tx) * ty;
                }
            }
            return dst;
        }

        public static double[] HighPass(double[] src, int w, int h, double sigma)
        {
            int r = (int)Math.Ceiling(sigma * 3);
            var ker = new double[2 * r + 1]; double sum = 0;
            for (int i = -r; i <= r; i++) { ker[i + r] = Math.Exp(-i * i / (2 * sigma * sigma)); sum += ker[i + r]; }
            for (int i = 0; i < ker.Length; i++) ker[i] /= sum;
            var tmp = new double[w * h]; var dst = new double[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double s = 0;
                    for (int i = -r; i <= r; i++) { int xx = Math.Min(w - 1, Math.Max(0, x + i)); s += src[y * w + xx] * ker[i + r]; }
                    tmp[y * w + x] = s;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double s = 0;
                    for (int i = -r; i <= r; i++) { int yy = Math.Min(h - 1, Math.Max(0, y + i)); s += tmp[yy * w + x] * ker[i + r]; }
                    dst[y * w + x] = src[y * w + x] - s;
                }
            return dst;
        }

        public static void Normalize(double[] v)
        {
            double m = 0; foreach (var x in v) m += x; m /= v.Length;
            double n = 0; for (int i = 0; i < v.Length; i++) { v[i] -= m; n += v[i] * v[i]; }
            n = Math.Sqrt(n) + 1e-9; for (int i = 0; i < v.Length; i++) v[i] /= n;
        }

        /// <summary>큰 그림 z의 (dx,dy) 창과 정규화된 p의 상관계수</summary>
        public static double WindowCorr(double[] z, int zw, int dx, int dy, double[] p, int pw, int ph)
        {
            double s = 0, s2 = 0, dot = 0; int n = pw * ph;
            for (int y = 0; y < ph; y++)
            {
                int zi = (dy + y) * zw + dx, pi = y * pw;
                for (int x = 0; x < pw; x++)
                {
                    double v = z[zi + x];
                    s += v; s2 += v * v; dot += v * p[pi + x];
                }
            }
            double var = s2 - s * s / n;
            if (var <= 1e-9) return 0;
            return dot / Math.Sqrt(var);   // p는 평균 0, 크기 1
        }
    }
}
