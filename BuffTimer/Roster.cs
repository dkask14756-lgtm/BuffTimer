using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BuffTimer
{
    /// <summary>전체 학생 명단 1명 (버퍼가 아닌 학생도 포함)</summary>
    public class RosterEntry
    {
        public int Id;
        public string Name;
        public string Role;    // DamageDealer / Tanker / Supporter / Healer / Vehicle
        public bool IsStriker; // Main = 스트라이커, Support = 스페셜
        public string Position; // Front / Middle / Back
        public bool InKorea = true;          // 한국(글로벌) 서버에 나온 학생
        public int[] ExCosts = new int[0];   // EX 코스트 (5레벨). EX가 바뀌는 학생은 여러 개 (예: 이부키(수영복) 0/3)
        public bool IsDealer { get { return Role == "DamageDealer"; } }
        public string RoleText
        {
            get
            {
                switch (Role)
                {
                    case "DamageDealer": return "딜러";
                    case "Tanker": return "탱커";
                    case "Supporter": return "서포터";
                    case "Healer": return "힐러";
                    case "Vehicle": return "T.S";
                    default: return Role;
                }
            }
        }
    }

    public static class Roster
    {
        public static List<RosterEntry> Load(string path)
        {
            return Load(File.ReadAllLines(path, Encoding.UTF8));
        }

        public static List<RosterEntry> Load(string[] lines)
        {
            var list = new List<RosterEntry>();
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var c = lines[i].Split('\t');
                list.Add(new RosterEntry
                {
                    Id = int.Parse(c[0], CultureInfo.InvariantCulture),
                    Name = c[1],
                    Role = c.Length > 2 ? c[2] : "",
                    IsStriker = c.Length > 3 && c[3] == "Main",
                    Position = c.Length > 4 ? c[4] : "",
                    InKorea = c.Length <= 6 || c[6] == "1",
                    ExCosts = c.Length > 5 && c[5].Length > 0 ? Array.ConvertAll(c[5].Split('/'), v => int.Parse(v, CultureInfo.InvariantCulture)) : new int[0]
                });
            }
            return list;
        }
    }
}
