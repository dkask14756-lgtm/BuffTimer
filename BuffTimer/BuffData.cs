using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BuffTimer
{
    /// <summary>EX 스킬 버프 1줄 (데이터테이블의 한 줄)</summary>
    public class BuffDef
    {
        public int StudentId;
        public string StudentName;
        public string Effects;
        public string Target;
        public double DurationSec;
        public int ApplyFrame;
        public string Note;
        /// <summary>적에게 거는 디버프 (대상: 보스 / 범위 내 적)</summary>
        public bool IsDebuff;
        /// <summary>이 줄에 전무 2성 유지력(버프: 이로운 효과, 디버프: 해로운 효과)이 붙는지</summary>
        public bool UsesExtend;
    }

    /// <summary>학생 1명이 가진 EX 버프 목록 (아스나만 2줄)</summary>
    public class StudentBuffs
    {
        public int Id;
        public string Name;
        public bool HasExtendDuration;
        /// <summary>EX 코스트 (5레벨 기준)</summary>
        public int ExCost;
        public List<BuffDef> Buffs = new List<BuffDef>();

        public override string ToString() { return Name; }

        public static StudentBuffs FindById(List<StudentBuffs> list, int id)
        {
            foreach (var s in list) if (s.Id == id) return s;
            return null;
        }
    }

    public static class BuffData
    {
        /// <summary>전무 2성 강화스킬의 이로운 효과 유지력 (Lv1 ~ Lv10)</summary>
        public static readonly int[] ExtendDurationByLevel = { 1000, 1050, 1100, 1300, 1350, 1400, 1600, 1650, 1700, 1900 };

        public const double FramesPerSecond = 30.0;

        public static List<StudentBuffs> Load(string path)
        {
            return Load(File.ReadAllLines(path, Encoding.UTF8));
        }

        public static List<StudentBuffs> Load(string[] lines)
        {
            var students = new Dictionary<int, StudentBuffs>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var c = lines[i].Split('\t');
                var def = new BuffDef
                {
                    StudentId = int.Parse(c[0], CultureInfo.InvariantCulture),
                    StudentName = c[1],
                    Effects = c[2],
                    Target = c[3],
                    DurationSec = double.Parse(c[4], CultureInfo.InvariantCulture),
                    ApplyFrame = int.Parse(c[5], CultureInfo.InvariantCulture),
                    Note = c.Length > 7 ? c[7] : "",
                    IsDebuff = c.Length > 9 && c[9] == "Debuff",
                    UsesExtend = c[6] == "1"
                };
                StudentBuffs s;
                if (!students.TryGetValue(def.StudentId, out s))
                {
                    s = new StudentBuffs { Id = def.StudentId, Name = def.StudentName, HasExtendDuration = c[6] == "1" };
                    int cost;
                    if (c.Length > 8 && int.TryParse(c[8], out cost)) s.ExCost = cost;
                    students.Add(s.Id, s);
                }
                if (def.UsesExtend) s.HasExtendDuration = true;
                s.Buffs.Add(def);
            }
            return students.Values.OrderBy(s => s.Name, StringComparer.Create(new CultureInfo("ko-KR"), false)).ToList();
        }
    }
}
