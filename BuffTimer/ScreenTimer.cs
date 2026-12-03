using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 주 모니터의 보스 타이머 영역만 캡처해서 읽는다.
    /// Windows 화면 캡처(BitBlt)만 쓰고 게임 프로세스에는 손대지 않는다.
    /// </summary>
    public sealed class ScreenTimer : IDisposable
    {
        private Bitmap _bmp;
        private byte[] _lum;

        /// <summary>타이머 상자 (2560x1440 기준)</summary>
        public Rectangle Box { get; private set; }
        /// <summary>타이머 상자의 실제 화면 위치 (창모드면 창 안)</summary>
        public Rectangle ScreenBox { get { return GameWindow.MapOuter(Box, 0); } }

        /// <summary>마지막으로 읽은 값 (못 읽었으면 null)</summary>
        public double? LastValue { get; private set; }
        /// <summary>마지막으로 제대로 읽은 시각</summary>
        public DateTime LastSuccess { get; private set; }

        public ScreenTimer()
        {
            int x, y, bw, bh;
            TimerReader.GetBox(2560, 1440, out x, out y, out bw, out bh);
            Box = new Rectangle(x, y, bw, bh);
            _bmp = new Bitmap(bw, bh, PixelFormat.Format24bppRgb);
            _lum = new byte[bw * bh];
        }

        public double? Read()
        {
            try
            {
                GameWindow.Update();
                GameWindow.Capture(Box, 0, _bmp);
                ToLuminance(_bmp, _lum);
                LastValue = TimerReader.Read(_lum, Box.Width, Box.Height);
            }
            catch (Exception)
            {
                LastValue = null;
            }
            if (LastValue.HasValue) LastSuccess = DateTime.Now;
            return LastValue;
        }

        /// <summary>PIL의 "L" 변환과 같은 식: 0.299R + 0.587G + 0.114B</summary>
        private static void ToLuminance(Bitmap bmp, byte[] lum)
        {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = data.Stride;
                var row = new byte[stride];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * stride, row, 0, stride);
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int b = row[x * 3], g = row[x * 3 + 1], r = row[x * 3 + 2];
                        lum[y * bmp.Width + x] = (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000);
                    }
                }
            }
            finally { bmp.UnlockBits(data); }
        }

        /// <summary>문제 확인용: 게임 화면 전체(창모드면 창 안쪽)와 타이머 영역을 PNG로 저장하고 폴더 경로를 돌려준다.</summary>
        public string SaveDebugCapture()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "captures");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            GameWindow.Update(true);
            using (var full = GameWindow.CaptureClient())
                full.Save(Path.Combine(dir, stamp + "_screen.png"), ImageFormat.Png);
            using (var box = new Bitmap(Box.Width, Box.Height, PixelFormat.Format24bppRgb))
            {
                GameWindow.Capture(Box, 0, box);
                box.Save(Path.Combine(dir, stamp + "_timer.png"), ImageFormat.Png);
            }
            var c = GameWindow.Client;
            File.WriteAllText(Path.Combine(dir, stamp + "_window.txt"),
                (GameWindow.Windowed ? "창모드" : "전체화면") + " 게임화면 " + c.X + "," + c.Y + " " + c.Width + "x" + c.Height + " 배율 " + GameWindow.Scale.ToString("0.000") + " 세로여유 " + GameWindow.ExtraY.ToString("0"));
            return dir;
        }

        public void Dispose()
        {
            if (_bmp != null) _bmp.Dispose();
            _bmp = null;
        }
    }
}
