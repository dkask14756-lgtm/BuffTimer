using System;
using System.Collections.Generic;

namespace BuffTimer
{
    /// <summary>카드 얼굴 부분 밝기 패치 (2560x1440 기준 154x159)</summary>
    public class CardPatch
    {
        public const int W = 154, H = 195;   // 위아래로 30픽셀 여유 (카드가 올라오는 높이가 조금씩 달라서)
        public byte[] Lum = new byte[W * H];
        public byte[] Bgr;        // 보여주기/저장용 컬러 그림 (없으면 밝기로 대신)
        public double[] Feature;  // 매칭용 (가운데 창, 32x32 고주파) — 비교는 밝기로만 한다

        public void Prepare() { Feature = CardMatcher.Window(this, 0, 0); }
    }

    /// <summary>등록된 카드 1장</summary>
    public class CardRef
    {
        public int StudentId;   // 0 = 버퍼 아님(무시)
        public CardPatch Patch;
        public string File;
    }

    public static class CardMatcher
    {
        private const int MarginX = 12, MarginY = 30, WinW = CardPatch.W - 2 * MarginX, WinH = CardPatch.H - 2 * MarginY, S = 32;
        private static readonly double[] Kernel = MakeKernel(4.0);

        /// <summary>패치 안에서 (dx,dy)만큼 옮긴 창을 32x32로 줄이고, 흐린 버전을 빼서(고주파) 정규화</summary>
        public static double[] Window(CardPatch p, int dx, int dy)
        {
            var a = new double[S * S];
            double sx = (double)WinW / S, sy = (double)WinH / S;
            int ox = MarginX + dx, oy = MarginY + dy;
            for (int ty = 0; ty < S; ty++)
            {
                int y0 = oy + (int)(ty * sy), y1 = oy + (int)((ty + 1) * sy);
                for (int tx = 0; tx < S; tx++)
                {
                    int x0 = ox + (int)(tx * sx), x1 = ox + (int)((tx + 1) * sx);
                    double acc = 0; int n = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++) { acc += p.Lum[y * CardPatch.W + x]; n++; }
                    a[ty * S + tx] = n > 0 ? acc / n : 0;
                }
            }
            var blur = Blur(a);
            double mean = 0;
            for (int i = 0; i < a.Length; i++) { a[i] -= blur[i]; mean += a[i]; }
            mean /= a.Length;
            double norm = 0;
            for (int i = 0; i < a.Length; i++) { a[i] -= mean; norm += a[i] * a[i]; }
            norm = Math.Sqrt(norm) + 1e-9;
            for (int i = 0; i < a.Length; i++) a[i] /= norm;
            return a;
        }

        /// <summary>후보 패치를 ±12픽셀 범위에서 옮긴 창들 (한 번만 계산해서 여러 카드와 비교)</summary>
        public static List<double[]> ShiftedWindows(CardPatch candidate, int maxDy = MarginY)
        {
            var list = new List<double[]>();
            for (int dy = -maxDy; dy <= maxDy; dy += 3)
                for (int dx = -MarginX; dx <= MarginX; dx += 3)
                    list.Add(Window(candidate, dx, dy));
            return list;
        }

        public static double Score(double[] reference, List<double[]> windows)
        {
            double best = -1;
            foreach (var w in windows)
            {
                double s = 0;
                for (int i = 0; i < w.Length; i++) s += w[i] * reference[i];
                if (s > best) best = s;
            }
            return best;
        }

        /// <summary>기준 카드와 후보 패치의 최대 유사도</summary>
        public static double Score(double[] reference, CardPatch candidate, int maxDy = MarginY)
        {
            return Score(reference, ShiftedWindows(candidate, maxDy));
        }

        private static double[] MakeKernel(double sigma)
        {
            int r = (int)Math.Ceiling(sigma * 3);
            var k = new double[2 * r + 1];
            double sum = 0;
            for (int i = -r; i <= r; i++) { k[i + r] = Math.Exp(-i * i / (2 * sigma * sigma)); sum += k[i + r]; }
            for (int i = 0; i < k.Length; i++) k[i] /= sum;
            return k;
        }

