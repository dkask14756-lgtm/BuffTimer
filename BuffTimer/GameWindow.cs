using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 게임 화면 위치 찾기 + 2560x1440 기준 좌표를 실제 화면 좌표로 바꿔서 캡처.
    ///
    /// 전체화면: 모니터 전체 = 게임 화면.
    /// 창모드: "Blue Archive" 창의 안쪽(제목줄 제외)이 게임 화면.
    ///
    /// 게임 UI는 화면 가로에 맞춰 크기가 정해지고(16:9보다 세로가 긴 창, 예: 4:3), 남는 세로 공간에서
    /// 요소마다 붙는 위치(위/가운데/아래)가 다르다. 그래서 2560 기준으로 늘린 "캔버스"(가로 2560, 세로 1440+Extra)를 생각하고,
    /// 요소마다 ay(0=위에 붙음, 0.5=가운데, 1=아래에 붙음)만큼 Extra를 더해서 찾는다.
    ///   전투: 보스 타이머 ay=0, 카드·코스트 ay=1
    ///   편성: 스트라이커 이름표 ay=0.75, 스페셜·STRIKER 글자·출격 버튼 ay=1
    ///   일시정지: ay=0.5
    /// (4:3 창모드 스크린샷으로 맞춤. 16:9면 Extra=0이라 전부 같음)
    /// </summary>
    public static class GameWindow
    {
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        public const string Title = "Blue Archive";

        /// <summary>게임 화면(실제 화면 좌표, 픽셀)</summary>
        public static Rectangle Client { get; private set; }
        /// <summary>실제 픽셀 / 2560 기준 픽셀</summary>
        public static double Scale { get; private set; }
        /// <summary>캔버스 세로 - 1440 (16:9보다 세로가 긴 창에서 남는 공간, 2560 기준 픽셀)</summary>
        public static double ExtraY { get; private set; }
        /// <summary>캔버스 가로 - 2560 (16:9보다 가로가 긴 창. 이 경우는 가운데 정렬로 가정)</summary>
        public static double ExtraX { get; private set; }
        /// <summary>창모드로 찾았는지 (false면 주 모니터 전체를 게임 화면으로 봄)</summary>
        public static bool Windowed { get; private set; }
        public static bool Found { get; private set; }

        private static DateTime _lastUpdate = DateTime.MinValue;
        private static readonly object _lock = new object();

        static GameWindow() { try { Update(true); } catch (Exception) { Apply(new Rectangle(0, 0, 2560, 1440), false, 2560, 1440); } }

        /// <summary>게임 창 위치를 다시 찾는다 (1초에 한 번만 실제로 찾음)</summary>
        public static void Update(bool force = false)
        {
            lock (_lock)
            {
                if (Frozen || (!force && (DateTime.Now - _lastUpdate).TotalSeconds < 1.0)) return;
                _lastUpdate = DateTime.Now;

                Rectangle rc = Rectangle.Empty;
                bool found = false;
                // 제목이 정확히 "Blue Archive"인 보이는 창 중 가장 큰 것 (런처 같은 작은 창은 제외)
                long bestArea = 0;
                var sb = new System.Text.StringBuilder(64);
                EnumWindows((h, l) =>
                {
                    if (!IsWindowVisible(h) || IsIconic(h)) return true;
                    sb.Clear();
                    GetWindowText(h, sb, 64);
                    if (sb.ToString() != Title) return true;
                    RECT r; var p = new POINT();
                    if (GetClientRect(h, out r) && ClientToScreen(h, ref p) && r.Right > 200 && r.Bottom > 150)
                    {
                        long area = (long)r.Right * r.Bottom;
                        if (area > bestArea) { bestArea = area; rc = new Rectangle(p.X, p.Y, r.Right, r.Bottom); found = true; }
                    }
                    return true;
                }, IntPtr.Zero);
                int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
                if (!found) rc = new Rectangle(0, 0, sw, sh);

                Apply(rc, found, sw, sh);
            }
        }

        /// <summary>게임 화면 위치를 정한다 (테스트에서도 씀)</summary>
        public static void Apply(Rectangle rc, bool found, int sw, int sh)
        {
            Found = found;
            Windowed = found && !(rc.X == 0 && rc.Y == 0 && rc.Width == sw && rc.Height == sh);
            Client = rc;
            double s = Math.Min(rc.Width / 2560.0, rc.Height / 1440.0);
            Scale = s;
            ExtraX = Math.Max(0, rc.Width / s - 2560);
            ExtraY = Math.Max(0, rc.Height / s - 1440);
            _lastUpdate = DateTime.Now;
        }

        /// <summary>테스트용: 자동으로 다시 찾지 않게 고정</summary>
        public static bool Frozen;

        /// <summary>16:9보다 가로가 긴 창 (지원 안 함, 맞는지 확인 못 함)</summary>
        public static bool TooWide { get { return ExtraX > 8; } }

        /// <summary>2560 기준 사각형 → 실제 화면 사각형 (소수)</summary>
        public static RectangleF Map(RectangleF r, double ay)
        {
            double s = Scale;
            double x = Client.X + (r.X + ExtraX * 0.5) * s;
            double y = Client.Y + (r.Y + ExtraY * ay) * s;
            return new RectangleF((float)x, (float)y, (float)(r.Width * s), (float)(r.Height * s));
        }

        /// <summary>2560 기준 사각형 → 실제 화면 사각형 (정수, 바깥으로 맞춤)</summary>
        public static Rectangle MapOuter(RectangleF r, double ay)
        {
            var m = Map(r, ay);
            int x0 = (int)Math.Floor(m.X), y0 = (int)Math.Floor(m.Y);
            int x1 = (int)Math.Ceiling(m.Right), y1 = (int)Math.Ceiling(m.Bottom);
            return new Rectangle(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
        }

        /// <summary>실제 크기 그대로(2560 기준이면 1:1) 캡처할 수 있는지</summary>
        private static bool Native(RectangleF m)
        {
            return Math.Abs(Scale - 1.0) < 1e-6 && Math.Abs(m.X - Math.Round(m.X)) < 1e-3 && Math.Abs(m.Y - Math.Round(m.Y)) < 1e-3;
        }

        /// <summary>
        /// 2560 기준 사각형 r(세로 위치 ay)을 캡처해서 dst(r 크기, 24비트)에 그린다.
        /// 창이 작으면 캡처한 뒤 2560 기준 크기로 늘린다.
        /// </summary>
        public static void Capture(Rectangle r, double ay, Bitmap dst)
        {
            var m = Map(r, ay);
            if (Native(m))
            {
                using (var g = Graphics.FromImage(dst))
                    g.CopyFromScreen((int)Math.Round(m.X), (int)Math.Round(m.Y), 0, 0, new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                return;
            }
            var outer = MapOuter(r, ay);
            using (var raw = new Bitmap(outer.Width, outer.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(raw))
                    g.CopyFromScreen(outer.X, outer.Y, 0, 0, outer.Size, CopyPixelOperation.SourceCopy);
                using (var g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(raw, new Rectangle(0, 0, r.Width, r.Height),
                            m.X - outer.X, m.Y - outer.Y, m.Width, m.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
        }

        /// <summary>게임 화면 전체를 실제 크기 그대로 캡처 (창모드면 창 안쪽만)</summary>
        public static Bitmap CaptureClient()
        {
            var c = Client;
            var bmp = new Bitmap(c.Width, c.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(c.X, c.Y, 0, 0, c.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }

        /// <summary>
        /// 2560x1440 기준 화면 1장을 만든다. 기본은 defaultAy, regions에 든 사각형은 각자의 ay로 가져온다.
        /// (전체화면 16:9면 그냥 화면을 2560x1440으로 맞춘 것과 같다)
        /// </summary>
        public static Bitmap CaptureFrame(double defaultAy, params Tuple<Rectangle, double>[] regions)
        {
            var dst = new Bitmap(2560, 1440, PixelFormat.Format24bppRgb);
            using (var raw = CaptureClient())
                DrawFrame(raw, dst, defaultAy, regions);
            return dst;
        }

        /// <summary>CaptureFrame의 그리는 부분 (raw = 게임 화면 실제 크기 캡처)</summary>
        public static void DrawFrame(Bitmap raw, Bitmap dst, double defaultAy, params Tuple<Rectangle, double>[] regions)
        {
            double s = Scale;
            bool native = Math.Abs(s - 1.0) < 1e-6 && ExtraY < 0.5 && ExtraX < 0.5;
            using (var g = Graphics.FromImage(dst))
            {
                if (native)
                {
                    g.DrawImageUnscaled(raw, 0, 0);
                    return;
                }
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    Action<Rectangle, double> draw = (r, ay) =>
                    {
                        double sx = (r.X + ExtraX * 0.5) * s, sy = (r.Y + ExtraY * ay) * s;
                        g.SetClip(r);   // 늘릴 때 테두리가 사각형 밖으로 번지지 않게
                        g.DrawImage(raw, r, (float)sx, (float)sy, (float)(r.Width * s), (float)(r.Height * s), GraphicsUnit.Pixel, ia);
                        g.ResetClip();
                    };
                    draw(new Rectangle(0, 0, 2560, 1440), defaultAy);
                    if (regions != null) foreach (var t in regions) draw(t.Item1, t.Item2);
                }
            }
        }

        /// <summary>게임 화면 전체를 2560 기준 캔버스(가로 2560, 세로 1440+ExtraY)로 늘린 그림. y0~y1(캔버스 좌표)만</summary>
        public static Bitmap CaptureCanvasRows(int y0, int y1, out double k)
        {
            // 초상화 찾기처럼 크기만 맞으면 되는 경우: 늘리지 않고 실제 크기 그대로 + 배율 k를 돌려준다
            k = Scale;
            var c = Client;
            int ry0 = (int)Math.Floor(y0 * k), ry1 = Math.Min(c.Height, (int)Math.Ceiling(y1 * k));
            int w = c.Width, h = Math.Max(1, ry1 - ry0);
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(c.X, c.Y + ry0, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
            return bmp;
        }
    }
}
