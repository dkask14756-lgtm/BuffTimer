using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BuffTimer
{
    /// <summary>
    /// 학생별 전무 2성 체크와 강화스킬 레벨을 기억한다. (%LocalAppData%\BuffTimer\students.tsv)
    /// 학생이 칸에 자동으로 들어올 때 마지막 설정을 그대로 불러온다.
    /// </summary>
    public class StudentSettings
    {
        private readonly Dictionary<int, int[]> _map = new Dictionary<int, int[]>(); // id → [전무2성(0/1), 레벨]

        private static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuffTimer", "students.tsv"); }
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var c = line.Split('\t');
                    int id, w, lv;
                    if (c.Length >= 3 && int.TryParse(c[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id)
                        && int.TryParse(c[1], out w) && int.TryParse(c[2], out lv))
                        _map[id] = new[] { w, lv };
                }
            }
            catch (Exception) { }
        }

        public void Apply(BufferSlot slot)
        {
            int[] v;
            if (slot.Student == null) return;
            if (_map.TryGetValue(slot.Student.Id, out v))
            {
                slot.Weapon2Star = v[0] == 1;
                slot.Level = v[1];
            }
            else
            {
                // 처음 보는 학생: 기본값 (전무 2성 O, 강화스킬 M). 아니면 유저가 해제/수정하고, 그 설정을 기억
                slot.Weapon2Star = slot.Student.HasExtendDuration;
                slot.Level = 10;
            }
        }

        public void Remember(BufferSlot slot)
        {
            if (slot.Student == null) return;
            _map[slot.Student.Id] = new[] { slot.Weapon2Star ? 1 : 0, slot.Level };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                foreach (var kv in _map) sb.Append(kv.Key).Append('\t').Append(kv.Value[0]).Append('\t').Append(kv.Value[1]).Append('\n');
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception) { }
        }
    }
}
