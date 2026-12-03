using System;

namespace BuffTimer
{
    /// <summary>
    /// 보스 타이머를 한 번 잘못 읽은 값(화면이 어두워지는 중, 연출 겹침 등) 때문에 버프가 다 사라지지 않도록 거른다.
    ///
    /// - 타이머는 줄어들기만 하고, 3배속이어도 실제 시간의 3배보다 빨리 줄지 않는다.
    /// - 이 범위를 벗어난 값은 바로 믿지 않고, 같은 흐름의 값이 연속으로 여러 번 읽혀야 받아들인다.
    ///   (재도전으로 타이머가 처음으로 돌아간 경우가 이것 → 이때만 초기화)
    /// </summary>
    public sealed class TimerFilter
    {
        /// <summary>
        /// 새 흐름을 믿기 위해 연속으로 읽혀야 하는 횟수 (30ms마다 읽으니 약 0.75초).
        /// 연출 중에 타이머 숫자가 0.2~0.3초 동안 계속 같은 값으로 잘못 읽히는 경우가 있어서(예: 222.9 → 227.833) 넉넉히
        /// </summary>
        public int ConfirmCount = 25;
        /// <summary>이만큼(초) 넘게 위로 뛰어야 재도전으로 본다</summary>
        public const double RetryJump = 3.0;
        public const double MaxSeconds = 900;

        private double? _last;
        private DateTime _lastTime;
        private double? _cand;
        private DateTime _candTime;
        private int _candRun;

        public double? Last { get { return _last; } }

        public void Clear() { _last = null; _cand = null; _candRun = 0; }

        /// <summary>
        /// 읽은 값 v(초)를 넣는다. 믿을 수 있으면 true와 값을, 아직 못 믿으면 false.
        /// jumpedUp: 타이머가 위로 크게 뛰어서(재도전) 새 전투로 봐야 하는 경우
        /// </summary>
        public bool Feed(double v, DateTime now, out bool jumpedUp)
        {
            jumpedUp = false;
            if (v > MaxSeconds) return false;   // 15분이 넘는 전투는 없음 → 잘못 읽은 값
            if (_last == null)
            {
                Accept(v, now);
                return true;
            }
            if (Fits(_last.Value, _lastTime, v, now))
            {
                Accept(v, now);
                _cand = null; _candRun = 0;
                return true;
            }
            // 지금까지 흐름과 안 맞음 → 새 흐름 후보로 모아 봄
            if (_cand != null && Fits(_cand.Value, _candTime, v, now)) _candRun++;
            else _candRun = 1;
            _cand = v; _candTime = now;
            if (_candRun >= ConfirmCount)
            {
                jumpedUp = v > _last.Value + RetryJump;
                Accept(v, now);
                _cand = null; _candRun = 0;
                return true;
            }
            return false;
        }

        private void Accept(double v, DateTime now) { _last = v; _lastTime = now; }

        /// <summary>prev(그때 시각 t0) 다음에 v(시각 t1)가 올 수 있는 값인지</summary>
        private static bool Fits(double prev, DateTime t0, double v, DateTime t1)
        {
            double dt = Math.Max(0, (t1 - t0).TotalSeconds);
            double drop = prev - v;
            // 위로는 거의 못 감(읽기 흔들림만), 아래로는 3배속 + 여유
            return drop >= -0.15 && drop <= 3.3 * dt + 0.4;
        }
    }
}