        private static double[] Blur(double[] a)
        {
            int r = Kernel.Length / 2;
            var tmp = new double[a.Length];
            var outp = new double[a.Length];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    double s = 0;
                    for (int k = -r; k <= r; k++) { int xx = Math.Min(S - 1, Math.Max(0, x + k)); s += a[y * S + xx] * Kernel[k + r]; }
                    tmp[y * S + x] = s;
                }
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    double s = 0;
                    for (int k = -r; k <= r; k++) { int yy = Math.Min(S - 1, Math.Max(0, y + k)); s += tmp[yy * S + x] * Kernel[k + r]; }
                    outp[y * S + x] = s;
                }
            return outp;
        }
    }

    /// <summary>EX 사용 1건</summary>
    public class ExEvent
    {
        public int Slot;              // 0~2 (카드 칸)
        public CardPatch Patch;       // 사용한 카드 얼굴
        public CardRef Match;         // 등록된 카드와 일치하면 그 카드, 처음 보는 카드면 null
        public double MatchScore;
        /// <summary>기준에 못 미쳐도 가장 비슷했던 등록 카드와 점수 (흐리게·흑백으로 찍힌 카드 추정용)</summary>
        public CardRef BestRef;
        public double BestScore;
        public double? Timer;         // EX 사용 순간의 보스 타이머
        public int CostBefore, CostAfter;
        public bool TurnedGray;       // 선택된 카드가 컬러 → 흑백으로 바뀜 (= 코스트가 빠짐 = 사용)
        /// <summary>사용 직전에 머리 위에 떠 있던 대상 초상화들 (없으면 빈 목록)</summary>
        public List<PortraitHit> Targets = new List<PortraitHit>();
        internal int StartFrame, GrayFrame = int.MaxValue;
    }

    /// <summary>
    /// 화면 오른쪽 아래 카드 영역을 보고 EX 사용을 감지한다.
    /// 1) 카드가 선택되면(들어 올려지고 아래에 빨간 띠) 그 카드 얼굴과 타이머를 기억
    /// 2) 선택이 끝난 뒤 COST가 그 카드 코스트만큼 줄고, 그 칸의 카드가 바뀌었으면 "사용", 아니면 "취소"
    /// 좌표는 2560x1440 화면의 카드 영역(왼쪽 위 1548,1095 / 800x310) 기준이다.
    /// </summary>
    public class ExDetector
    {
        public const int RegionX = 1548, RegionY = 1095, RegionW = 800, RegionH = 310;
        private const int OY = 30;   // 영역 위쪽이 카드 크롭 기준 y=30
        private static readonly int[] SlotX = { 285 - 140, 487 - 140, 690 - 140 };
        /// <summary>등록된 카드와 같은 카드로 볼 유사도. 다른 학생끼리는 최대 0.53, 같은 학생은 0.92~0.99였음</summary>
        public const double MatchThreshold = 0.7;
        /// <summary>선택이 끝난 뒤 같은 카드가 제자리에 돌아왔다고(취소) 볼 유사도</summary>
        public const double StillThreshold = 0.6;

        public List<CardRef> Registry = new List<CardRef>();
        public Func<int, int> CostOfStudent = id => 0;   // 학생 ID → EX 코스트
        public event Action<ExEvent> ExUsed;
        /// <summary>손에 든 카드(선택 안 된 칸)가 등록된 카드와 일치할 때 (칸 0~2, 카드, 유사도)</summary>
        public event Action<int, CardRef, double> HandCardSeen;
        private int _frameNo;
        /// <summary>판단 과정 기록 (문제 확인용 로그)</summary>
        public Action<string> Log;
        private void L(string msg) { var h = Log; if (h != null) h(msg); }
        private static string T(double? t) { return t.HasValue ? t.Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "?"; }

        // 마지막으로 읽은 코스트
        private int? _lastCost;
        // 선택 중인 카드
        private int _selSlot = -1;
        private CardPatch _selPatch;        // 선택 중 가장 색이 진했던(컬러) 프레임의 카드 그림
        private double _selMaxSat;
        private double? _selTimer;          // 선택 중 마지막 타이머
        private double? _selUseTimer;       // 컬러 → 흑백으로 바뀐 순간(코스트가 빠진 순간)
        private int? _selCostBefore;
        private int _selStartFrame, _selGrayFrame = int.MaxValue;
        /// <summary>손에 든 카드 칸별로 마지막에 본 컬러 그림 (선택하자마자 바로 써서 선택 중에는 흑백만 찍힌 경우 대신 씀)</summary>
        private readonly CardPatch[] _handColor = new CardPatch[3];
        private readonly int[] _handColorFrame = new int[3];
        private List<PortraitHit> _selTargets;
        private int _selTargetsFrame = -1;
        // 결과를 기다리는 선택들
        private class Pending
        {
            public ExEvent Ev;
            public int Frames;
            public int? PrevCost;
            /// <summary>선택이 끝난 뒤 두 번 연속 같은 값으로 읽힌 코스트 중 가장 작은 값 (쓰자마자 줄었다가 금방 다시 차는 경우용)</summary>
            public int? MinCost;
            public double MaxStillThere;
            public int Cost;   // 이 카드의 코스트 (모르면 0)
            public int TargetsFrame = -1;
        }
        private readonly List<Pending> _pending = new List<Pending>();

        public int? LastCost { get { return _lastCost; } }
        public int SelectedSlot { get { return _selSlot; } }
        public int FrameNo { get { return _frameNo; } }

        /// <summary>
        /// 다른 스레드에서 찾은 대상 초상화를 알려 준다. captureFrame = 캡처를 시작한 순간의 FrameNo.
        /// 카드가 흑백이 되기 전(= 사용 전)에 찍힌 것 중 가장 최근 것을 대상으로 쓴다.
        /// (대상을 끌어서 바꾸면 마지막 것이 남는다. 사용하면 초상화는 바로 사라지므로 빈 목록은 무시)
        /// </summary>
        public void NotePortraits(List<PortraitHit> hits, int captureFrame)
        {
            if (hits == null || hits.Count == 0) return;
            if (_selSlot >= 0 && captureFrame >= _selStartFrame && captureFrame <= _selGrayFrame)
            {
                if (captureFrame >= _selTargetsFrame) { _selTargets = hits; _selTargetsFrame = captureFrame; }
                return;
            }
            // 선택이 이미 끝난 뒤에 결과가 도착한 경우: 아직 판정 전인 그 선택에 붙인다
            for (int n = _pending.Count - 1; n >= 0; n--)
            {
                var ev = _pending[n].Ev;
                if (captureFrame >= ev.StartFrame && captureFrame <= ev.GrayFrame)
                {
                    if (ev.Targets.Count == 0 || captureFrame >= _pending[n].TargetsFrame) { ev.Targets = hits; _pending[n].TargetsFrame = captureFrame; }
                    return;
                }
            }
        }

        public void Reset()
        {
            for (int i = 0; i < 3; i++) { _handColor[i] = null; _handColorFrame[i] = 0; }
            _lastCost = null; _selSlot = -1; _selPatch = null; _pending.Clear();
        }

        /// <summary>영역 이미지(BGR, 800x300) 1장 처리</summary>
        public void ProcessFrame(byte[] bgr, int stride, double? timer)
        {
            var lum = new byte[RegionW * RegionH];
            for (int y = 0; y < RegionH; y++)
                for (int x = 0; x < RegionW; x++)
                {
                    int i = y * stride + x * 3;
                    lum[y * RegionW + x] = (byte)((bgr[i + 2] * 299 + bgr[i + 1] * 587 + bgr[i] * 114 + 500) / 1000);
                }

            int? cost = CostReader.Read(lum, RegionW, 150 - 140, 262 - OY, 80, 68);
            int sel = FindSelectedSlot(bgr, stride);

            // 선택 안 된 손패 카드의 컬러 그림을 칸마다 기억 (한 프레임에 한 칸씩)
            {
                int k = _frameNo % 3;
                if (k != sel && k != _selSlot)
                {
                    double hs = HandSaturation(bgr, stride, k);
                    if (hs >= 20) { _handColor[k] = CutPatch(lum, k, false, bgr, stride); _handColorFrame[k] = _frameNo; }
                    else if (hs < 12) _handColor[k] = null;   // 흑백(코스트 부족) 카드가 와 있으면 예전 카드 그림은 버림
                }
            }

            // 선택이 끝났거나 다른 카드로 바뀜
            if (_selSlot >= 0 && sel != _selSlot) EndSelection();

            if (sel >= 0)
            {
                if (_selSlot != sel)
                {
                    _selSlot = sel;
                    _selCostBefore = _lastCost;
                    _selMaxSat = 0; _selUseTimer = null;
                    _selStartFrame = _frameNo; _selGrayFrame = int.MaxValue; _selTargets = null; _selTargetsFrame = -1;
                    L("선택 시작: 칸" + (sel + 1) + " 타이머 " + T(timer) + " 선택 전 코스트 " + (_lastCost.HasValue ? _lastCost.Value.ToString() : "?"));
                }
                // 카드를 든 채 오래 버티면(불릿컨) 그동안 코스트가 찬다 → 선택 중 읽힌 코스트 중 가장 큰 값을 "쓰기 전 코스트"로
                // (쓰는 순간 줄어드는 건 무시하려고 큰 쪽만 받음)
                if (cost.HasValue && (_selCostBefore == null || cost.Value > _selCostBefore.Value) && cost.Value <= 10)
                {
                    if (_selCostBefore.HasValue && cost.Value != _selCostBefore.Value) L("  선택 중 코스트 " + _selCostBefore.Value + "→" + cost.Value);
                    _selCostBefore = cost;
                }
                double sat = Saturation(bgr, stride, sel);
                if (sat > _selMaxSat) _selMaxSat = sat;
                // 컬러인 프레임 중 가장 늦은 것(카드가 끝까지 올라온 상태)을 카드 그림으로.
                // EX를 쓰면 카드가 흑백으로 바뀌므로 흑백 프레임은 쓰지 않는다.
                if (_selPatch == null || sat >= _selMaxSat * 0.6)
                    _selPatch = CutPatch(lum, sel, true, bgr, stride);
                // 컬러였던 카드가 흑백이 된 첫 순간 = 코스트가 빠진 순간
                if (_selUseTimer == null && _selMaxSat >= 15 && sat < _selMaxSat * 0.35 && timer.HasValue)
                { _selUseTimer = timer; _selGrayFrame = _frameNo; }
                if (timer.HasValue) _selTimer = timer;
            }

            // 대기 중인 선택들 판정
            for (int n = _pending.Count - 1; n >= 0; n--)
            {
                var p = _pending[n];
                p.Frames++;
                if (p.Ev.Slot != sel && p.Frames >= 2 && p.Frames <= 8)
                {
                    var now = CutPatch(lum, p.Ev.Slot, false);
                    // 제자리 카드는 높이가 일정하므로 위아래 이동 범위를 좁게
                    double still = CardMatcher.Score(p.Ev.Patch.Feature, now, 12);
                    if (still > p.MaxStillThere) p.MaxStillThere = still;
                }
                bool settled = cost.HasValue && p.PrevCost.HasValue && cost == p.PrevCost && sel < 0;
                if (settled && (p.MinCost == null || cost.Value < p.MinCost.Value)) p.MinCost = cost;
                if (cost.HasValue && sel < 0) p.PrevCost = cost;
                if (settled && p.Frames >= 9) { Decide(p, cost.Value); _pending.RemoveAt(n); }
                else if (p.Frames > 90 && sel < 0 && p.MinCost.HasValue)
                {
                    // 코스트가 계속 흔들려서 멈춘 값을 못 얻었어도, 두 번 연속 읽힌 값이 있으면 그걸로 판단
                    Decide(p, p.MinCost.Value);
                    _pending.RemoveAt(n);
                }
                else if (p.Frames > 900 && sel < 0)
                {
                    // 코스트를 끝내 못 읽으면(약 30초) 카드가 바뀌었는지만 보고 판단.
                    // 쓰자마자 ESC(일시정지)를 누르면 화면이 어두워져 코스트를 한동안 못 읽으므로 넉넉히 기다린다
                    Decide(p, null);
                    _pending.RemoveAt(n);
                }
            }

            if (cost.HasValue && sel < 0) _lastCost = cost;

            // 손에 든 카드 확인 (부담을 줄이려고 8프레임마다, 한 번에 한 칸씩)
            _frameNo++;
            if (_frameNo % 8 == 0 && Registry.Count > 0 && HandCardSeen != null)
            {
                int k = (_frameNo / 8) % 3;
                if (k != sel)
                {
                    var patch = CutPatch(lum, k, false);
                    var windows = CardMatcher.ShiftedWindows(patch, 12);
                    double best = 0; CardRef bestRef = null;
                    foreach (var r in Registry)
                    {
                        double sc = CardMatcher.Score(r.Patch.Feature, windows);
                        if (sc > best) { best = sc; bestRef = r; }
                    }
                    if (bestRef != null && best >= MatchThreshold) HandCardSeen(k, bestRef, best);
                }
            }
        }

        private void EndSelection()
        {
            if (_selPatch != null)
            {
                _selPatch.Prepare();
                var ev = new ExEvent { Slot = _selSlot, Patch = _selPatch, Timer = _selUseTimer ?? _selTimer, CostBefore = _selCostBefore ?? -1, TurnedGray = _selUseTimer.HasValue,
                                     StartFrame = _selStartFrame, GrayFrame = _selGrayFrame };
                if (_selTargets != null) ev.Targets = _selTargets;
                // 등록된 카드에서 찾기
                double best = 0; CardRef bestRef = null;
                var windows = CardMatcher.ShiftedWindows(_selPatch);
                foreach (var r in Registry)
                {
                    double s = CardMatcher.Score(r.Patch.Feature, windows);
                    if (s > best) { best = s; bestRef = r; }
                }
                // 선택 중에 컬러였던 적이 없으면(누르자마자 사용) 선택 직전 그 칸의 컬러 그림으로 한 번 더 찾기
                if (best < MatchThreshold && _selMaxSat < 15 && _handColor[_selSlot] != null && _selStartFrame - _handColorFrame[_selSlot] <= 45)
                {
                    var hp = _handColor[_selSlot];
                    hp.Prepare();
                    var w2 = CardMatcher.ShiftedWindows(hp, 12);
                    foreach (var r in Registry)
                    {
                        double s2 = CardMatcher.Score(r.Patch.Feature, w2);
                        if (s2 > best) { best = s2; bestRef = r; ev.Patch = hp; }
                    }
                    L("  흑백 카드라 선택 직전 컬러 그림으로 다시 찾음: 최고 " + best.ToString("0.00"));
                }
                ev.BestRef = bestRef; ev.BestScore = best;
                if (best >= MatchThreshold) { ev.Match = bestRef; ev.MatchScore = best; }
                int c = ev.Match != null && ev.Match.StudentId > 0 ? CostOfStudent(ev.Match.StudentId) : 0;
                _pending.Add(new Pending { Ev = ev, Cost = c, TargetsFrame = _selTargetsFrame });
                L("선택 끝: 칸" + (_selSlot + 1) + " 사용시각 " + T(ev.Timer) + " 최대채도 " + _selMaxSat.ToString("0") +
                  " 대상 초상화 " + ev.Targets.Count + "개" +
                  " 카드 " + (ev.Match != null ? "학생" + ev.Match.StudentId + "(" + best.ToString("0.00") + ")" : "처음 봄(최고 " + best.ToString("0.00") + ")"));
            }
            _selSlot = -1; _selPatch = null; _selTimer = null; _selUseTimer = null; _selCostBefore = null; _selTargets = null; _selTargetsFrame = -1; _selGrayFrame = int.MaxValue;
        }

        /// <summary>
        /// 사용/취소 판정. 신호를 확실한 순서대로 본다.
        /// 1) 선택된 카드가 컬러 → 흑백으로 바뀜: 코스트가 빠진 것이므로 사용
        /// 2) 코스트가 1 이상 줄어듦: 사용 (취소면 코스트는 줄지 않고 자연 회복만 함. 1코스트 EX도 여기서 잡힘)
        /// 3) 둘 다 아니면 "그 칸에 같은 카드가 돌아왔는가"로 판단
        ///    (쓴 카드가 흑백으로 잠깐 남는 경우가 있어서 이 신호는 마지막에만 씀)
        /// </summary>
        private void Decide(Pending p, int? after)
        {
            p.Ev.CostAfter = after ?? -1;
            string head = "판정: 칸" + (p.Ev.Slot + 1) + (p.Ev.TurnedGray ? " 흑백전환O" : " 흑백전환X") + " 코스트 " + p.Ev.CostBefore + "→" + (after.HasValue ? after.Value.ToString() : "?") +
                          " 제자리 유사도 " + p.MaxStillThere.ToString("0.00") + " 대상 초상화 " + p.Ev.Targets.Count + "개 → ";
            // 쓰자마자 줄었다가 금방(특히 3배속) 다시 차오르므로, 판정 시점 값이 아니라 그사이 가장 낮았던 값으로 본다
            int? low = after;
            if (p.MinCost.HasValue && (low == null || p.MinCost.Value < low.Value)) low = p.MinCost;
            if (low.HasValue && after.HasValue && low.Value != after.Value) head += "(가장 낮을 때 " + low.Value + ") ";
            int? drop = low.HasValue && p.Ev.CostBefore >= 0 ? p.Ev.CostBefore - low.Value : (int?)null;
            if (p.Ev.TurnedGray) L(head + "카드가 흑백으로 바뀜 = 사용");
            else if (drop.HasValue && drop.Value >= 1) L(head + "코스트가 줄어듦 = 사용");
            else if (p.MaxStillThere >= StillThreshold) { L(head + "같은 카드가 돌아옴 = 취소"); return; }
            else if (drop.HasValue && p.MaxStillThere >= 0.4) { L(head + "코스트가 안 줄고 카드도 비슷함 = 취소"); return; }
            else L(head + "카드가 바뀜 = 사용");
            var h = ExUsed;
            if (h != null) h(p.Ev);
        }

        /// <summary>카드 아래 빨간 띠(선택 표시)가 있는 칸. 없으면 -1</summary>
        private static int FindSelectedSlot(byte[] bgr, int stride)
        {
            for (int k = 0; k < 3; k++)
            {
                int red = 0, total = 0;
                for (int y = 245 - OY; y < 258 - OY; y++)
                    for (int x = SlotX[k] + 30; x < SlotX[k] + 170; x++)
                    {
                        int i = y * stride + x * 3;
                        if (bgr[i + 2] > 170 && bgr[i + 1] < 90 && bgr[i] < 90) red++;
                        total++;
                    }
                if (red > total / 2) return k;
            }
            return -1;
        }

        /// <summary>들어 올려진 카드 얼굴 부분의 평균 채도 (max(RGB) - min(RGB))</summary>
        /// <summary>손패 제자리(선택 안 된 위치) 카드의 채도</summary>
        private static double HandSaturation(byte[] bgr, int stride, int slot)
        {
            int x0 = SlotX[slot] + 45, y0 = 105 - OY;
            long acc = 0; int n = 0;
            for (int y = y0; y < y0 + 135; y += 3)
                for (int x = x0; x < x0 + 130; x += 3)
                {
                    int i = y * stride + x * 3;
                    int b = bgr[i], g = bgr[i + 1], r = bgr[i + 2];
                    acc += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                    n++;
                }
            return (double)acc / n;
        }

        private static double Saturation(byte[] bgr, int stride, int slot)
        {
            int x0 = SlotX[slot] + 45, y0 = 105 - 38 - OY;
            long acc = 0; int n = 0;
            for (int y = y0; y < y0 + 135; y += 2)
                for (int x = x0; x < x0 + 130; x += 2)
                {
                    int i = y * stride + x * 3;
                    int b = bgr[i], g = bgr[i + 1], r = bgr[i + 2];
                    acc += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                    n++;
                }
            return (double)acc / n;
        }

        /// <summary>카드 얼굴 부분 잘라내기. lifted=true면 선택되어 들어 올려진 위치</summary>
        private static CardPatch CutPatch(byte[] lum, int slot, bool lifted, byte[] bgr = null, int stride = 0)
        {
            var p = new CardPatch();
            int x0 = SlotX[slot] + 33, y0 = (lifted ? 105 - 38 - 30 : 105 - 30) - OY;
            for (int y = 0; y < CardPatch.H; y++)
                Buffer.BlockCopy(lum, (y0 + y) * RegionW + x0, p.Lum, y * CardPatch.W, CardPatch.W);
            if (bgr != null)
            {
                p.Bgr = new byte[CardPatch.W * CardPatch.H * 3];
                for (int y = 0; y < CardPatch.H; y++)
                    Buffer.BlockCopy(bgr, (y0 + y) * stride + x0 * 3, p.Bgr, y * CardPatch.W * 3, CardPatch.W * 3);
            }
            return p;
        }
    }

    /// <summary>화면 왼쪽 아래 COST 숫자(0~10) 읽기</summary>
    public static class CostReader
    {
        private const int TW = 12, TH = 18;
        private static readonly string[] TemplateText =
        {
            "000048999820000699999982005999879997029997106999049981005998079960006997089960008995089930009995299930019992299920029992499900049991699800049970699600069970799500189960999600699920799977999500299999996000038999950000", // 0
            "000004999999012479999998699999999997899999999993899999999992000089999960000199999950000599999920000699999800001799999800002999999400003999999200008999997100008999996000049999994000059999990000179999960000299999930000", // 1
            "001999999720004999999982004887799996000010027999000000007999000000019996000000029995000000289993000004899950000169998400002899972000049999610000299995000000499930000000599920000000699987777730899999999930999999999910", // 2
            "002999999830004999999992004777789996000000017998000000007998000000008996000000159994004878999971006999999940008999999980001111149981000000059980000000079980000000189970000002899820577779999500799999995000999999830000", // 3
            "000000006999000000049998000000199998000001799995000005999995000029999992000189999991000599879981003999379970018996089960079981099950499920399930899999999998999999999997777777999974000000799700000001899500000001999400", // 4
            "001899999999002999999998003999877774005999100000006998000000007997000000009995000000019998666610039999999970049999999991012222269991000000069980000000079970000000089960000001599930577778999600699999997100899999960000", // 5
            "000037999995000499999993004999987881029999410010059995000000069992000000079996555500199999999960199999999994499985239998599940018998699920029996899800029995999800059993999810389981799987999950399999999400028999983000", // 6
            "079999999999199999999998177778899997000001069993000000199980000000799930000003999700000007999200000029997000000089992000000499960000000899910000004999600000018999100000049996000000189981000000499950000000999800000000", // 7
            "000169999830001799999993006999768997009996004999029991004998039991006996049970028995039995589992019999999950059999999960299952269980599800059980699500059980899500079950999400299940899966899810499999998300058999961000", // 8
            "000379999610005999999981059999899996299983039999599940008999599930029996899800029995999800059994999822599992799999999991189999999970016999799970000000299960000000699940000014999810177789999300499999994000599999820000", // 9
        };
        private static readonly double[][] Templates = Build();

        private static double[][] Build()
        {
            var t = new double[10][];
            for (int d = 0; d < 10; d++)
            {
                t[d] = new double[TW * TH];
                for (int i = 0; i < TW * TH; i++) t[d][i] = (TemplateText[d][i] - '0') / 9.0;
            }
            return t;
        }

        public static int? Read(byte[] lum, int stride, int bx, int by, int bw, int bh)
        {
            int max = 0;
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++) max = Math.Max(max, lum[(by + y) * stride + bx + x]);
            double t = Math.Max(max * 0.75, 120);
            var bin = new bool[bw * bh];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++) bin[y * bw + x] = lum[(by + y) * stride + bx + x] > t;

            var label = new int[bw * bh];
            var glyphs = new List<int[]>(); // id, x0, x1, y0, y1
            var stack = new Stack<int>();
            int next = 0;
            for (int p = 0; p < bin.Length; p++)
            {
                if (!bin[p] || label[p] != 0) continue;
                int id = ++next, n = 0, x0 = bw, x1 = -1, y0 = bh, y1 = -1;
                label[p] = id; stack.Push(p);
                while (stack.Count > 0)
                {
                    int q = stack.Pop(), qx = q % bw, qy = q / bw; n++;
                    if (qx < x0) x0 = qx; if (qx > x1) x1 = qx; if (qy < y0) y0 = qy; if (qy > y1) y1 = qy;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = qx + dx, ny = qy + dy;
                            if (nx < 0 || ny < 0 || nx >= bw || ny >= bh) continue;
                            int np = ny * bw + nx;
                            if (bin[np] && label[np] == 0) { label[np] = id; stack.Push(np); }
                        }
                }
                if (y1 - y0 + 1 >= bh * 0.4 && n >= 20) glyphs.Add(new[] { id, x0, x1, y0, y1 });
            }
            glyphs.Sort((a, b) => a[1].CompareTo(b[1]));
            if (glyphs.Count == 0 || glyphs.Count > 2) return null;

            int value = 0;
            foreach (var g in glyphs)
            {
                int d = Classify(label, bw, g);
                if (d < 0) return null;
                value = value * 10 + d;
            }
            return value <= 10 ? (int?)value : null;
        }

        private static int Classify(int[] label, int bw, int[] g)
        {
            int id = g[0], x0 = g[1], x1 = g[2], y0 = g[3], y1 = g[4];
            int pw = x1 - x0 + 1, ph = y1 - y0 + 1;
            var f = new double[TW * TH];
            double sx = (double)pw / TW, sy = (double)ph / TH;
            for (int ty = 0; ty < TH; ty++)
            {
                double fy0 = ty * sy, fy1 = fy0 + sy;
                for (int tx = 0; tx < TW; tx++)
                {
                    double fx0 = tx * sx, fx1 = fx0 + sx, acc = 0;
                    for (int yy = (int)fy0; yy < Math.Min(ph, (int)Math.Ceiling(fy1)); yy++)
                    {
                        double fy = Math.Min(fy1, yy + 1) - Math.Max(fy0, yy);
                        if (fy <= 0) continue;
                        for (int xx = (int)fx0; xx < Math.Min(pw, (int)Math.Ceiling(fx1)); xx++)
                        {
                            double fx = Math.Min(fx1, xx + 1) - Math.Max(fx0, xx);
                            if (fx > 0 && label[(y0 + yy) * bw + x0 + xx] == id) acc += fx * fy;
                        }
                    }
                    f[ty * TW + tx] = acc / (sx * sy);
                }
            }
            double best = double.MaxValue, second = double.MaxValue; int bd = -1;
            for (int d = 0; d < 10; d++)
            {
                double s = 0;
                for (int i = 0; i < f.Length; i++) s += Math.Abs(f[i] - Templates[d][i]);
                s /= f.Length;
                if (s < best) { second = best; best = s; bd = d; }
                else if (s < second) second = s;
            }
            return (best < 0.15 && second - best > 0.03) ? bd : -1;
        }
    }
}
