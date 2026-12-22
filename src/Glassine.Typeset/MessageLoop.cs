using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Glassine.Typeset;

/// <summary>
/// An STA thread with a Win32 message loop, which WebView2 needs. Async code
/// started here resumes here.
/// </summary>
internal sealed partial class MessageLoop : SynchronizationContext
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }

    private const uint Wake = 0x8000; // WM_APP

    [LibraryImport("user32")] private static partial int GetMessageW(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32")] private static partial int PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32")] private static partial int TranslateMessage(in Message message);
    [LibraryImport("user32")] private static partial nint DispatchMessageW(in Message message);
    [LibraryImport("user32")] private static partial int PostThreadMessageW(uint thread, uint id, nint w, nint l);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint extendedStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);
    [LibraryImport("kernel32")] private static partial uint GetCurrentThreadId();

    private readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> queue = new();
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly uint thread;
    private const nint MessageOnly = -3; // HWND_MESSAGE

    /// <summary>
    /// A message-only window for the browser to live in, which can never be on
    /// screen. It goes when the thread does. Do not give WebView2 HWND_MESSAGE
    /// itself as the parent: it then opens a visible window on the desktop.
    /// </summary>
    public nint HostWindow { get; private set; }

    private bool stopping; // used on the loop's thread only

    public MessageLoop()
    {
        uint id = 0;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() =>
        {
            PeekMessageW(out _, 0, 0, 0, 0); // creates the thread's message queue
            HostWindow = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);
            id = GetCurrentThreadId();
            ready.Set();
            Run();
        }) { IsBackground = true, Name = "Glassine typesetter" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        ready.Wait();
        thread = id;
    }

    private void Run()
    {
        try
        {
            SetSynchronizationContext(this);
            while (!stopping && GetMessageW(out var message, 0, 0, 0) > 0)
            {
                TranslateMessage(message);
                DispatchMessageW(message);
                while (queue.TryDequeue(out var item)) item.Work(item.State);
            }
            ended.SetResult();
        }
        catch (Exception e)
        {
            ended.SetException(e);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        queue.Enqueue((d, state));
        PostThreadMessageW(thread, Wake, 0, 0);
    }

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    public override SynchronizationContext CreateCopy() => this;

    public Task<T> InvokeAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { done.SetResult(await work()); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }

    /// <summary>Ends the thread once what is already queued has run.</summary>
    public Task StopAsync()
    {
        Post(_ => stopping = true, null);
        return ended.Task;
    }
}
