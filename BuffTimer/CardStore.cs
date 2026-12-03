using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace BuffTimer
{
    /// <summary>
    /// 등록한 카드 그림을 저장하고 불러온다. 파일 이름: 학생ID_이름_시각.png (학생ID 0 = 버퍼 아님)
    /// - 내 등록: %LocalAppData%\BuffTimer\cards (버전을 바꿔도 그대로 유지)
    /// - 함께 배포하는 카드: BuffTimer.exe 옆 cards 폴더 (있으면 같이 불러옴)
    /// </summary>
    public static class CardStore
    {
        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuffTimer", "cards"); }
        }

        public static string BundledFolder
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cards"); }
        }

        public static List<CardRef> LoadAll()
        {
            var list = new List<CardRef>();
            LoadFrom(BundledFolder, list);
            LoadFrom(Folder, list);
            return list;
        }

        private static void LoadFrom(string folder, List<CardRef> list)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.GetFiles(folder, "*.png"))
            {
                try
                {
                    int id;
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (!int.TryParse(name.Split('_')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) continue;
                    var patch = LoadPatch(file);
                    if (patch == null) continue;
                    patch.Prepare();
                    list.Add(new CardRef { StudentId = id, Patch = patch, File = file });
                }
                catch (Exception) { }
            }
        }

        public static CardRef Save(int studentId, string name, CardPatch patch)
        {
            Directory.CreateDirectory(Folder);
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            string file = Path.Combine(Folder, studentId + "_" + name + "_" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".png");
            using (var bmp = new Bitmap(CardPatch.W, CardPatch.H, PixelFormat.Format24bppRgb))
            {
                var data = bmp.LockBits(new Rectangle(0, 0, CardPatch.W, CardPatch.H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                var row = new byte[data.Stride];
                for (int y = 0; y < CardPatch.H; y++)
                {
                    if (patch.Bgr != null)
                        Buffer.BlockCopy(patch.Bgr, y * CardPatch.W * 3, row, 0, CardPatch.W * 3);
                    else
                        for (int x = 0; x < CardPatch.W; x++)
                        {
                            byte v = patch.Lum[y * CardPatch.W + x];
                            row[x * 3] = v; row[x * 3 + 1] = v; row[x * 3 + 2] = v;
                        }
                    Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, data.Stride);
                }
                bmp.UnlockBits(data);
                bmp.Save(file, ImageFormat.Png);
            }
            if (patch.Feature == null) patch.Prepare();
            return new CardRef { StudentId = studentId, Patch = patch, File = file };
        }

        public static void Delete(CardRef card)
        {
            if (card != null && card.File != null && card.File.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) && File.Exists(card.File))
                File.Delete(card.File);
        }

        private static CardPatch LoadPatch(string file)
        {
            using (var bmp = new Bitmap(file))
            {
                if (bmp.Width != CardPatch.W || bmp.Height != CardPatch.H) return null;
                var p = new CardPatch { Bgr = new byte[CardPatch.W * CardPatch.H * 3] };
                var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                var row = new byte[data.Stride];
                for (int y = 0; y < CardPatch.H; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                    Buffer.BlockCopy(row, 0, p.Bgr, y * CardPatch.W * 3, CardPatch.W * 3);
                    for (int x = 0; x < CardPatch.W; x++)
                        p.Lum[y * CardPatch.W + x] = (byte)((row[x * 3 + 2] * 299 + row[x * 3 + 1] * 587 + row[x * 3] * 114 + 500) / 1000);
                }
                bmp.UnlockBits(data);
                return p;
            }
        }
    }

    /// <summary>화면의 카드 영역을 2560x1440 기준 800x300 크기로 캡처</summary>
    public sealed class CardScreen : IDisposable
    {
        private readonly Bitmap _out = new Bitmap(ExDetector.RegionW, ExDetector.RegionH, PixelFormat.Format24bppRgb);
        private byte[] _bytes;
        public int Stride { get; private set; }

        public byte[] Capture()
        {
            // 카드·코스트는 게임 화면 아래쪽에 붙어 있음 (ay=1)
            GameWindow.Capture(new Rectangle(ExDetector.RegionX, ExDetector.RegionY, ExDetector.RegionW, ExDetector.RegionH), 1.0, _out);

            var data = _out.LockBits(new Rectangle(0, 0, _out.Width, _out.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                Stride = data.Stride;
                if (_bytes == null || _bytes.Length != data.Stride * _out.Height) _bytes = new byte[data.Stride * _out.Height];
                Marshal.Copy(data.Scan0, _bytes, 0, _bytes.Length);
            }
            finally { _out.UnlockBits(data); }
            return _bytes;
        }

        public void Dispose()
        {
            _out.Dispose();
        }
    }
}
