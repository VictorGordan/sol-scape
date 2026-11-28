using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SolScape.Core;

namespace SolScape.UI
{
    /// <summary>
    /// The app icon in the current theme's colours, at every size, drawn by <see cref="TrayIcons.Render"/> (the same
    /// composition as assets/icon/solscape.ico). Used for the settings window's title bar, Alt+Tab and taskbar button.
    /// </summary>
    internal static class AppIcon
    {
        private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        private static readonly Dictionary<string, byte[]> Bytes = new Dictionary<string, byte[]>();

        /// <summary>A new Icon for the current theme (the caller owns it).</summary>
        public static Icon Create()
        {
            using (var ms = new MemoryStream(BytesFor(Theme.Current ?? Palette.All[0])))
                return new Icon(ms);
        }

        /// <summary>
        /// The current theme's icon as an .ico file, for the taskbar (which only takes icons from files). Written to
        /// %LOCALAPPDATA%\SolScape\icons\ under a name that changes with its content, so Windows' icon cache can't
        /// show an outdated one. Null on failure.
        /// </summary>
        public static string CurrentFile()
        {
            try
            {
                var p = Theme.Current ?? Palette.All[0];
                byte[] bytes = BytesFor(p);
                string dir = Path.Combine(Paths.LocalDir, "icons");
                string hash;
                using (var sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(bytes), 0, 4).Replace("-", "").ToLowerInvariant();
                string path = Path.Combine(dir, $"{p.Id}-{hash}.ico");
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(dir);
                    foreach (var old in Directory.GetFiles(dir, p.Id + "-*.ico"))
                        try { File.Delete(old); } catch (Exception) { }
                    File.WriteAllBytes(path, bytes);
                }
                return path;
            }
            catch (Exception ex)
            {
                Program.LogError(ex);
                return null;
            }
        }

        private static byte[] BytesFor(Palette p)
        {
            if (!Bytes.TryGetValue(p.Id, out var b)) Bytes[p.Id] = b = Build(p);
            return b;
        }

        /// <summary>
        /// An .ico with classic 32-bit DIB frames (.NET Framework's Icon class misreads PNG frames); only the 256 px
        /// one, used by the shell and never by windows, is PNG, which keeps the file small.
        /// </summary>
        private static byte[] Build(Palette p)
        {
            var frames = new List<byte[]>();
            using (var sun = TrayIcons.LoadSun())
            foreach (int size in Sizes)
                using (var bmp = TrayIcons.Render(p.Accent, p.Bg, size, sun))
                {
                    if (size >= 256)
                        using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); frames.Add(ms.ToArray()); }
                    else
                        frames.Add(ToDib(bmp));
                }

            var outIco = new MemoryStream();
            using (var w = new BinaryWriter(outIco, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)Sizes.Length);
                int offset = 6 + 16 * Sizes.Length;
                for (int i = 0; i < Sizes.Length; i++)
                {
                    byte dim = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]); // 0 = 256
                    w.Write(dim); w.Write(dim);
                    w.Write((byte)0); w.Write((byte)0);     // palette, reserved
                    w.Write((ushort)1); w.Write((ushort)32);
                    w.Write(frames[i].Length); w.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (var f in frames) w.Write(f);
            }
            return outIco.ToArray();
        }

        /// <summary>An .ico frame: BITMAPINFOHEADER (double height), bottom-up BGRA pixels, then an empty AND mask.</summary>
        private static byte[] ToDib(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            int maskStride = ((w + 31) / 32) * 4;
            var ms = new MemoryStream();
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(40); bw.Write(w); bw.Write(h * 2);
                bw.Write((ushort)1); bw.Write((ushort)32);
                bw.Write(0); bw.Write(w * h * 4 + maskStride * h);   // BI_RGB, image size
                bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[w * 4];
                    for (int y = h - 1; y >= 0; y--)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        bw.Write(row);
                    }
                }
                finally { bmp.UnlockBits(data); }
                bw.Write(new byte[maskStride * h]); // alpha decides transparency
                bw.Flush();
                return ms.ToArray();
            }
        }
    }
}
