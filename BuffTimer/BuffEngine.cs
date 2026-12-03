using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace BuffTimer
{
    /// <summary>계산기에 등록된 버퍼 1칸</summary>
    public class BufferSlot : INotifyPropertyChanged
    {
        private StudentBuffs _student;
        private bool _weapon2Star;
        private int _level = 10;

        public int Index { get; set; }

        public StudentBuffs Student
        {
            get { return _student; }
            set { _student = value; Changed("Student"); Changed("CanSetLevel"); Changed("CanSetWeapon"); RefreshCard(); }
        }

        /// <summary>전무 2성 이상인지 (2단계 이후에는 출격 화면에서 자동 인식)</summary>
        public bool Weapon2Star
        {
            get { return _weapon2Star; }
            set { _weapon2Star = value; Changed("Weapon2Star"); Changed("CanSetLevel"); }
        }

        /// <summary>강화스킬 레벨 1~10 (10 = M, 기본값)</summary>
        public int Level
        {
            get { return _level; }
            set { _level = Math.Max(1, Math.Min(10, value)); Changed("Level"); }
        }

        /// <summary>학생 ID로 카드 등록 여부를 알려주는 함수 (MainWindow가 넣어 줌)</summary>
        public static Func<int, bool> CardLookup;

        public string CardText
        {
            get
            {
                if (_student == null) return "";
                return CardLookup != null && CardLookup(_student.Id) ? "카드 등록됨" : "카드 미등록";
            }
        }

        public void RefreshCard() { Changed("CardText"); }

        /// <summary>전무 2성 체크는 모든 학생에게 표시 (버퍼가 아니어도 출격 화면 파란 별로 체크)</summary>
        public bool CanSetWeapon { get { return _student != null; } }
        /// <summary>강화스킬 레벨(유지력)은 전무 2성 강화스킬이 유지력인 버퍼만</summary>
        public bool CanSetLevel { get { return _student != null && _student.HasExtendDuration && _weapon2Star; } }

        /// <summary>이 학생에게 적용되는 이로운 효과 유지력</summary>
        public int ExtendDuration
        {
            get { return CanSetLevel ? BuffData.ExtendDurationByLevel[_level - 1] : 0; }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>지금 돌고 있는 버프 1줄</summary>
    public class ActiveBuff : INotifyPropertyChanged
    {
        public BuffDef Def { get; set; }
        public string Label { get; set; }
        private string _targetText;
        public string TargetText
        {
            get { return _targetText; }
            set { _targetText = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("TargetText")); }
        }
        /// <summary>쫄몹에 건 디버프면 그 쫄몹 체력바(실제 화면 좌표). 체력바가 사라지면 목록에서 지운다</summary>
        public System.Drawing.Rectangle? MobBar { get; set; }
        public int MobMiss { get; set; }
        /// <summary>머리 위 초상화에서 읽은 대상 그림들 (WPF ImageSource 목록). 없으면 null</summary>
        private System.Collections.IList _targetImages;
        public System.Collections.IList TargetImages
        {
            get { return _targetImages; }
            set { _targetImages = value; var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("TargetImages")); }
        }
        /// <summary>대상 학생 Id (TargetImages와 같은 순서, 누군지 모르면 -1). 대상을 모르면 null</summary>
        public List<int> TargetIds { get; set; }
        public bool IsDebuff { get; set; }
        /// <summary>EX를 사용한 순간의 보스 타이머(초)</summary>
        public double UsedAt { get; set; }
        /// <summary>버프가 끝나는 보스 타이머(초). 타이머는 줄어드는 방향</summary>
        public double EndsAt { get; set; }
        /// <summary>유지력까지 반영한 버프 지속시간(초)</summary>
        public double Duration { get; set; }

        private double _remaining;
        /// <summary>버프 적용(ApplyFrame) 전에는 전체 지속시간에서 멈춰 있다가, 적용되는 순간부터 줄어든다.</summary>
        public double Remaining
        {
            get { return _remaining; }
            set
            {
                _remaining = Math.Min(value, Duration);
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs("RemainingText"));
            }
        }

        public string RemainingText
        {
            get { return Math.Max(0, _remaining).ToString("0.00", CultureInfo.InvariantCulture) + "s"; }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class BuffEngine
    {
        public ObservableCollection<ActiveBuff> Active { get; private set; }
        private double _lastClock = double.NaN;

        public BuffEngine()
        {
            Active = new ObservableCollection<ActiveBuff>();
        }

        /// <summary>
        /// 버프 지속시간 = 기본 지속 × (1 + 유지력 / 10000)
        /// 종료 시각 = 사용 시 타이머 − ApplyFrame / 30 − 버프 지속시간
        /// </summary>
        public static double ComputeDuration(BuffDef def, int extendDuration)
        {
            return def.DurationSec * (1.0 + extendDuration / 10000.0);
        }

        public static double ComputeEndsAt(double usedAt, BuffDef def, int extendDuration)
        {
            return usedAt - def.ApplyFrame / BuffData.FramesPerSecond - ComputeDuration(def, extendDuration);
        }

        /// <summary>EX 사용. 같은 학생의 기존 버프는 지우고 맨 아래(사용 순서)에 새로 넣는다.</summary>
        public List<ActiveBuff> UseEx(BufferSlot slot, double clock, string targetText, System.Collections.IList targetImages = null, List<int> targetIds = null)
        {
            var added = new List<ActiveBuff>();
            if (slot == null || slot.Student == null) return added;
            var s = slot.Student;
            // 네루(교복) 대결처럼, 걸려 있는 동안 EX가 다른 스킬로 바뀌는 학생은 그동안 쓴 EX로 다시 걸지 않는다
            if (s.Buffs.Any(d => d.Note != null && d.Note.Contains("진행 중에는 다시 걸지 않음"))
                && Active.Any(a => a.Def.StudentId == s.Id && a.Remaining > 0))
                return added;
            // 같은 학생의 이전 버프: 대상이 다른 사람이면 그대로 둔다 (예: 나기사(수영복)을 오토기에게, 다음엔 아리스에게 → 두 줄)
            // 대상이 겹치는 사람만 새 버프로 바뀌고, 대상을 모르면 예전처럼 새 버프로 덮어쓴다
            bool newKnown = targetIds != null && targetIds.Count > 0 && targetIds.All(i => i > 0);
            foreach (var old in Active.Where(a => a.Def.StudentId == s.Id).ToList())
            {
                bool oldKnown = old.TargetIds != null && old.TargetIds.Count > 0 && old.TargetIds.All(i => i > 0);
                if (!old.IsDebuff && newKnown && oldKnown)
                {
                    var keepIdx = Enumerable.Range(0, old.TargetIds.Count).Where(i => !targetIds.Contains(old.TargetIds[i])).ToList();
                    if (keepIdx.Count > 0)
                    {
                        if (keepIdx.Count < old.TargetIds.Count)
                        {
                            var imgs = old.TargetImages;
                            old.TargetIds = keepIdx.Select(i => old.TargetIds[i]).ToList();
                            if (imgs != null)
                            {
                                var list = new List<object>();
                                foreach (var i in keepIdx) if (i < imgs.Count) list.Add(imgs[i]);
                                old.TargetImages = list;
                            }
                        }
                        continue;
                    }
                }
                Active.Remove(old);
            }

            foreach (var def in s.Buffs)
            {
                var a = new ActiveBuff
                {
                    Def = def,
                    Label = (s.Buffs.Count > 1 ? s.Name + " (" + def.Effects + ")" : s.Name) + (def.IsDebuff ? " [디버프]" : ""),
                    TargetText = def.IsDebuff ? def.Target : (targetText ?? def.Target),
                    TargetImages = def.IsDebuff ? null : targetImages,
                    TargetIds = def.IsDebuff || targetIds == null ? null : new List<int>(targetIds),
                    IsDebuff = def.IsDebuff,
                    UsedAt = clock,
                    Duration = ComputeDuration(def, def.UsesExtend ? slot.ExtendDuration : 0),
                    EndsAt = ComputeEndsAt(clock, def, def.UsesExtend ? slot.ExtendDuration : 0)
                };
                a.Remaining = clock - a.EndsAt;
                Active.Add(a);
                added.Add(a);
            }
            return added;
        }

        public void Remove(IEnumerable<ActiveBuff> items)
        {
            foreach (var a in items) Active.Remove(a);
        }

        /// <summary>매 프레임 호출. 타이머가 거꾸로(위로) 뛰면 다시하기로 보고 버프만 초기화.</summary>
        public void Update(double clock)
        {
            if (!double.IsNaN(_lastClock) && clock > _lastClock + 0.5)
                Active.Clear();
            _lastClock = clock;

            foreach (var a in Active.ToList())
            {
                a.Remaining = clock - a.EndsAt;
                if (a.Remaining <= 0) Active.Remove(a);
            }
        }

        public void Clear()
        {
            Active.Clear();
            _lastClock = double.NaN;
        }
    }
}
