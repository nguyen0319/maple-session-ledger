using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal sealed class MonsterTrack
{
    public int Id;
    public string Name;
    public Rectangle Nameplate;
    public DateTime LastSeenUtc;
    public DateTime MatchedUtc;
    public bool KillCounted;
}

internal sealed class LedgerEvent
{
    public string type, name, map, utc, detail, confidence;
    public int? x, y;
}

internal sealed class LootLine
{
    public string type, text;
}

internal sealed class ScreenPixels
{
    readonly byte[] pixels;
    readonly int stride;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public ScreenPixels(Bitmap image)
    {
        Width = image.Width;
        Height = image.Height;
        var data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly,
                                  PixelFormat.Format32bppRgb);
        try
        {
            stride = Math.Abs(data.Stride);
            pixels = new byte[stride * Height];
            for (int y = 0; y < Height; y++)
            {
                int sourceRow = data.Stride >= 0 ? y : Height - 1 - y;
                Marshal.Copy(IntPtr.Add(data.Scan0, sourceRow * data.Stride), pixels, y * stride, stride);
            }
        }
        finally
        {
            image.UnlockBits(data);
        }
    }

    public int ColorDifference(int x, int y, byte r, byte g, byte b)
    {
        int i = y * stride + x * 4;
        if (i < 0 || i + 2 >= pixels.Length)
            return int.MaxValue;
        return Math.Abs(pixels[i + 2] - r) + Math.Abs(pixels[i + 1] - g) + Math.Abs(pixels[i] - b);
    }
}

internal static class LootParser
{
    static readonly Regex Meso = new Regex(@"\bmeso(?:s)?\b", RegexOptions.IgnoreCase);
    static readonly Regex Item = new Regex(@"\b(item|received|obtained|picked\s+up|picked|drop|loot)\b",
                                          RegexOptions.IgnoreCase);

    public static List<LootLine> Parse(string raw)
    {
        var result = new List<LootLine>();
        foreach (string line in (raw ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string text = Regex.Replace(line.Trim(), @"\s+", " ");
            if (text.Length < 3 || text.Length > 180)
                continue;
            string kind = Meso.IsMatch(text) ? "Meso pickup" : Item.IsMatch(text) ? "Item pickup" : null;
            if (kind != null)
                result.Add(new LootLine { type = kind, text = text });
        }
        return result;
    }
}

internal sealed class DeathAnimationLibrary : IDisposable
{
    sealed class PixelSample
    {
        public int x, y;
        public byte r, g, b;
    }
    sealed class Template : IDisposable
    {
        public string Name;
        public int Width, Height;
        public List<PixelSample> Samples;
        public void Dispose() { }
    }
    readonly List<Template> templates = new List<Template>();
    public int Count { get { return templates.Count; } }
    public string Folder { get; private set; }

    public static DeathAnimationLibrary Load(string folder, IEnumerable<string> names)
    {
        var library = new DeathAnimationLibrary { Folder = folder ?? "" };
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return library;
        string[] directories;
        try
        {
            directories = Directory.GetDirectories(folder);
        }
        catch
        {
            return library;
        }
        foreach (string name in names ?? Enumerable.Empty<string>())
        {
            string directory = directories
                .FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
            if (directory == null)
                continue;
            string[] paths;
            try
            {
                paths = Directory.GetFiles(directory, "*.png");
            }
            catch
            {
                continue;
            }
            foreach (string path in paths.Where(p => Path.GetFileNameWithoutExtension(p)
                                                       .StartsWith("die", StringComparison.OrdinalIgnoreCase))
                                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                                         .Take(12))
            {
                if (library.templates.Count >= 600)
                    return library;
                try
                {
                    using (var image = new Bitmap(path))
                    {
                        if (image.Width < 8 || image.Height < 8 || image.Width > 1200 || image.Height > 1200)
                            continue;
                        var t = BuildTemplate(image, name);
                        if (t.Samples.Count >= 24)
                            library.templates.Add(t);
                    }
                }
                catch
                {
                    // A bad or unsupported local image should not prevent the session from starting.
                }
            }
        }
        return library;
    }

    static Template BuildTemplate(Bitmap image, string name)
    {
        var samples = new List<PixelSample>();
        int stride = Math.Max(1, Math.Max(image.Width, image.Height) / 18);
        for (int y = 0; y < image.Height; y += stride)
            for (int x = 0; x < image.Width; x += stride)
            {
                Color c = image.GetPixel(x, y);
                if (c.A >= 160)
                    samples.Add(new PixelSample { x = x, y = y, r = c.R, g = c.G, b = c.B });
            }
        if (samples.Count > 240)
            samples = samples.Where((p, i) => i % (int)Math.Ceiling(samples.Count / 240.0) == 0).ToList();
        return new Template { Name = name, Width = image.Width, Height = image.Height, Samples = samples };
    }

    bool Similar(ScreenPixels pixels, Template t, int x, int y, out double confidence)
    {
        int matched = 0;
        foreach (var p in t.Samples)
            if (pixels.ColorDifference(x + p.x, y + p.y, p.r, p.g, p.b) <= 54)
                matched++;
        confidence = t.Samples.Count == 0 ? 0 : (double)matched / t.Samples.Count;
        return confidence >= 0.90;
    }

    public bool TryMatch(ScreenPixels frame, MonsterTrack track, out double confidence, out Point hit)
    {
        confidence = 0;
        hit = Point.Empty;
        if (track == null || track.Nameplate.Width <= 0)
            return false;
        var relevant = templates.Where(t => string.Equals(t.Name, track.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (relevant.Count == 0)
            return false;
        int cx = track.Nameplate.Left + track.Nameplate.Width / 2;
        int left = Math.Max(0, cx - 100);
        int right = Math.Min(frame.Width, cx + 101);
        int top = Math.Max(0, track.Nameplate.Top - 70);
        int bottom = Math.Min(frame.Height, track.Nameplate.Bottom + 170);
        foreach (var t in relevant)
        {
            int minX = Math.Max(left, cx - t.Width / 2 - 50);
            int maxX = Math.Min(right - t.Width, cx - t.Width / 2 + 50);
            int minY = Math.Max(top, track.Nameplate.Bottom - t.Height / 3);
            int maxY = Math.Min(bottom - t.Height, track.Nameplate.Bottom + 65);
            for (int y = minY; y <= maxY; y += 6)
                for (int x = minX; x <= maxX; x += 6)
                {
                    double score;
                    if (Similar(frame, t, x, y, out score) && score > confidence)
                    {
                        confidence = score;
                        hit = new Point(x + t.Width / 2, y + t.Height / 2);
                    }
                }
        }
        return confidence >= 0.90;
    }

    public void Dispose()
    {
        foreach (var t in templates)
            t.Dispose();
        templates.Clear();
    }
}
