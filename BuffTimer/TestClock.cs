using System;
using System.Diagnostics;
using System.Globalization;

namespace BuffTimer
{
    /// <summary>
    /// 1단계 전용 가짜 보스 타이머. 2단계에서 화면에서 읽은 타이머로 교체한다.
    /// 4분 30초(예소드)에서 시작해 실제 시간대로 줄어들고, 일시정지로 EX 컷신을 흉내 낸다.
    /// </summary>
    public class TestClock
    {
        public const double StartSeconds = 270.0;

        private readonly Stopwatch _watch = new Stopwatch();
        private double _offset = StartSeconds;

        public bool IsRunning { get { return _watch.IsRunning; } }

        public double Seconds
        {
            get { return Math.Max(0, _offset - _watch.Elapsed.TotalSeconds); }
        }

        public void Start() { _watch.Start(); }

        public void TogglePause()
        {
            if (_watch.IsRunning) _watch.Stop(); else _watch.Start();
        }

        /// <summary>다시하기: 타이머를 처음 값으로 되돌린다.</summary>
        public void Restart()
        {
            _offset = StartSeconds;
            _watch.Reset();
            _watch.Start();
        }

        public static string Format(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:000}", (int)t.TotalMinutes, t.Seconds, t.Milliseconds);
        }
    }
}
