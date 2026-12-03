using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BuffTimer
{
    public class LevelOption
    {
        public int Value { get; set; }
        public string Text { get; set; }
    }

    public partial class MainWindow : Window
    {
        public List<StudentBuffs> Students { get; private set; }
        /// <summary>칸에서 고를 수 있는 학생: 버퍼 + 버퍼가 아닌 학생(버프 없음). 편성 6명을 순서대로 넣기 위해</summary>
        public List<StudentBuffs> SlotChoices { get; private set; }
        public List<LevelOption> LevelOptions { get; private set; }

        private readonly List<BufferSlot> _slots = new List<BufferSlot>();
        private readonly BuffEngine _engine = new BuffEngine();
        private readonly TimerFilter _timerFilter = new TimerFilter();
        private readonly TestClock _testClock = new TestClock();
        private readonly ScreenTimer _screen = new ScreenTimer();
        private readonly CaptureRecorder _recorder = new CaptureRecorder();
        private readonly CardScreen _cardScreen = new CardScreen();
        private readonly ExDetector _detector = new ExDetector();
        private readonly Queue<ExEvent> _unknownCards = new Queue<ExEvent>();

        /// <summary>마지막 등록 (Ctrl+Shift+Z로 되돌리기용)</summary>
        private class Registration
        {
            public CardRef Card;
            public List<ExEvent> Events = new List<ExEvent>();
            public List<ActiveBuff> Added = new List<ActiveBuff>();
        }
        private Registration _lastRegistration;

        private readonly StudentSettings _settings = new StudentSettings();
        private readonly FormationReader _formation = new FormationReader();
        private bool _formationBusy;
        private bool _portraitBusy;
        private int _cardCountCounter = 1000;
        private bool _pauseBusy, _pauseLearned;
        private byte[][] _pendingIcons;
        /// <summary>빠른 편성 창 학생 목록에서 이미 문자 인식한 카드(그림 요약)와 이번 실행에서 배운 학생</summary>
        private readonly HashSet<string> _gridKeys = new HashSet<string>();
        private readonly HashSet<int> _gridLearned = new HashSet<int>();
        private int _pauseCounter;
        private List<RosterEntry> _roster;
        private readonly PortraitBook _book = new PortraitBook();
        private readonly PlateBook _plates = new PlateBook();
        /// <summary>프로그램이 칸을 채우는 중 (사용자가 직접 고른 것과 구분)</summary>
        private bool _fillingSlots;
        /// <summary>출격 화면에서 읽은 편성 6명 (버퍼가 아닌 학생 포함). 모르면 null</summary>
        private RosterEntry[] _team;
        private int _formationCounter;

        /// <summary>
        /// 지금 보고 있는 편성. 별 표시가 학생 성급(노란 5)과 전무 성급(파란 숫자)을 번갈아 보여주므로
        /// 편성 화면에 있는 동안 계속 읽으면서 파란 별을 모은다.
        /// </summary>
        private class FormationState
        {
            public List<FormationMember> Names;      // 이름표 모양 (편성이 바뀌었는지 비교)
            public StudentBuffs[] Students;          // 문자 인식이 끝나면 채워짐
            public int[] MaxStar = new int[6];       // 지금까지 본 가장 큰 파란 별 (2~4)
            public int[] NoBlueReads = new int[6];   // 파란 별을 못 본 횟수
        }
        private FormationState _formationState;
        private bool _applyingSettings;
        /// <summary>이번 판에 손에 들어온 걸 본 학생들 (다시하기·새 판이면 초기화)</summary>
        private readonly HashSet<int> _seenThisBattle = new HashSet<int>();
        private bool _wasRecording;
        private readonly DispatcherTimer _tick = new DispatcherTimer(DispatcherPriority.Render);
        private GlobalHotKeys _hotKeys;
        private int _topmostCounter;

        /// <summary>false: 게임 화면의 보스 타이머를 읽음 / true: 1단계 가짜 타이머</summary>
        private bool _testMode;
        /// <summary>지금 기준으로 쓰는 보스 타이머 값(초). 화면에서 못 읽으면 null</summary>
        private double? _now;
        private string _statusMessage;
        private DateTime _statusUntil;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        // EX 카드를 고르는 동안 마지막 마우스 위치 (적을 찍은 곳 = 대상)
        private System.Drawing.Point? _selCursor;
        private DateTime _selCursorAt;
        private int _mobCheckCounter;
        private double? _mobCheckClock;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;

        public MainWindow()
        {
            LevelOptions = new List<LevelOption>();
            for (int i = 1; i <= 9; i++) LevelOptions.Add(new LevelOption { Value = i, Text = i.ToString() });
            LevelOptions.Add(new LevelOption { Value = 10, Text = "M" });

            string dataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "buffs.tsv");
            try
            {
                Students = BuffData.Load(DataFiles.ReadLines("buffs.tsv"));
            }
            catch (Exception ex)
            {
                MessageBox.Show("데이터 파일을 읽지 못했어요.\n" + dataPath + "\n\n" + ex.Message, "버프시간 계산기");
                Students = new List<StudentBuffs>();
            }

            try { _roster = Roster.Load(DataFiles.ReadLines("roster.tsv")); }
            catch (Exception) { _roster = new List<RosterEntry>(); }
            try { _book.LoadAll(_roster); } catch (Exception) { }
            try { _plates.LoadAll(); } catch (Exception) { }
            SlotChoices = Students.Concat(_roster.Where(r => StudentBuffs.FindById(Students, r.Id) == null)
                                                 .Select(r => new StudentBuffs { Id = r.Id, Name = r.Name, HasExtendDuration = false }))
                                  .OrderBy(x => x.Name, StringComparer.Create(new System.Globalization.CultureInfo("ko-KR"), false)).ToList();

            _detector.Registry = CardStore.LoadAll();
            // 예전에 "버퍼 아님(0)"으로 등록한 카드는 누구 카드인지 몰라서 자동 등록을 헷갈리게 하므로 쓰지 않음
            // (파일은 남겨 둠. 이제 버퍼가 아닌 학생도 실제 이름으로 자동 등록됨)
            _detector.Registry.RemoveAll(r => r.StudentId == 0);
            _detector.CostOfStudent = id =>
            {
                var st = StudentBuffs.FindById(Students, id);
                return st != null ? st.ExCost : 0;
            };
            _detector.ExUsed += OnExUsed;
            _detector.Log = WriteLog;
            BufferSlot.CardLookup = id => _detector.Registry.Any(r => r.StudentId == id);

            _detector.HandCardSeen += OnHandCardSeen;
            _settings.Load();

            for (int i = 1; i <= 6; i++)
            {
                var slot = new BufferSlot { Index = i };
                slot.PropertyChanged += OnSlotChanged;
                _slots.Add(slot);
            }

            DataContext = this;
            InitializeComponent();
            SlotList.ItemsSource = _slots;
            ActiveList.ItemsSource = _engine.Active;
            ApplyMode();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (File.Exists(SimpleFlagPath)) SetSimpleMode(true);
            // 오른쪽 위에는 보스 타이머가 있으니 가리지 않도록 왼쪽에 배치
            Left = SystemParameters.WorkArea.Left + 20;
            Top = SystemParameters.WorkArea.Top + SystemParameters.WorkArea.Height * 0.12;

            var hwnd = new WindowInteropHelper(this).Handle;
            _hotKeys = new GlobalHotKeys(hwnd);
            uint mod = GlobalHotKeys.MOD_CONTROL | GlobalHotKeys.MOD_SHIFT;
            for (int i = 0; i < 6; i++)
            {
                int slotIndex = i;
                _hotKeys.Add(mod, (uint)(0x31 + i), "Ctrl+Shift+" + (i + 1), () => OnSlotKey(slotIndex));
            }
            _hotKeys.Add(mod, 0x30, "Ctrl+Shift+0", IgnoreUnknownCard);
            _hotKeys.Add(mod, 0x5A, "Ctrl+Shift+Z", UndoRegistration);
            _hotKeys.Add(mod, 0x20, "Ctrl+Shift+Space", () => { if (_testMode) _testClock.TogglePause(); });
            _hotKeys.Add(mod, 0x52, "Ctrl+Shift+R", () => { if (_testMode) RestartTest(); });
            _hotKeys.Add(mod, 0x48, "Ctrl+Shift+H", ToggleVisible);
            _hotKeys.Add(mod, 0x53, "Ctrl+Shift+S", SaveCapture);
            _hotKeys.Add(mod, 0x4D, "Ctrl+Shift+M", () => SetSimpleMode(!_simple));
            _hotKeys.Add(mod, 0x56, "Ctrl+Shift+V", ToggleRecording);
            if (_hotKeys.Failed.Count > 0)
                MessageBox.Show("다른 프로그램이 이미 쓰고 있어서 등록하지 못한 단축키:\n" + string.Join(", ", _hotKeys.Failed), "버프시간 계산기");

            _tick.Interval = TimeSpan.FromMilliseconds(30);
            _tick.Tick += OnTick;
            _tick.Start();
        }

        private void OnTick(object sender, EventArgs e)
        {
            string status = null;

            if (_testMode)
            {
                _now = _testClock.Seconds;
                ClockText.Text = TestClock.Format(_now.Value) + (_testClock.IsRunning ? "" : "  (정지)");
            }
            else
            {
                double? v = _screen.Read();
                // 한 번 잘못 읽은 값(일시정지 화면이 어두워지는 중 등)은 거른다. 안 맞는 값이 계속 읽히면 그때 받아들임
                bool trusted = true, jumpedUp = false;
                if (v.HasValue) trusted = _timerFilter.Feed(v.Value, DateTime.Now, out jumpedUp);
                if (v.HasValue && !trusted)
                {
                    // 이번 프레임은 건너뜀 (시계·버프는 그대로)
                    WriteLog("타이머 값 무시: " + v.Value.ToString("0.000") + " (지금 " + (_now.HasValue ? _now.Value.ToString("0.000") : "-") + ")");
                }
                else if (v.HasValue)
                {
                    // 다시하기(타이머가 위로 뜀)면 버프·EX 감지 상태도 처음부터
                    if (jumpedUp) { WriteLog("타이머가 위로 뜀(재도전) " + (_now.HasValue ? _now.Value.ToString("0.000") : "-") + " → " + v.Value.ToString("0.000") + " → 초기화"); ResetBattle(); }
                    _now = v;
                    ClockText.Text = TestClock.Format(v.Value);
                    try
                    {
                        var frame = _cardScreen.Capture();
                        _detector.ProcessFrame(frame, _cardScreen.Stride, v);
                        if (_detector.SelectedSlot >= 0)
                        {
                            POINT cp;
                            if (GetCursorPos(out cp)) { _selCursor = new System.Drawing.Point(cp.X, cp.Y); _selCursorAt = DateTime.Now; }
                        }
                        if (++_mobCheckCounter >= 15) { _mobCheckCounter = 0; TrackMobDebuffs(); }
                        // 카드를 고르는 중이면 머리 위 대상 초상화를 찾는다 (무거워서 다른 스레드에서, 한 번에 하나씩)
                        if (_detector.SelectedSlot >= 0 && !_portraitBusy)
                        {
                            _portraitBusy = true;
                            int fno = _detector.FrameNo;
                            var cand = _team == null ? null : new HashSet<int>(_team.Where(x => x != null).Select(x => x.Id));
                            var book = _book;
                            Task.Run(() =>
                            {
                                var hits = PortraitDetector.Capture();
                                foreach (var h in hits) book.Identify(h, cand);
                                return hits;
                            }).ContinueWith(t =>
                            {
                                _portraitBusy = false;
                                if (t.Status == TaskStatus.RanToCompletion) _detector.NotePortraits(t.Result, fno);
                            }, TaskScheduler.FromCurrentSynchronizationContext());
                        }
                    }
                    catch (Exception) { }
                }
                else
                {
                    // 전투 화면이 아니면 1초에 한 번 출격 편성 화면인지 확인
                    if (++_formationCounter >= 10) { _formationCounter = 0; CheckFormation(); }
                    // 못 읽는 동안에는 마지막 값에서 버프 시간을 멈춰 둔다
                    ClockText.Text = "--:--.---";
                    status = "게임 화면에서 보스 타이머를 찾는 중이에요. (전투 화면이 아니거나, 무언가 타이머를 가리고 있어요)";
                }
                CheckIcons(_screen.LastValue.HasValue);
                if (CoversTimer())
                    status = "계산기 창이 보스 타이머나 EX 카드를 가리고 있어요. 창을 다른 곳으로 옮겨 주세요.";
            }

            if (_now.HasValue && (_testMode || _screen.LastValue.HasValue))
                _engine.Update(_now.Value);

            EmptyText.Visibility = _engine.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_recorder.IsRecording)
            {
                status = "캡처 녹화 중: " + _recorder.FrameCount + "장 (Ctrl+Shift+V로 종료, 2분 뒤 자동 종료)" +
                         (CoversTimer() ? " · 계산기 창이 보스 타이머를 가리고 있어요!" : "");
                _wasRecording = true;
            }
            else if (_wasRecording)
            {
                _wasRecording = false;
                ShowStatus(_recorder.LastError != null
                    ? "캡처 녹화 실패: " + _recorder.LastError
                    : "캡처 녹화 저장 완료(" + _recorder.FrameCount + "장): " + _recorder.Folder);
                _statusUntil = DateTime.Now.AddSeconds(15);
            }
            if (_statusMessage != null && DateTime.Now < _statusUntil) status = _statusMessage;
            // 타이머를 가리고 있으면 아무것도 감지가 안 되므로 이 경고가 가장 우선
            if (!_testMode && CoversTimer())
                status = "계산기 창이 보스 타이머나 EX 카드를 가리고 있어서 감지가 멈췄어요. 창을 다른 곳으로 옮겨 주세요.";
            if (status == null && !_testMode && GameWindow.TooWide)
                status = "게임 창이 16:9보다 가로로 길어요. 이 비율은 아직 맞춰 보지 않아서 감지가 안 될 수 있어요.";
            StatusText.Text = status ?? "";
            StatusText.Visibility = status == null ? Visibility.Collapsed : Visibility.Visible;

            // 약 1초마다 "항상 위"를 다시 요청 (전체화면 게임에 밀렸을 때 대비)
            if (++_cardCountCounter >= 33)
            {
                _cardCountCounter = 0; UpdateCardCount();
                if (!_testMode)
                {
                    var c = GameWindow.Client;
                    SourceText.Text = GameWindow.Windowed ? "  보스 타이머(창모드 " + c.Width + "x" + c.Height + ") " : "  보스 타이머(전체화면) ";
                }
            }
            if (++_topmostCounter >= 33)
            {
                _topmostCounter = 0;
                var hwnd = new WindowInteropHelper(this).Handle;
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        /// <summary>계산기 창이 타이머 영역과 겹치는지 (실제 픽셀 기준)</summary>
        private bool CoversTimer()
        {
            if (Visibility != Visibility.Visible) return false;
            RECT r;
            if (!GetWindowRect(new WindowInteropHelper(this).Handle, out r)) return false;
            // 보스 타이머와 EX 카드 영역 (창모드면 게임 창 안에서의 위치)
            var boxes = new[] { _screen.ScreenBox,
                GameWindow.MapOuter(new System.Drawing.Rectangle(ExDetector.RegionX, ExDetector.RegionY, ExDetector.RegionW, ExDetector.RegionH), 1.0) };
            foreach (var b in boxes)
                if (r.Left < b.Right && r.Right > b.Left && r.Top < b.Bottom && r.Bottom > b.Top) return true;
            return false;
        }

        private void UseEx(BufferSlot slot)
        {
            if (slot.Student == null) return;
            if (!_now.HasValue || (!_testMode && !_screen.LastValue.HasValue))
            {
                ShowStatus("보스 타이머를 읽지 못해서 EX를 기록하지 않았어요.");
                return;
            }
            _engine.UseEx(slot, _now.Value, null);
        }

        /// <summary>출격 편성 화면이면 자리별 이름(문자 인식)과 파란 별(전무 성급)을 읽는다 (약 0.3초마다)</summary>
        private void CheckFormation()
        {
            List<FormationMember> members;
            try { members = _formation.Read(); }
            catch (Exception) { return; }
            if (members == null) return;
            // 편성 화면에 들어왔으면 이전 전투 기록은 끝 → 버프·디버프 초기화
            if (_engine.Active.Count > 0 || _now.HasValue) { WriteLog("편성 화면 → 초기화"); ResetBattle(); _now = null; _timerFilter.Clear(); }

            // 새 편성이면 이름을 읽기 시작
            if (_formationState == null || !FormationReader.SameNames(_formationState.Names, members))
            {
                if (_formationBusy) return;
                var state = new FormationState { Names = members };
                _formationState = state;
                _formationBusy = true;
                Task.Run(() =>
                {
                    var texts = new string[members.Count];
                    var alts = new string[members.Count][];
                    string error = null;
                    try
                    {
                        for (int i = 0; i < members.Count; i++)
                        {
                            texts[i] = WinOcr.Recognize(members[i].NameBgra, members[i].NameW, members[i].NameH);
                            // 다른 처리 방식으로 두 번 더 읽어 둔다 (첫 결과로 학생을 못 찾을 때 씀)
                            alts[i] = new string[3];
                            for (int v = 1; v <= 3; v++)
                            {
                                int aw, ah;
                                var img = FormationReader.NameVariant(members[i], v, out aw, out ah);
                                var txt = WinOcr.Recognize(img, aw, ah);
                                if (v == 3) txt = FormationReader.UndoubleName(txt);
                                alts[i][v - 1] = txt;
                            }
                        }
                        if (!WinOcr.Available) error = WinOcr.Error;
                    }
                    catch (Exception ex) { error = "윈도우 문자 인식을 쓸 수 없어요: " + ex.Message; }
                    Dispatcher.BeginInvoke(new Action(() => ApplyFormationNames(state, texts, alts, error)));
                });
            }

            // 빠른 편성 창을 닫고 돌아왔는데 편성이 그대로면 바로 이름을 붙인다
            else if (_formationState.Students != null) ApplyPendingIcons();

            // 별 정보는 매번 모음
            var st = _formationState;
            for (int i = 0; i < members.Count && i < 6; i++)
            {
                var m = members[i];
                if (m.BlueStar && m.WeaponStar >= 2) { if (m.WeaponStar > st.MaxStar[i]) st.MaxStar[i] = m.WeaponStar; }
                else st.NoBlueReads[i]++;
            }
            ApplyFormationStars(st);
        }

        private void ApplyFormationNames(FormationState state, string[] texts, string[][] alts, string error)
        {
            _formationBusy = false;
            if (state != _formationState) return;   // 그사이 편성이 바뀜
            if (error != null)
            {
                ShowStatus("편성 화면을 찾았지만 이름을 못 읽었어요. " + error);
                _statusUntil = DateTime.Now.AddSeconds(10);
                WriteLog("편성 인식 실패: " + error);
                return;
            }

            state.Students = new StudentBuffs[texts.Length];
            var team = new RosterEntry[texts.Length];
            var logLine = new System.Text.StringBuilder("편성 인식:");
            for (int i = 0; i < texts.Length; i++)
            {
                // 6명 모두 전체 명단에서 찾고, 그중 버퍼는 버프 데이터와 연결.
                // 스트라이커 자리는 스트라이커 중에서, 이름표 위 FRONT/MIDDLE/BACK까지 맞는 학생 중에서 찾는다 ('마카' → 미카가 아니라 마키)
                int pos = i;
                string posWord = state.Names != null && i < state.Names.Count ? state.Names[i].PositionText : null;
                RosterEntry r = null;
                // 1) 전에 알아본 이름표 그림과 같으면 바로
                double[] plateVec = state.Names != null && i < state.Names.Count
                    ? PlateBook.Normalize(state.Names[i].NameGray, state.Names[i].NameGrayW, state.Names[i].NameGrayH) : null;
                double plateScore;
                int plateId = _plates.Find(plateVec, out plateScore);
                if (plateId > 0)
                {
                    r = _roster.FirstOrDefault(x => x.Id == plateId);
                    if (r != null && team.Any(x => x != null && x.Id == r.Id)) r = null;
                    if (r != null) texts[i] = texts[i] + "→이름표 그림(" + plateScore.ToString("0.00") + ")";
                }
                // 2) 문자 인식 결과 (처리 방식 4가지) 중 학생 이름과 가장 가까운 것
                var tries = new List<string> { texts[i] };
                if (alts != null && alts[i] != null) tries.AddRange(alts[i]);
                double bestDist = double.MaxValue;
                string bestTry = null;
                if (r == null)
                {
                    foreach (var t in tries)
                    {
                        double dd;
                        var c = NameMatcher.FindScored(t, _roster, x => x.Name,
                            x => (pos < 4 ? (x.IsStriker && (posWord == null || x.Position == posWord)) : !x.IsStriker) && !team.Any(y => y != null && y.Id == x.Id), out dd);
                        if (c == null && posWord != null && pos < 4)
                            c = NameMatcher.FindScored(t, _roster, x => x.Name, x => x.IsStriker && !team.Any(y => y != null && y.Id == x.Id), out dd);   // 위치 글자를 잘못 읽었을 때
                        if (c != null && dd < bestDist) { bestDist = dd; r = c; bestTry = t; }
                    }
                    if (r != null && bestTry != texts[i]) texts[i] = texts[i] + "→다시 읽음 '" + bestTry + "'";
                }
                if (r == null && alts != null && alts[i] != null)
                    texts[i] = texts[i] + " / '" + string.Join("' / '", alts[i]) + "'";
                // 이름표 그림은 글자가 정확히 맞았을 때만 기억 (비슷하게 맞춘 것은 틀릴 수 있어서)
                if (r != null && plateId == 0 && bestDist == 0) _plates.Add(r.Id, plateVec, true);
                if (r != null && team.Any(x => x != null && x.Id == r.Id)) r = null;
                team[i] = r;
                var st = r != null ? StudentBuffs.FindById(Students, r.Id) : NameMatcher.Find(texts[i], Students);
                if (st != null && state.Students.Any(x => x != null && x.Id == st.Id)) st = null;
                state.Students[i] = st;
                logLine.Append(" [" + (i + 1) + "] '" + (texts[i] ?? "").Replace("\n", " ") + "'→" +
                               (r != null ? r.Name + "(" + r.RoleText + (st != null ? ",버퍼" : "") + ")" : (st != null ? st.Name : "-")));
            }
            WriteLog(logLine.ToString());
            if (team.Any(x => x != null))
            {
                bool same = _team != null && _team.Length == team.Length && _team.Select(x => x == null ? 0 : x.Id).SequenceEqual(team.Select(x => x == null ? 0 : x.Id));
                _team = team;
                if (!same) _pauseLearned = false;
                ApplyPendingIcons();
                UpdateTeamText();
                var unknown = team.Where(x => x != null && !_book.Knows(x.Id)).Select(x => x.Name).ToList();
                if (unknown.Count > 0)
                {
                    ShowStatus("처음 보는 학생이 있어요(" + string.Join(", ", unknown) + "). 빠른 편성 창이나 전투 중 일시정지를 한 번 열면 초상화를 배워요.");
                    _statusUntil = DateTime.Now.AddSeconds(8);
                }
            }
            if (!state.Students.Any(x => x != null) && (_team == null || !_team.Any(x => x != null))) return;

            // 편성 6명을 순서대로 칸에 넣는다 (버퍼가 아닌 학생도 넣지만 버프 계산은 버퍼만)
            _fillingSlots = true;
            foreach (var sl in _slots) sl.Student = null;
            if (_team != null && _team.Any(x => x != null))
            {
                for (int i = 0; i < _slots.Count && i < _team.Length; i++)
                {
                    var r = _team[i];
                    _slots[i].Student = r != null ? SlotChoices.FirstOrDefault(x => x.Id == r.Id) : state.Students[i];
                }
            }
            else
            {
                int k = 0;
                foreach (var st in state.Students)
                    if (st != null && k < _slots.Count) _slots[k++].Student = st;   // 저장된 설정(강화스킬 레벨 등)을 불러옴
            }
            _fillingSlots = false;
            ApplyFormationStars(state, true);
        }

        /// <summary>
        /// 모은 별 정보로 전무 2성 체크: 파란 별 2 이상을 한 번이라도 봤으면 체크,
        /// 2.5초 넘게 파란 별을 못 봤으면(노란 별만) 해제, 아직 모르면 그대로 둠.
        /// </summary>
        private void ApplyFormationStars(FormationState state, bool force = false)
        {
            if (state.Students == null) return;
            bool changed = force;
            var summary = new List<string>();
            for (int i = 0; i < 6 && i < _slots.Count; i++)
            {
                // 칸은 출격 화면 순서 그대로 → i번째 칸 = i번째 자리 (버퍼가 아닌 학생 포함)
                var slot = _slots[i];
                var st = slot.Student;
                if (st == null) continue;
                if (_team == null && (i >= state.Students.Length || state.Students[i] == null || state.Students[i].Id != st.Id)) continue;
                string starText = state.MaxStar[i] >= 2 ? "전무" + state.MaxStar[i] : (state.NoBlueReads[i] >= 8 ? "전무 없음" : "전무 확인 중");
                summary.Add(st.Name + "(" + starText + ")");
                bool? want = state.MaxStar[i] >= 2 ? true : (state.NoBlueReads[i] >= 8 ? false : (bool?)null);
                if (want.HasValue && slot.Weapon2Star != want.Value)
                {
                    slot.Weapon2Star = want.Value;   // 학생별 설정에도 저장됨
                    changed = true;
                }
            }
            if (changed)
            {
                ShowStatus("편성 인식: " + string.Join(", ", summary));
                _statusUntil = DateTime.Now.AddSeconds(8);
            }
        }

        /// <summary>칸의 학생이 바뀌면 그 학생의 저장된 설정을 불러오고, 설정을 바꾸면 저장</summary>
        private void OnSlotChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            var slot = (BufferSlot)sender;
            if (e.PropertyName == "Student")
            {
                _applyingSettings = true;
                _settings.Apply(slot);
                _applyingSettings = false;
                if (!_fillingSlots) LearnPlateFromUser(slot);
            }
            else if (!_applyingSettings && (e.PropertyName == "Weapon2Star" || e.PropertyName == "Level"))
            {
                _settings.Remember(slot);
            }
        }

        /// <summary>
        /// 사용자가 칸에서 학생을 직접 고르면(못 읽었거나 틀린 칸), 출격 화면의 그 자리 이름표 그림을 그 학생으로 기억한다.
        /// 다음부터 같은 이름표는 문자 인식 없이 바로 알아본다.
        /// </summary>
        private void LearnPlateFromUser(BufferSlot slot)
        {
            if (slot.Student == null || _team == null || _formationState == null || _formationState.Names == null) return;
            int i = slot.Index - 1;
            if (i < 0 || i >= _formationState.Names.Count || i >= _team.Length) return;
            var r = _roster.FirstOrDefault(x => x.Id == slot.Student.Id);
            if (r == null) return;
            var m = _formationState.Names[i];
            _plates.Add(r.Id, PlateBook.Normalize(m.NameGray, m.NameGrayW, m.NameGrayH), true);
            _team[i] = r;
            WriteLog("칸 " + (i + 1) + " 직접 선택: " + r.Name + " (이름표 그림 기억)");
            ShowStatus(r.Name + " 이름표를 기억했어요. 다음부터 자동으로 알아봐요.");
            UpdateTeamText();
        }

        /// <summary>손에 든 카드가 등록된 버퍼면 계산기 칸에 자동으로 넣는다</summary>
        private void OnHandCardSeen(int handSlot, CardRef card, double score)
        {
            int id = card.StudentId;
            if (id == 0) return;
            var st = StudentBuffs.FindById(Students, id);
            if (st == null) return;   // 버프 데이터에 없는 학생
            _seenThisBattle.Add(id);
            if (_slots.Any(sl => sl.Student != null && sl.Student.Id == id)) return;
            if (_team != null && _team.Any(x => x != null)) return;   // 출격 화면에서 읽은 편성이 있으면 칸은 그대로

            var target = _slots.FirstOrDefault(sl => sl.Student == null);
            if (target == null)
            {
                // 빈 칸이 없으면 이번 판에 안 보였고 버프도 안 돌고 있는 학생 칸을 교체
                target = _slots.FirstOrDefault(sl => !_seenThisBattle.Contains(sl.Student.Id)
                                                  && !_engine.Active.Any(a => a.Def.StudentId == sl.Student.Id));
            }
            if (target == null) return;
            _fillingSlots = true;
            target.Student = st;
            _fillingSlots = false;
            ShowStatus(st.Name + "을(를) 칸 " + target.Index + "에 자동으로 넣었어요.");
        }

        private string StudentName(int id)
        {
            var r = _roster != null ? _roster.FirstOrDefault(x => x.Id == id) : null;
            return r != null ? r.Name : "학생" + id;
        }

        /// <summary>EX 사용 감지됨</summary>
        private void OnExUsed(ExEvent ev)
        {
            if (ev.Match == null)
            {
                // 이미 카드가 등록된 학생의 카드가 흐리게·흑백으로(빠르게 쓰거나 쿨 도는 중) 찍힌 경우:
                // 기준(0.7)엔 못 미쳐도 편성 학생 카드와 꽤 비슷하면 그 학생으로 보고, 등록 창은 띄우지 않는다
                var bestId = ev.BestRef != null ? ev.BestRef.StudentId : -1;
                bool inTeam = bestId > 0 && _slots.Any(sl => sl.Student != null && sl.Student.Id == bestId);
                if (inTeam && ev.BestScore >= 0.55)
                {
                    WriteLog("  → 처음 보는 카드지만 " + StudentName(bestId) + " 카드와 비슷함(" + ev.BestScore.ToString("0.00") + ") → 그 학생 EX로 처리");
                    ev.Match = ev.BestRef; ev.MatchScore = ev.BestScore;
                    OnExUsed(ev);
                    return;
                }
                if (inTeam && ev.BestScore >= 0.45)
                {
                    WriteLog("  → 처음 보는 카드지만 " + StudentName(bestId) + " 카드와 조금 비슷함(" + ev.BestScore.ToString("0.00") + ") → 등록 창 안 띄움");
                    return;
                }
                // 흑백(코스트 부족) 카드는 등록해도 못 쓰므로 등록 창을 띄우지 않는다
                if (IsGrayPatch(ev.Patch))
                {
                    WriteLog("  → 처음 보는 카드지만 흑백이라 등록 창 안 띄움");
                    return;
                }
                _unknownCards.Enqueue(ev);
                UpdateRegisterPanel();
                return;
            }
            int id = ev.Match.StudentId;
            if (id == 0) return;   // 버퍼 아님으로 등록된 카드
            var slot = _slots.FirstOrDefault(sl => sl.Student != null && sl.Student.Id == id);
            if (slot == null)
            {
                // 손패에서 아직 못 봤던 버퍼: 지금 칸에 넣고 바로 기록
                OnHandCardSeen(-1, ev.Match, ev.MatchScore);
                slot = _slots.FirstOrDefault(sl => sl.Student != null && sl.Student.Id == id);
                if (slot == null)
                {
                    var st = StudentBuffs.FindById(Students, id);
                    ShowStatus((st != null ? st.Name : "등록된 학생") + "의 EX를 감지했지만 넣을 칸이 없어요.");
                    return;
                }
            }
            var added = _engine.UseEx(slot, ev.Timer ?? _now ?? 0, TargetText(ev, slot.Student), TargetImages(ev, slot.Student), TargetIds(ev, slot.Student));
            WriteLog("  → 버프 등록: " + slot.Student.Name + " / 대상: " + DescribeTargets(ev, slot.Student));
            CheckMobTarget(added);

            // 아슬아슬하게 맞은 카드는 그림을 하나 더 저장해서 다음부터 더 잘 맞게 (학생당 최대 5장)
            if (ev.MatchScore < 0.85 && _detector.Registry.Count(r => r.StudentId == id) < 5)
            {
                try { _detector.Registry.Add(CardStore.Save(id, slot.Student.Name, ev.Patch)); } catch (Exception) { }
            }
        }

        /// <summary>
        /// 실제로 버프를 받는 대상만 남긴다.
        /// 예) 니코: 범위 안 전원에게 초상화가 뜨지만 버프는 딜러만 받음 (데이터의 대상에 "딜러"가 있으면 딜러만)
        /// 누구인지 모르는 초상화는 거르지 않고 그대로 둔다.
        /// </summary>
        private static List<PortraitHit> RealTargets(ExEvent ev, StudentBuffs st)
        {
            if (ev == null || ev.Targets.Count == 0) return new List<PortraitHit>();
            bool dealersOnly = st != null && st.Buffs.Any(b => b.Target != null && b.Target.Contains("딜러"));
            return ev.Targets.Where(h => !dealersOnly || h.Student == null || h.Student.IsDealer).ToList();
        }

        private static string DescribeTargets(ExEvent ev, StudentBuffs st)
        {
            if (ev.Targets.Count == 0) return "초상화 없음";
            var real = RealTargets(ev, st);
            return string.Join(", ", ev.Targets.Select(h => (h.Student != null ? h.Student.Name : "모름") + "(" + h.IdentifyScore.ToString("0.00") + ")" + (real.Contains(h) ? "" : "×")));
        }

        /// <summary>대상 초상화가 있으면 글자 대신 그림으로 보여 준다</summary>
        private static string TargetText(ExEvent ev, StudentBuffs st)
        {
            return RealTargets(ev, st).Count > 0 ? "" : null;
        }

        private static List<int> TargetIds(ExEvent ev, StudentBuffs st)
        {
            var targets = RealTargets(ev, st);
            if (targets.Count == 0) return null;
            return targets.Select(h => h.Student != null ? h.Student.Id : -1).ToList();
        }

        private static System.Collections.IList TargetImages(ExEvent ev, StudentBuffs st)
        {
            var targets = RealTargets(ev, st);
            if (targets.Count == 0) return null;
            var list = new List<ImageSource>();
            foreach (var p in targets)
            {
                var bmp = BitmapSource.Create(p.W, p.H, 96, 96, PixelFormats.Bgr24, null, p.Bgr, p.W * 3);
                bmp.Freeze();
                list.Add(bmp);
            }
            return list;
        }

        /// <summary>
        /// 학생 아이콘(= 머리 위 초상화와 같은 그림)을 배운다.
        /// · 빠른 편성 창: 아래 부대 줄 6명. 창 안에서 편성을 바꿀 수 있으므로 일단 맡아 두었다가,
        ///   창을 닫고 출격 화면에서 이름을 확인한 뒤에 이름을 붙인다.
        /// · 일시정지 화면(부대 정보): 전투 중이라 편성이 확정이므로 바로 이름을 붙인다.
        /// </summary>
        private void CheckIcons(bool inBattle)
        {
            if (_pauseBusy) return;
            if (inBattle && (_team == null || _pauseLearned)) return;   // 전투 중에는 아직 못 배운 편성일 때만
            if (++_pauseCounter < 10) return;
            _pauseCounter = 0;
            _pauseBusy = true;
            var team = _team;
            string source = null;
            var gridRead = new List<Tuple<PauseReader.GridCard, string>>();
            var seenKeys = _gridKeys;
            Task.Run(() =>
            {
                var icons = PauseReader.Read(out source);
                if (source == "quick")
                {
                    // "내 학생" 목록: 처음 보는 카드만 이름표 문자 인식 (한 번에 최대 12장)
                    foreach (var card in PauseReader.LastGrid)
                    {
                        if (gridRead.Count >= 12) break;
                        lock (seenKeys) { if (!seenKeys.Add(card.Key)) continue; }
                        string text = null;
                        try { text = WinOcr.Recognize(card.NameBgra, card.NameW, card.NameH); } catch (Exception) { }
                        gridRead.Add(Tuple.Create(card, text));
                    }
                }
                return icons;
            }).ContinueWith(t =>
            {
                _pauseBusy = false;
                if (t.Status != TaskStatus.RanToCompletion) return;
                if (gridRead.Count > 0) LearnFromGrid(gridRead);
                if (t.Result == null) return;
                if (source == "quick")
                {
                    if (t.Result.Any(x => x != null))
                    {
                        if (_pendingIcons == null) WriteLog("빠른 편성 창 아이콘 읽음 (출격 화면에서 이름 확인 후 저장)");
                        _pendingIcons = t.Result;   // 창이 열려 있는 동안 계속 최신으로 (빈 자리는 null)
                    }
                }
                else if (source == "pause" && team != null && team == _team && !_pauseLearned)
                    LearnIcons(t.Result, "일시정지 화면");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>편성 6명 표시: 이름(역할) + 초상화를 배웠는지(✓) 또는 아직인지(?)</summary>
        private void UpdateTeamText()
        {
            if (_team == null) return;
            var parts = new List<string>();
            for (int i = 0; i < _team.Length; i++)
            {
                var r = _team[i];
                if (r == null) { parts.Add((i + 1) + ". (못 읽음)"); continue; }
                bool buffer = StudentBuffs.FindById(Students, r.Id) != null;
                string mark = _book.Knows(r.Id) ? " ✓" : " ?";
                parts.Add((i + 1) + ". " + r.Name + "(" + r.RoleText + (buffer ? "·버퍼" : "") + ")" + mark);
            }
            TeamText.Text = "편성 6명: " + string.Join("  ", parts) + "   (✓ 초상화 배움 / ? 아직 — 빠른 편성 창이나 일시정지를 열면 배워요)";
        }

        /// <summary>빠른 편성 창 "내 학생" 목록에서 읽은 카드(아이콘 + 이름표 글자)로 학생 초상화를 배운다</summary>
        private void LearnFromGrid(List<Tuple<PauseReader.GridCard, string>> cards)
        {
            var learned = new List<string>();
            var failed = new List<string>();
            foreach (var c in cards)
            {
                bool special = c.Item1.SpecialTab;
                var r = NameMatcher.Find(c.Item2, _roster, x => x.Name, x => x.IsStriker != special);
                if (r == null) r = NameMatcher.Find(c.Item2, _roster, x => x.Name);   // 탭을 잘못 읽었을 때
                if (r == null) { failed.Add("'" + (c.Item2 ?? "").Replace("\n", " ") + "'"); continue; }
                if (_gridLearned.Contains(r.Id)) continue;   // 이번 실행에서 이미 배움
                _book.Add(r, c.Item1.Icon, true);
                _gridLearned.Add(r.Id);
                learned.Add(r.Name);
            }
            if (learned.Count > 0)
            {
                WriteLog("학생 목록에서 초상화 배움: " + string.Join(", ", learned));
                ShowStatus("학생 목록에서 초상화를 배우는 중… 이번에 " + learned.Count + "명, 지금까지 " + _gridLearned.Count + "명 (전체 저장 " + _book.Count + "명)");
                _statusUntil = DateTime.Now.AddSeconds(5);
                UpdateTeamText();
            }
            if (failed.Count > 0) WriteLog("학생 목록 이름 못 맞춤: " + string.Join(", ", failed));
        }

        private void LearnIcons(byte[][] icons, string from)
        {
            if (_team == null) return;
            var learned = new List<string>();
            for (int i = 0; i < _team.Length && i < icons.Length; i++)
                if (_team[i] != null && icons[i] != null) { _book.Add(_team[i], icons[i], true); learned.Add(_team[i].Name); }
            _pauseLearned = true;
            WriteLog(from + "에서 초상화 배움: " + string.Join(", ", learned));
            UpdateTeamText();
            ShowStatus(from + "에서 " + learned.Count + "명의 초상화를 배웠어요.");
        }

        /// <summary>빠른 편성 창에서 맡아 둔 아이콘에 출격 화면의 이름을 붙인다</summary>
        private void ApplyPendingIcons()
        {
            if (_pendingIcons == null || _team == null) return;
            var icons = _pendingIcons;
            _pendingIcons = null;
            LearnIcons(icons, "빠른 편성 창");
        }

        /// <summary>한국 서버 학생 중 EX 카드를 등록한 학생 수</summary>
        private void UpdateCardCount()
        {
            if (_roster == null) return;
            var have = new HashSet<int>(_detector.Registry.Where(r => r.StudentId > 0).Select(r => r.StudentId));
            var kr = _roster.Where(r => r.InKorea).ToList();
            int done = kr.Count(r => have.Contains(r.Id));
            CardCountText.Text = "EX 카드 등록: " + done + " / " + kr.Count + "명";
        }

        /// <summary>아직 카드가 없는 한국 서버 학생 목록 (스트라이커/스페셜, EX 코스트별)</summary>
        private void MissingCards_Click(object sender, RoutedEventArgs e)
        {
            var have = new HashSet<int>(_detector.Registry.Where(r => r.StudentId > 0).Select(r => r.StudentId));
            var missing = _roster.Where(r => r.InKorea && !have.Contains(r.Id)).ToList();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("카드가 아직 없는 학생 " + missing.Count + "명 (★ = 버퍼)");
            sb.AppendLine("편성할 때 EX 코스트가 서로 다른 학생을 섞으면 자동 등록이 잘 돼요.");
            foreach (var striker in new[] { true, false })
            {
                var group = missing.Where(r => r.IsStriker == striker).ToList();
                if (group.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine("■ " + (striker ? "스트라이커" : "스페셜") + " " + group.Count + "명");
                foreach (var g in group.GroupBy(r => r.ExCosts.Length > 0 ? r.ExCosts.Max() : -1).OrderBy(g => g.Key))
                {
                    var names = g.OrderBy(r => r.Name, StringComparer.Create(new System.Globalization.CultureInfo("ko-KR"), false))
                                 .Select(r => (StudentBuffs.FindById(Students, r.Id) != null ? "★" : "") + r.Name);
                    sb.AppendLine("  " + (g.Key >= 0 ? g.Key + "코: " : "?코: ") + string.Join(", ", names));
                }
            }
            var box = new TextBox
            {
                Text = sb.ToString(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 13,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0), Padding = new Thickness(10),
                Foreground = Brushes.Black, Background = Brushes.White
            };
            var win = new Window
            {
                Title = "EX 카드 미등록 학생", Width = 700, Height = 600, Content = box, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = true
            };
            win.Show();
        }

        private static bool IsGrayPatch(CardPatch p)
        {
            if (p == null || p.Bgr == null) return false;
            long sat = 0; int n = 0;
            for (int y = 40; y < 170; y += 2)
                for (int x = 10; x < CardPatch.W - 10; x += 2)
                {
                    int i = (y * CardPatch.W + x) * 3;
                    int b = p.Bgr[i], g = p.Bgr[i + 1], r = p.Bgr[i + 2];
                    sat += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)); n++;
                }
            return n > 0 && sat / (double)n < 10;   // 흑백 카드 3~7, 가장 칙칙한 컬러 카드도 12 이상
        }

        private void OnSlotKey(int slotIndex)
        {
            if (_unknownCards.Count > 0) RegisterUnknownCard(slotIndex);
            else UseEx(_slots[slotIndex]);
        }

        /// <summary>처음 보는 카드를 그 칸의 학생으로 등록하고, 방금 쓴 EX도 기록</summary>
        private void RegisterUnknownCard(int slotIndex)
        {
            var slot = _slots[slotIndex];
            if (slot.Student == null)
            {
                ShowStatus("칸 " + (slotIndex + 1) + "에 학생을 먼저 넣어 주세요.");
                return;
            }
            var ev = _unknownCards.Dequeue();
            if (!RegisterEventAs(ev, slot, false)) return;
            UpdateRegisterPanel();
        }

        /// <summary>처음 보는 카드(ev)를 그 칸 학생의 카드로 저장하고, 방금 쓴 EX도 기록</summary>
        private bool RegisterEventAs(ExEvent ev, BufferSlot slot, bool auto)
        {
            // 흑백(코스트 부족) 상태로 찍힌 카드는 컬러 카드와 잘 안 맞으므로 저장하지 않음
            if (IsGrayPatch(ev.Patch))
            {
                ShowStatus("카드가 흑백 상태로 찍혀서 등록하지 않았어요. 코스트가 충분할 때(컬러 카드) 다시 써서 등록해 주세요.");
                _statusUntil = DateTime.Now.AddSeconds(8);
                WriteLog("흑백 카드라 등록 안 함: 칸 " + slot.Index);
                UpdateRegisterPanel();
                return false;
            }
            CardRef saved;
            try { saved = CardStore.Save(slot.Student.Id, slot.Student.Name, ev.Patch); }
            catch (Exception ex) { ShowStatus("카드 저장 실패: " + ex.Message); return false; }
            _detector.Registry.Add(saved);
            var reg = new Registration { Card = saved };
            reg.Events.Add(ev);
            reg.Added.AddRange(_engine.UseEx(slot, ev.Timer ?? _now ?? 0, TargetText(ev, slot.Student), TargetImages(ev, slot.Student), TargetIds(ev, slot.Student)));
            ResolveQueuedWith(saved, reg);
            _lastRegistration = reg;
            foreach (var sl in _slots) sl.RefreshCard();
            WriteLog((auto ? "카드 자동 등록: " : "카드 등록: ") + slot.Student.Name);
            ShowStatus(slot.Student.Name + (auto ? " 카드를 자동으로 등록했어요." : " 카드로 등록했어요.") + " 틀렸으면 Ctrl+Shift+Z로 되돌리기");
            return true;
        }

        /// <summary>
        /// 처음 보는 카드를 자동으로 등록: 편성 6명 중 카드가 아직 등록 안 된 학생 가운데
        /// EX 코스트가 이번에 줄어든 코스트와 맞는 학생이 1명뿐이면 그 학생 카드로.
        /// (줄어든 코스트 = 쓴 EX 코스트, 고르는 동안 자연 회복이 있어 1 적게 보일 수 있음)
        /// 등록할 때마다 후보가 줄어드니 대기 중인 카드를 다시 확인한다.
        /// </summary>
        private void AutoResolveQueue()
        {
            if (_team == null || !_team.Any(x => x != null)) return;
            bool changed = true;
            while (changed && _unknownCards.Count > 0)
            {
                changed = false;
                foreach (var ev in _unknownCards.ToList())
                {
                    var cands = AutoCandidates(ev);
                    if (cands.Count != 1) continue;
                    var rest = _unknownCards.Where(x => x != ev).ToList();
                    _unknownCards.Clear();
                    foreach (var x in rest) _unknownCards.Enqueue(x);
                    if (RegisterEventAs(ev, cands[0], true)) { changed = true; break; }
                }
            }
            UpdateRegisterPanel();
        }

        private List<BufferSlot> AutoCandidates(ExEvent ev)
        {
            int drop = ev.CostBefore >= 0 && ev.CostAfter >= 0 ? ev.CostBefore - ev.CostAfter : -1;
            var list = new List<BufferSlot>();
            foreach (var sl in _slots)
            {
                if (sl.Student == null) continue;
                if (_detector.Registry.Any(r => r.StudentId == sl.Student.Id)) continue;   // 이미 카드가 있는 학생
                var r0 = _roster.FirstOrDefault(r => r.Id == sl.Student.Id);
                var costs = r0 != null ? r0.ExCosts : new int[0];
                if (drop >= 0 && costs.Length > 0 && !costs.Any(c => drop <= c && drop >= c - 1)) continue;
                list.Add(sl);
            }
            return list;
        }

        private void IgnoreUnknownCard()
        {
            if (_unknownCards.Count == 0) return;
            var ev = _unknownCards.Dequeue();
            try
            {
                var saved = CardStore.Save(0, "버퍼아님", ev.Patch);
                _detector.Registry.Add(saved);
                var reg = new Registration { Card = saved };
                reg.Events.Add(ev);
                ResolveQueuedWith(saved, reg);
                _lastRegistration = reg;
                ShowStatus("버퍼 아님으로 등록했어요. 잘못 눌렀으면 Ctrl+Shift+Z로 되돌리기");
            }
            catch (Exception ex) { ShowStatus("카드 저장 실패: " + ex.Message); }
            UpdateRegisterPanel();
        }

        /// <summary>마지막 등록을 취소: 카드 파일 삭제, 같이 기록된 버프 삭제, 카드는 다시 "누구인가요?"로</summary>
        private void UndoRegistration()
        {
            var reg = _lastRegistration;
            if (reg == null) { ShowStatus("되돌릴 등록이 없어요."); return; }
            _lastRegistration = null;
            _detector.Registry.Remove(reg.Card);
            try { CardStore.Delete(reg.Card); } catch (Exception) { }
            _engine.Remove(reg.Added);

            var rest = _unknownCards.ToList();
            _unknownCards.Clear();
            foreach (var ev in reg.Events) _unknownCards.Enqueue(ev);
            foreach (var ev in rest) _unknownCards.Enqueue(ev);

            foreach (var sl in _slots) sl.RefreshCard();
            ShowStatus("마지막 등록을 되돌렸어요. 다시 Ctrl+Shift+칸 번호(또는 0)로 골라 주세요.");
            UpdateRegisterPanel();
        }

        /// <summary>대기 중인 다른 카드 중 방금 등록한 카드와 같은 것은 같이 처리</summary>
        private void ResolveQueuedWith(CardRef saved, Registration reg)
        {
            var rest = _unknownCards.ToList();
            _unknownCards.Clear();
            foreach (var ev in rest)
            {
                if (CardMatcher.Score(saved.Patch.Feature, ev.Patch) >= ExDetector.MatchThreshold)
                {
                    reg.Events.Add(ev);
                    if (saved.StudentId > 0)
                    {
                        var slot = _slots.FirstOrDefault(sl => sl.Student != null && sl.Student.Id == saved.StudentId);
                        if (slot != null) reg.Added.AddRange(_engine.UseEx(slot, ev.Timer ?? _now ?? 0, TargetText(ev, slot.Student), TargetImages(ev, slot.Student), TargetIds(ev, slot.Student)));
                    }
                }
                else _unknownCards.Enqueue(ev);
            }
        }

        private void UpdateRegisterPanel()
        {
            if (_unknownCards.Count == 0)
            {
                RegisterPanel.Visibility = Visibility.Collapsed;
                return;
            }
            var p = _unknownCards.Peek().Patch;
            RegisterImage.Source = p.Bgr != null
                ? BitmapSource.Create(CardPatch.W, CardPatch.H, 96, 96, PixelFormats.Bgr24, null, p.Bgr, CardPatch.W * 3)
                : BitmapSource.Create(CardPatch.W, CardPatch.H, 96, 96, PixelFormats.Gray8, null, p.Lum, CardPatch.W);
            RegisterCount.Text = _unknownCards.Count > 1 ? "등록 대기 " + _unknownCards.Count + "장" : "";
            RegisterPanel.Visibility = Visibility.Visible;
        }

        /// <summary>EX 감지 판단 과정을 logs 폴더에 기록 (문제 확인용)</summary>
        private void WriteLog(string message)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "ex_" + DateTime.Now.ToString("yyyyMMdd") + ".txt"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine);
            }
            catch (Exception) { }
        }

        private void ShowStatus(string message)
        {
            _statusMessage = message;
            _statusUntil = DateTime.Now.AddSeconds(3);
        }

        private void SaveCapture()
        {
            try
            {
                string dir = _screen.SaveDebugCapture();
                ShowStatus("화면을 저장했어요: " + dir);
            }
            catch (Exception ex)
            {
                ShowStatus("화면 저장 실패: " + ex.Message);
            }
        }

        private void ToggleRecording()
        {
            if (_recorder.IsRecording) _recorder.Stop();
            else _recorder.Start();
        }

        private void ApplyMode()
        {
            ModeButton.Content = _testMode ? "화면 모드로" : "테스트 모드로";
            SourceText.Text = _testMode ? "  테스트 타이머 " : "  보스 타이머(화면) ";
            PauseButton.IsEnabled = _testMode;
            RestartButton.IsEnabled = _testMode;
            _engine.Clear();
            _now = null;
        }

        private void RestartTest()
        {
            _testClock.Restart();
            _engine.Clear();
        }

        private void ToggleVisible()
        {
            Visibility = Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible;
        }

        private void ExButton_Click(object sender, RoutedEventArgs e)
        {
            var slot = ((Button)sender).Tag as BufferSlot;
            if (slot != null) UseEx(slot);
        }

        private void ModeButton_Click(object sender, RoutedEventArgs e)
        {
            _testMode = !_testMode;
            ApplyMode();
        }

        private void PauseButton_Click(object sender, RoutedEventArgs e) { _testClock.TogglePause(); }
        private void RestartButton_Click(object sender, RoutedEventArgs e) { RestartTest(); }

        /// <summary>
        /// 보스에게 거는 디버프인데 실제로는 쫄몹(얼음 기둥 등)을 찍었는지 확인.
        /// 카드를 고르는 동안 마지막 마우스 위치 근처에 필드용 작은 빨간 체력바가 있으면 쫄몹 (보스는 필드에 체력바가 없음)
        /// </summary>
        private void CheckMobTarget(List<ActiveBuff> added)
        {
            if (added == null || _testMode) return;
            // 보스에게 거는 디버프, 적 1인을 지정하는 버프(네루(교복) 대결 등)
            var debuffs = added.Where(a => (a.IsDebuff && a.Def.Target == "보스") || a.Def.Target.Contains("적 1인")).ToList();
            if (debuffs.Count == 0) return;
            if (_selCursor == null || (DateTime.Now - _selCursorAt).TotalSeconds > 3) return;
            var cur = _selCursor.Value;
            var client = GameWindow.Client;
            if (!client.Contains(cur)) return;   // 게임 화면 밖(키보드로 썼거나 마우스가 다른 곳)
            var cards = GameWindow.MapOuter(new System.Drawing.Rectangle(ExDetector.RegionX, ExDetector.RegionY - 120, ExDetector.RegionW + 300, ExDetector.RegionH + 200), 1.0);
            if (cards.Contains(cur)) return;     // 카드 위에 그대로 있음 = 대상을 찍지 않음(자동 대상)
            Task.Run(() => FieldBars.NearTarget(cur.X, cur.Y)).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result == null) return;
                foreach (var d in debuffs)
                {
                    if (!_engine.Active.Contains(d)) continue;
                    d.MobBar = t.Result.Value; d.MobMiss = 0;
                    d.TargetText = "쫄몹";
                }
                WriteLog("  → 조준한 곳(" + cur.X + "," + cur.Y + ") 근처에 쫄몹 체력바 → 대상: 쫄몹");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>쫄몹에 건 디버프: 그 쫄몹 체력바가 사라지면(처치) 목록에서 지운다. 약 0.5초마다, 타이머가 흐를 때만(일시정지 중엔 안 봄)</summary>
        private void TrackMobDebuffs()
        {
            var list = _engine.Active.Where(a => a.MobBar.HasValue).ToList();
            if (list.Count == 0 || !_now.HasValue) return;
            bool moving = _mobCheckClock.HasValue && Math.Abs(_mobCheckClock.Value - _now.Value) > 0.01;
            _mobCheckClock = _now;
            if (!moving) return;
            foreach (var d in list)
            {
                var found = FieldBars.Follow(d.MobBar.Value);
                if (found.HasValue) { d.MobBar = found; d.MobMiss = 0; continue; }
                if (++d.MobMiss >= 4)
                {
                    WriteLog("쫄몹 체력바가 사라짐 → " + d.Label + " 디버프 지움");
                    _engine.Remove(new[] { d });
                }
            }
        }

        /// <summary>새 전투 시작: 표시 중인 버프와 EX 감지 상태를 모두 지운다</summary>
        private void ResetBattle()
        {
            _engine.Clear();
            _detector.Reset();
            _seenThisBattle.Clear();
        }

        private bool _simple;
        private static string SimpleFlagPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuffTimer", "simple_mode"); }
        }

        /// <summary>간단 모드: 시계 + 남은 버프(시간·대상)만 남기고 나머지는 숨긴다</summary>
        private void SetSimpleMode(bool on)
        {
            _simple = on;
            var full = on ? Visibility.Collapsed : Visibility.Visible;
            foreach (var el in new FrameworkElement[] { AutoNotice, CardRow, TeamText, FormationLabel, SlotList, HelpText, ActiveHeader,
                                                        ModeButton, PauseButton, RestartButton })
                el.Visibility = full;
            SimpleButton.Content = on ? "전체 보기" : "간단 모드";
            StatusText.Width = on ? 480 : 800;
            try
            {
                if (on) { Directory.CreateDirectory(Path.GetDirectoryName(SimpleFlagPath)); File.WriteAllText(SimpleFlagPath, "1"); }
                else if (File.Exists(SimpleFlagPath)) File.Delete(SimpleFlagPath);
            }
            catch (Exception) { }
        }

        private void SimpleButton_Click(object sender, RoutedEventArgs e) { SetSimpleMode(!_simple); }

        private void ResetBuffs_Click(object sender, RoutedEventArgs e)
        {
            WriteLog("버프 리셋 버튼 → 초기화");
            ResetBattle();
            ShowStatus("버프·디버프를 모두 지웠어요.");
        }
        private void CloseButton_Click(object sender, RoutedEventArgs e) { Close(); }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            _tick.Stop();
            if (_hotKeys != null) _hotKeys.Dispose();
            _recorder.Stop();
            _screen.Dispose();
            _cardScreen.Dispose();
            _formation.Dispose();
        }
    }
}
