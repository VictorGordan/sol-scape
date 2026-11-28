using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Sources;

namespace SolScape.Engine
{
    /// <summary>
    /// Small whole-disk pictures for the settings preview, cached in %LOCALAPPDATA%\SolScape\cache. Only fetched
    /// while the settings window is open, and only when missing or older than <see cref="MaxAge"/>; the bitmaps are
    /// released when the window closes.
    /// </summary>
    internal sealed class ThumbnailStore
    {
        private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(90);

        private readonly Control _invoker;
        private readonly Dictionary<string, Bitmap> _images = new Dictionary<string, Bitmap>();
        private readonly HashSet<string> _fetching = new HashSet<string>();

        /// <summary>A thumbnail arrived (UI thread).</summary>
        public event Action Changed;

        public ThumbnailStore(Control invoker)
        {
            _invoker = invoker;
        }

        private static string FileFor(string key) => Path.Combine(Paths.CacheDir, key + ".thumb");

        /// <summary>The cached picture for a source key, or null. UI thread.</summary>
        public Bitmap Get(string key)
        {
            if (_images.TryGetValue(key, out var bmp)) return bmp;
            bmp = null;
            string file = FileFor(key);
            if (File.Exists(file))
            {
                try
                {
                    using (var fs = File.OpenRead(file))
                    using (var img = Image.FromStream(fs, false, true))
                        bmp = new Bitmap(img);
                }
                catch (Exception) { bmp = null; }
            }
            _images[key] = bmp;
            return bmp;
        }

        /// <summary>Fetches missing or stale thumbnails in the background. UI thread.</summary>
        public void RefreshIfStale(IEnumerable<string> keys)
        {
            var stale = keys.Distinct().Where(k => ImageSource.ForKey(k) != null && !_fetching.Contains(k)).Where(k =>
            {
                var f = new FileInfo(FileFor(k));
                return !f.Exists || DateTime.UtcNow - f.LastWriteTimeUtc > MaxAge;
            }).ToList();
            if (stale.Count == 0) return;
            foreach (var k in stale) _fetching.Add(k);

            var t = new Thread(() => Fetch(stale)) { IsBackground = true, Name = "SolScape thumbnails", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        private void Fetch(List<string> keys)
        {
            var done = new List<string>();
            try
            {
                using (var http = new SecureHttp())
                {
                    foreach (var key in keys)
                    {
                        try
                        {
                            var src = ImageSource.ForKey(key);
                            var bytes = src.FetchThumbnail(http, src.FetchLatest(http));
                            Directory.CreateDirectory(Paths.CacheDir);
                            string file = FileFor(key), tmp = file + ".tmp";
                            File.WriteAllBytes(tmp, bytes);
                            if (File.Exists(file)) File.Delete(file);
                            File.Move(tmp, file);
                            done.Add(key);
                        }
                        catch (Exception ex) when (ex is SourceException || ex is IOException) { /* the preview just stays as it was */ }
                    }
                }
            }
            catch (Exception ex) { Program.LogError(ex); }

            try
            {
                _invoker.BeginInvoke(new Action(() =>
                {
                    foreach (var k in keys) _fetching.Remove(k);
                    foreach (var k in done)
                    {
                        if (_images.TryGetValue(k, out var old)) old?.Dispose();
                        _images.Remove(k);
                    }
                    if (done.Count > 0) Changed?.Invoke();
                }));
            }
            catch (InvalidOperationException) { /* shutting down */ }
        }

        /// <summary>Frees the bitmaps (the settings window closed). UI thread.</summary>
        public void Release()
        {
            foreach (var b in _images.Values) b?.Dispose();
            _images.Clear();
        }
    }
}
