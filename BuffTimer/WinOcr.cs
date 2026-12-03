using System;
using System.Diagnostics;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace BuffTimer
{
    /// <summary>
    /// 윈도우 10/11에 내장된 문자 인식(Windows.Media.Ocr)으로 한국어 글자를 읽는다.
    /// 한국어 인식 기능이 없는 PC에서는 Available이 false가 되고, 계산기는 이 기능 없이 동작한다.
    /// </summary>
    public static class WinOcr
    {
        private static OcrEngine _engine;
        private static bool _tried;
        public static string Error { get; private set; }

        public static bool Available
        {
            get { Init(); return _engine != null; }
        }

        private static void Init()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                _engine = OcrEngine.TryCreateFromLanguage(new Language("ko"));
                if (_engine == null) Error = "윈도우에 한국어 문자 인식 기능이 없어요. (설정 → 시간 및 언어 → 언어에서 한국어 추가)";
            }
            catch (Exception ex)
            {
                Error = "윈도우 문자 인식을 쓸 수 없어요: " + ex.Message;
            }
        }

        /// <summary>BGRA 이미지에서 글자 읽기. 실패하면 null</summary>
        public static string Recognize(byte[] bgra, int w, int h)
        {
            Init();
            if (_engine == null) return null;
            var buffer = CryptographicBuffer.CreateFromByteArray(bgra);
            var bitmap = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            var op = _engine.RecognizeAsync(bitmap);
            var watch = Stopwatch.StartNew();
            while (op.Status == AsyncStatus.Started)
            {
                if (watch.ElapsedMilliseconds > 3000) return null;
                Thread.Sleep(5);
            }
            if (op.Status != AsyncStatus.Completed) return null;
            return op.GetResults().Text;
        }
    }
}
