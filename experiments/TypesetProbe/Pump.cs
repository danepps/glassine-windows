using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace TypesetProbe;

/// <summary>A Win32 message loop on an STA thread that async code resumes on.</summary>
internal sealed unsafe class Pump : SynchronizationContext
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public nint Window; public uint Message; public nint W, L; public uint Time; public int X, Y; public uint Private; }

    [DllImport("user32")] private static extern int GetMessageW(Msg* msg, nint window, uint min, uint max);
    [DllImport("user32")] private static extern int TranslateMessage(Msg* msg);
    [DllImport("user32")] private static extern nint DispatchMessageW(Msg* msg);
    [DllImport("user32")] private static extern int PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("user32")] private static extern int PeekMessageW(Msg* msg, nint window, uint min, uint max, uint remove);
    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();

    private readonly ConcurrentQueue<(SendOrPostCallback, object?)> queue = new();
    private readonly uint thread = GetCurrentThreadId();

    public override void Post(SendOrPostCallback d, object? state)
    {
        queue.Enqueue((d, state));
        PostThreadMessageW(thread, 0x8000 /* WM_APP */, 0, 0);
    }

    public static int Run(Func<Task<int>> main)
    {
        var code = 1;
        var worker = new Thread(() =>
        {
            Msg msg;
            PeekMessageW(&msg, 0, 0, 0, 0); // creates the thread's message queue
            var pump = new Pump();
            SetSynchronizationContext(pump);
            var task = main();
            task.ContinueWith(_ => pump.Post(_ => { }, null), TaskScheduler.Default);
            while (!task.IsCompleted && GetMessageW(&msg, 0, 0, 0) > 0)
            {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
                while (pump.queue.TryDequeue(out var item)) item.Item1(item.Item2);
            }
            code = task.GetAwaiter().GetResult();
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        return code;
    }
}
