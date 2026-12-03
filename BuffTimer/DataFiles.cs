using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace BuffTimer
{
    /// <summary>
    /// Data 폴더의 tsv 읽기. exe 옆 Data 폴더에 있으면 그 파일을(직접 고친 데이터 우선),
    /// 없으면 exe 안에 같이 넣어 둔 데이터를 쓴다. → exe 파일 하나만 받아도 실행됨.
    /// </summary>
    public static class DataFiles
    {
        public static string[] ReadLines(string fileName)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", fileName);
            if (File.Exists(path)) return File.ReadAllLines(path, Encoding.UTF8);
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream("BuffTimer.Data." + fileName))
            {
                if (s == null) throw new FileNotFoundException("데이터 파일이 없어요: " + path);
                using (var r = new StreamReader(s, Encoding.UTF8))
                {
                    var lines = new List<string>();
                    string line;
                    while ((line = r.ReadLine()) != null) lines.Add(line);
                    return lines.ToArray();
                }
            }
        }
    }
}
