using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using System.Runtime.InteropServices.WindowsRuntime;

internal class GameWindow
{
    public IntPtr Handle;
    public uint Pid;
    public string Title;
    public string ProcessName;
    public override string ToString()
    {
        return string.IsNullOrWhiteSpace(ProcessName) ? Title : Title + "  —  " + ProcessName;
    }
}
internal class OcrToken
{
    public string Text;
    public Rectangle Bounds;
}
internal static class Capture
{
    delegate bool EnumProc(IntPtr h, IntPtr param);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc fn, IntPtr param);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr h, StringBuilder b, int len);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int l, t, r, b;
    }
    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    internal static extern bool SetProcessDPIAware();
    internal static List<GameWindow> Windows()
    {
        var list = new List<GameWindow>();
        var me = System.Diagnostics.Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            uint id;
            GetWindowThreadProcessId(h, out id);
            var b = new StringBuilder(512);
            if (id != me && IsWindowVisible(h) && GetWindowText(h, b, 512) > 0)
            {
                string processName = "";
                try
                {
                    processName = System.Diagnostics.Process.GetProcessById((int)id).ProcessName;
                }
                catch
                {
                }
                list.Add(new GameWindow { Handle = h, Pid = id, Title = b.ToString(), ProcessName = processName });
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }
    internal static Bitmap Frame(GameWindow win)
    {
        uint pid;
        GetWindowThreadProcessId(win.Handle, out pid);
        Rect r;
        if (pid != win.Pid || IsIconic(win.Handle) || !GetClientRect(win.Handle, out r) || r.r <= 0 || r.b <= 0 ||
            r.r > 8192 || r.b > 8192)
            throw new InvalidOperationException("Restore or reselect the game window.");
        var img = new Bitmap(r.r, r.b, PixelFormat.Format32bppRgb);
        try
        {
            using (var g = Graphics.FromImage(img))
            {
                var dc = g.GetHdc();
                try
                {
                    if (!PrintWindow(win.Handle, dc, 3))
                        throw new InvalidOperationException("Window capture was unavailable.");
                }
                finally
                {
                    g.ReleaseHdc(dc);
                }
            }
            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
    }
    internal static async Task<string> Read(Bitmap frame, Rectangle region, OcrEngine engine)
    {
        int scale = Math.Min(Math.Max(1, Math.Min(3, 48 / region.Height)),
                             (int)OcrEngine.MaxImageDimension / Math.Max(region.Width, region.Height));
        if (scale < 1)
            throw new InvalidOperationException("Select a smaller text region.");
        using (var img = new Bitmap(region.Width * scale + 24, region.Height * scale + 24, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(img))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                var bg = frame.GetPixel(region.Left, region.Top);
                g.Clear(bg);
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(frame, new Rectangle(12, 12, region.Width * scale, region.Height * scale), region,
                            GraphicsUnit.Pixel);
            }
            var data =
                img.LockBits(new Rectangle(Point.Empty, img.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var pixels = new byte[img.Width * img.Height * 4];
            try
            {
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            finally
            {
                img.UnlockBits(data);
            }
            using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                                                                    img.Width, img.Height, BitmapAlphaMode.Ignore))
            {
                var result = await engine.RecognizeAsync(bitmap);
                return result.Text.Trim();
            }
        }
    }
    internal static async Task<List<OcrToken>> ReadWords(Bitmap frame, Rectangle region, OcrEngine engine)
    {
        if (region.Width < 1 || region.Height < 1 || !new Rectangle(Point.Empty, frame.Size).Contains(region))
            throw new InvalidOperationException("Select a valid monster scan area.");
        int scale = Math.Min(3, (int)OcrEngine.MaxImageDimension / Math.Max(region.Width, region.Height));
        if (scale < 1)
            throw new InvalidOperationException("Select a smaller monster scan area.");
        using (var img = new Bitmap(region.Width * scale + 24, region.Height * scale + 24, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(img))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.Clear(frame.GetPixel(region.Left, region.Top));
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(frame, new Rectangle(12, 12, region.Width * scale, region.Height * scale), region,
                            GraphicsUnit.Pixel);
            }
            var data =
                img.LockBits(new Rectangle(Point.Empty, img.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var pixels = new byte[img.Width * img.Height * 4];
            try
            {
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            finally
            {
                img.UnlockBits(data);
            }
            using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                                                                    img.Width, img.Height, BitmapAlphaMode.Ignore))
            {
                var result = await engine.RecognizeAsync(bitmap);
                var words = new List<OcrToken>();
                foreach (var line in result.Lines)
                {
                    var lineWords = line.Words.ToList();
                    if (lineWords.Count == 0)
                        continue;
                    double leftEdge = lineWords.Min(word => word.BoundingRect.X);
                    double topEdge = lineWords.Min(word => word.BoundingRect.Y);
                    double rightEdge = lineWords.Max(word => word.BoundingRect.X + word.BoundingRect.Width);
                    double bottomEdge = lineWords.Max(word => word.BoundingRect.Y + word.BoundingRect.Height);
                    {
                        var b =
                            new Windows.Foundation.Rect(leftEdge, topEdge, rightEdge - leftEdge, bottomEdge - topEdge);
                        int left = region.Left + (int)Math.Floor((b.X - 12) / scale);
                        int top = region.Top + (int)Math.Floor((b.Y - 12) / scale);
                        int right = region.Left + (int)Math.Ceiling((b.X + b.Width - 12) / scale);
                        int bottom = region.Top + (int)Math.Ceiling((b.Y + b.Height - 12) / scale);
                        var bounds = Rectangle.Intersect(region, Rectangle.FromLTRB(left, top, right, bottom));
                        if (!string.IsNullOrWhiteSpace(line.Text) && bounds.Width > 0 && bounds.Height > 0)
                            words.Add(new OcrToken { Text = line.Text.Trim(), Bounds = bounds });
                    }
                }
                return words;
            }
        }
    }
    internal static bool IsMapleStory(GameWindow window)
    {
        return (!string.IsNullOrEmpty(window.ProcessName) &&
                (window.ProcessName.IndexOf("maplestory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 window.ProcessName.IndexOf("openstory", StringComparison.OrdinalIgnoreCase) >= 0)) ||
               (!string.IsNullOrEmpty(window.Title) &&
                window.Title.IndexOf("maplestory", StringComparison.OrdinalIgnoreCase) >= 0);
    }
    internal static GameWindow FindMapleStory(IList<GameWindow> windows)
    {
        var matches = windows.Where(IsMapleStory).ToList();
        if (matches.Count == 1)
            return matches[0];
        IntPtr foreground = GetForegroundWindow();
        return matches.FirstOrDefault(w => w.Handle == foreground);
    }
}
