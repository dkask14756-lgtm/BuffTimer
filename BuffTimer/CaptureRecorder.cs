using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace BuffTimer
{
    /// <summary>
    /// 개발용 캡처 녹화. 녹화 프로그램 없이 원본 해상도 화면을 사진으로 저장한다.
    /// - 카드 영역(화면 오른쪽 아래): 초당 약 15장
    /// - 전체 화면: 평소 1초에 1장, EX 카드가 선택된 동안(대상 지정 중)과 선택이 끝난 직후 0.5초는 최대한 빠르게
    /// 파일 이름에 보스 타이머 값을 같이 적는다. 2분이 지나면 자동으로 멈춘다.
    /// </summary>
    public sealed class CaptureRecorder
    {
        // 카드·코스트 영역 (화면 비율)
        private const double CardLeft = 0.55, CardTop = 0.74;
        private const int MaxSeconds = 120;

        private Thread _thread;
        private volatile bool _stop;

        public bool IsRecording { get { return _thread != null && _thread.IsAlive; } }
        public int FrameCount { get; private set; }
        public string Folder { get; private set; }
        public string LastError { get; private set; }

        public void Start()
        {
            if (IsRecording) return;
            Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "captures",
                "rec_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(Folder);
            FrameCount = 0;
            LastError = null;
            _stop = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "CaptureRecorder" };
            _thread.Start();
        }

        public void Stop() { _stop = true; }

        private void Run()
        {
            try
            {
                // 2560x1440 기준 영역 (창모드면 창 안에서 찾아서 2560 기준 크기로 늘림)
                GameWindow.Update(true);
                var wc = GameWindow.Client;
                File.WriteAllText(Path.Combine(Folder, "window.txt"),
                    (GameWindow.Windowed ? "창모드" : "전체화면") + " " + wc.X + "," + wc.Y + " " + wc.Width + "x" + wc.Height +
                    " 배율 " + GameWindow.Scale.ToString("0.000", CultureInfo.InvariantCulture) + " 세로여유 " + GameWindow.ExtraY.ToString("0", CultureInfo.InvariantCulture));
                var cardRect = new Rectangle((int)(2560 * CardLeft), (int)(1440 * CardTop), 2560 - (int)(2560 * CardLeft), 1440 - (int)(1440 * CardTop));
                int tx, ty, tw, th;
                TimerReader.GetBox(2560, 1440, out tx, out ty, out tw, out th);
                var timerRect = new Rectangle(tx, ty, tw, th);

                var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                var prm = new EncoderParameters(1);
                prm.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);

                var start = DateTime.Now;
                var lastFull = DateTime.MinValue;
                var lastSelected = DateTime.MinValue;
                using (var card = new Bitmap(cardRect.Width, cardRect.Height, PixelFormat.Format24bppRgb))
                using (var timer = new Bitmap(timerRect.Width, timerRect.Height, PixelFormat.Format24bppRgb))
                {
                    var lum = new byte[timerRect.Width * timerRect.Height];
                    while (!_stop && (DateTime.Now - start).TotalSeconds < MaxSeconds)
                    {
                        var frameStart = DateTime.Now;
                        int ms = (int)(frameStart - start).TotalMilliseconds;

                        GameWindow.Update();
                        GameWindow.Capture(timerRect, 0, timer);
                        CopyLuminance(timer, lum);
                        double? t = TimerReader.Read(lum, timerRect.Width, timerRect.Height);
                        string tLabel = t.HasValue ? t.Value.ToString("000.000", CultureInfo.InvariantCulture) : "none";

                        GameWindow.Capture(cardRect, 1.0, card);
                        card.Save(Path.Combine(Folder, string.Format("card_{0:000000}_{1}.jpg", ms, tLabel)), jpeg, prm);

                        bool selecting = CardSelected(card);
                        if (selecting) lastSelected = frameStart;
                        bool burst = (frameStart - lastSelected).TotalSeconds < 0.5;
                        if (burst || (frameStart - lastFull).TotalSeconds >= 1.0)
                        {
                            lastFull = frameStart;
                            // 게임 화면 그대로(창모드면 창 안쪽 실제 크기)
                            using (var full = GameWindow.CaptureClient())
                                full.Save(Path.Combine(Folder, string.Format("full_{0:000000}_{1}.jpg", ms, tLabel)), jpeg, prm);
                        }

                        FrameCount++;
                        if (burst) continue;   // 대상 지정 중에는 쉬지 않고 계속 저장
                        int spent = (int)(DateTime.Now - frameStart).TotalMilliseconds;
                        if (spent < 66) Thread.Sleep(66 - spent);
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }

        /// <summary>카드 영역에서 선택 표시(카드 아래 빨간 띠)가 있는지. 2560x1440 기준 크롭 좌표를 비율로 맞춤</summary>
        private static bool CardSelected(Bitmap card)
        {
            double s = card.Width / 1152.0;
            int[] slotX = { 285, 487, 690 };
            var data = card.LockBits(new Rectangle(0, 0, card.Width, card.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[data.Stride];
                foreach (int sx in slotX)
                {
                    int red = 0, total = 0;
                    for (int y = (int)(245 * s); y < (int)(258 * s); y++)
                    {
                        Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                        for (int x = (int)((sx + 30) * s); x < (int)((sx + 170) * s); x++)
                        {
                            int b = row[x * 3], g = row[x * 3 + 1], r = row[x * 3 + 2];
                            if (r > 170 && g < 90 && b < 90) red++;
                            total++;
                        }
                    }
                    if (total > 0 && red > total / 2) return true;
                }
            }
            finally { card.UnlockBits(data); }
            return false;
        }

        private static void CopyLuminance(Bitmap bmp, byte[] lum)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[data.Stride];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                    for (int x = 0; x < bmp.Width; x++)
                        lum[y * bmp.Width + x] = (byte)((row[x * 3 + 2] * 299 + row[x * 3 + 1] * 587 + row[x * 3] * 114 + 500) / 1000);
                }
            }
            finally { bmp.UnlockBits(data); }
        }
    }
}
