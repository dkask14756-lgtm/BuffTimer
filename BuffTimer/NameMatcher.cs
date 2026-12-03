using System;
using System.Collections.Generic;
using System.Text;

namespace BuffTimer
{
    /// <summary>
    /// 문자 인식 결과를 학생 이름과 맞춘다.
    /// 글자를 자모(초성·중성·종성)로 나눠서 비교하고, 모양이 비슷해서 자주 헷갈리는 자모(ㄱ/ㅋ, ㅈ/ㅊ, ㅐ/ㅔ, ㅣ/ㅏ 등)는
    /// 틀려도 조금만 감점한다. 예) '기교'→키쿄, '하비기'→히비키, '0삐리(벤드)'→아이리(밴드)
    /// </summary>
    public static class NameMatcher
    {
        /// <summary>한글·낱자모·숫자·세로줄만 남김: "나기사(수영복)" → "나기사수영복"</summary>
        public static string Normalize(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (var ch in s)
                if ((ch >= '가' && ch <= '힣') || char.IsDigit(ch) || (ch >= 'ㄱ' && ch <= 'ㅣ') ||
                    ch == '|' || ch == 'l' || ch == 'I' || ch == '!' || ch == 'O' || ch == 'o')
                    sb.Append(ch);   // 'ㅋ|', '7'(=ㅋ), '0'(=ㅇ)처럼 쪼개거나 바꿔 읽는 경우가 있어서 남김
            return sb.ToString();
        }

        public static StudentBuffs Find(string ocrText, List<StudentBuffs> students)
        {
            return Find(ocrText, students, s => s.Name);
        }

        public static T Find<T>(string ocrText, IEnumerable<T> items, Func<T, string> nameOf, Func<T, bool> filter = null) where T : class
        {
            double d;
            return FindScored(ocrText, items, nameOf, filter, out d);
        }

        /// <summary>
        /// 가장 가까운 학생과 그 거리(0 = 정확히 일치). 확실하지 않으면 null.
        /// 허용 거리: 자모 6개 이하 1.0, 15개 이하 2.0, 그 이상 3.0. 2등과 0.3 이상 차이 나야 함.
        /// </summary>
        public static T FindScored<T>(string ocrText, IEnumerable<T> items, Func<T, string> nameOf, Func<T, bool> filter, out double distance) where T : class
        {
            distance = double.MaxValue;
            var key = Jamo(Normalize(ocrText));
            if (key.Count == 0) return null;
            T best = null;
            double bestD = double.MaxValue, secondD = double.MaxValue;
            foreach (var s in items)
            {
                if (filter != null && !filter(s)) continue;
                double d = Distance(key, Jamo(Normalize(nameOf(s))));
                if (d < bestD) { secondD = bestD; bestD = d; best = s; }
                else if (d < secondD) secondD = d;
            }
            if (best == null) return null;
            double allowed = key.Count <= 6 ? 1.0 : (key.Count <= 15 ? 2.0 : 3.0);
            if (bestD > allowed + 1e-9) return null;
            if (bestD > 0 && secondD - bestD < 0.3) return null;
            distance = bestD;
            return best;
        }

        private const string CompatToCho = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";

        // 초성 번호: ㄱ0 ㄲ1 ㄴ2 ㄷ3 ㄸ4 ㄹ5 ㅁ6 ㅂ7 ㅃ8 ㅅ9 ㅆ10 ㅇ11 ㅈ12 ㅉ13 ㅊ14 ㅋ15 ㅌ16 ㅍ17 ㅎ18
        // 중성 번호(100+): ㅏ0 ㅐ1 ㅑ2 ㅒ3 ㅓ4 ㅔ5 ㅕ6 ㅖ7 ㅗ8 ㅘ9 ㅙ10 ㅚ11 ㅛ12 ㅜ13 ㅝ14 ㅞ15 ㅟ16 ㅠ17 ㅡ18 ㅢ19 ㅣ20
        private static readonly int[][] SimilarCho = {
            new[] { 0, 1, 15 },     // ㄱ ㄲ ㅋ
            new[] { 3, 4, 16 },     // ㄷ ㄸ ㅌ
            new[] { 7, 8, 17 },     // ㅂ ㅃ ㅍ
            new[] { 9, 10 },        // ㅅ ㅆ
            new[] { 12, 13, 14 },   // ㅈ ㅉ ㅊ
        };
        private static readonly int[][] SimilarJung = {
            new[] { 100, 102 },             // ㅏ ㅑ
            new[] { 101, 103, 105, 107 },   // ㅐ ㅒ ㅔ ㅖ
            new[] { 104, 106 },             // ㅓ ㅕ
            new[] { 108, 112 },             // ㅗ ㅛ
            new[] { 113, 117 },             // ㅜ ㅠ
        };
        private static readonly int[][] SemiSimilar = {
            new[] { 120, 100, 101 },        // ㅣ ㅏ ㅐ  (세로획에 작은 가지)
            new[] { 104, 105 },             // ㅓ ㅔ
            new[] { 120, 104 },             // ㅣ ㅓ  ('키'를 '거'로 읽음)
            new[] { 118, 113 },             // ㅡ ㅜ
            new[] { 9, 10, 12, 14 },        // ㅅ ㅆ ㅈ ㅊ  ('츠'를 '스'로 읽음)
        };

        private static double SubCost(int a, int b)
        {
            if (a == b) return 0;
            foreach (var g in SimilarCho) if (Array.IndexOf(g, a) >= 0 && Array.IndexOf(g, b) >= 0) return 0.3;
            foreach (var g in SimilarJung) if (Array.IndexOf(g, a) >= 0 && Array.IndexOf(g, b) >= 0) return 0.3;
            foreach (var g in SemiSimilar) if (Array.IndexOf(g, a) >= 0 && Array.IndexOf(g, b) >= 0) return 0.5;
            return 1;
        }

        private static List<int> Jamo(string s)
        {
            var list = new List<int>();
            foreach (var c in s)
            {
                if (c >= '가' && c <= '힣')
                {
                    int k = c - 0xAC00;
                    list.Add(k / 588);
                    list.Add(100 + (k % 588) / 28);
                    if (k % 28 != 0) list.Add(200 + k % 28);
                }
                else if (c >= 'ㅏ' && c <= 'ㅣ') list.Add(100 + (c - 'ㅏ'));            // 낱모음
                else if (c >= 'ㄱ' && c <= 'ㅎ')
                {
                    int cho = CompatToCho.IndexOf(c);                                // 낱자음 → 초성
                    list.Add(cho >= 0 ? cho : 1000 + c);
                }
                else if (c == '|' || c == 'l' || c == 'I' || c == '!' || c == '1') list.Add(120);   // 세로줄 = ㅣ
                else if (c == '0' || c == 'O' || c == 'o') { list.Add(11); list.Add(100); }   // 동그라미 = '아'의 ㅇ+ㅏ ('아'를 '0\'로 읽음)
                else if (c == '7') { list.Add(15); list.Add(120); }                   // 7 = '키'의 ㅋ+ㅣ
                else list.Add(1000 + c);
            }
            return list;
        }

        private static double Distance(List<int> a, List<int> b)
        {
            var d = new double[a.Count + 1, b.Count + 1];
            for (int i = 0; i <= a.Count; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Count; j++) d[0, j] = j;
            for (int i = 1; i <= a.Count; i++)
                for (int j = 1; j <= b.Count; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + SubCost(a[i - 1], b[j - 1]));
            return d[a.Count, b.Count];
        }
    }
}
