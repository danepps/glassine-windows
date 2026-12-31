using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Glassine.App.Automation;

/// <summary>What is on screen, as the compositor left it: backdrops, other windows and all.</summary>
public static partial class Screen
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }

    [LibraryImport("dwmapi")] private static partial int DwmGetWindowAttribute(nint window, uint attribute, out NativeRect value, int size);

    /// <summary>The window's visible frame, without the invisible border Windows puts around it.</summary>
    public static Rectangle FrameOf(nint window)
    {
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(window, 9, out var frame, Marshal.SizeOf<NativeRect>()));
        return Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
    }

    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out NativeRect value);

    [LibraryImport("user32", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>Moves and sizes a window, as Windows does for a reader who drags it.</summary>
    /// <param name="to">All of it, with that border.</param>
    public static void Place(nint window, Rectangle to)
    {
        const uint keepOrder = 0x4, activateNothing = 0x10;
        if (!SetWindowPos(window, 0, to.X, to.Y, to.Width, to.Height, keepOrder | activateNothing)) throw new System.ComponentModel.Win32Exception();
    }

    /// <summary>All of the window, with that border.</summary>
    public static Rectangle WholeOf(nint window) =>
        GetWindowRect(window, out var whole) ? Rectangle.FromLTRB(whole.Left, whole.Top, whole.Right, whole.Bottom) : Rectangle.Empty;

    public static Bitmap Capture(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(picture);
        graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    [LibraryImport("user32", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, uint message, nint wide, nint extra);

    /// <summary>The icon the window has given itself, for its title bar or, large, for Alt+Tab; null if it has none.</summary>
    public static Bitmap? IconOf(nint window, bool large)
    {
        nint handle = SendMessage(window, 0x007F, large ? 1 : 0, 0); // WM_GETICON
        if (handle == 0) return null;
        using var icon = Icon.FromHandle(handle);
        return icon.ToBitmap();
    }

    /// <summary>How much of an area is of a colour, 0 to 1.</summary>
    public static double Share(Bitmap picture, Rectangle area, uint rgb, int tolerance = 4)
    {
        int near = 0;
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (Near(picture.GetPixel(x, y), rgb, tolerance)) near++;
        return near / (double)(area.Width * area.Height);
    }

    [LibraryImport("user32", EntryPoint = "mouse_event")] private static partial void MouseEvent(uint flags, int x, int y, int data, nint extra);
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int index);

    /// <summary>
    /// Moves the pointer as a mouse does, with an event in the input queue.
    /// Setting its position puts it there without one, and XAML need not hear of it.
    /// </summary>
    public static void MovePointer(Point to)
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        static int Part(int at, int of) => (int)((at * 65536L + of - 1) / of);
        MouseEvent(0x0001 | 0x4000 | 0x8000, Part(to.X - left, width), Part(to.Y - top, height), 0, 0); // move, whole desktop, absolute
    }

    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public nint Cursor; public int X, Y; }

    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorInfo(ref CursorInfo info);
    [LibraryImport("user32", EntryPoint = "LoadCursorW")] private static partial nint LoadCursor(nint module, nint name);

    /// <summary>The pointer is the bar shown over text.</summary>
    public static bool PointerIsBeam() => PointerIs(32513);

    /// <summary>The pointer is the hand shown over links.</summary>
    public static bool PointerIsHand() => PointerIs(32649);

    private static bool PointerIs(nint name)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && info.Cursor == LoadCursor(0, name);
    }

    [LibraryImport("user32")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("ntdll")] private static partial int NtQueryInformationProcess(nint process, int what, [Out] nint[] basic, int size, out int written);

    /// <summary>The Start menu has the keys, itself or by its search field.</summary>
    public static bool StartIsInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int front);
        return Process.GetProcessesByName("StartMenuExperienceHost").Concat(Process.GetProcessesByName("SearchHost")).Any(process => process.Id == front);
    }

    /// <summary>Which program has the window in front, and what started it; and the same of wsl.exe, which opens windows of its own on GitHub's machines.</summary>
    public static string InFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int front);
        return string.Join("; ", Process.GetProcessesByName("wsl").Select(process => process.Id).Prepend(front).Select(Lineage));

        static string Lineage(int id)
        {
            List<string> names = [];
            try
            {
                for (; id > 4 && names.Count < 5; id = Parent(id))
                    using (var process = Process.GetProcessById(id)) names.Add(process.ProcessName);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                names.Add("one that has gone or is not to be seen");
            }
            return names.Count == 0 ? "nothing" : string.Join(", from ", names);
        }

        static int Parent(int id)
        {
            using var process = Process.GetProcessById(id);
            nint[] basic = new nint[6];
            return NtQueryInformationProcess(process.Handle, 0, basic, basic.Length * nint.Size, out _) == 0 ? (int)basic[5] : 0;
        }
    }

    public static bool Near(Color a, uint rgb, int tolerance) =>
        Math.Abs(a.R - (int)(rgb >> 16)) <= tolerance && Math.Abs(a.G - (int)(rgb >> 8 & 255)) <= tolerance && Math.Abs(a.B - (int)(rgb & 255)) <= tolerance;
}

/// <summary>A window filling the screen behind the app, on a thread of its own.</summary>
public sealed class Backcloth : IDisposable
{
    private readonly Form form;
    private readonly Thread thread;

    /// <param name="pattern">Bold stripes and lettering, to show through a translucent window; otherwise plain magenta, to time against.</param>
    public Backcloth(bool pattern)
    {
        using var ready = new ManualResetEventSlim();
        Form? made = null;
        thread = new Thread(() =>
        {
            made = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds, BackColor = Color.Magenta, ShowInTaskbar = false,
            };
            if (pattern) made.Paint += (_, e) => Stripes(e.Graphics, made.ClientSize);
            made.Shown += (_, _) => ready.Set();
            System.Windows.Forms.Application.Run(made);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        form = made!;
    }

    private static void Stripes(Graphics graphics, Size size)
    {
        Brush[] brushes = [Brushes.OrangeRed, Brushes.Gold, Brushes.SeaGreen, Brushes.RoyalBlue];
        for (int x = 0; x < size.Width; x += 80) graphics.FillRectangle(brushes[x / 80 % brushes.Length], x, 0, 80, size.Height);
        using var font = new Font("Arial", 40, FontStyle.Bold);
        for (int y = 20; y < size.Height; y += 110) graphics.DrawString("BEHIND THE WINDOW  BEHIND THE WINDOW", font, Brushes.White, 10, y);
    }

    public void Dispose()
    {
        form.Invoke(form.Close);
        thread.Join();
    }
}
