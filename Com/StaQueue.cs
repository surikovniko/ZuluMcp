using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZuluMcp.Com;

sealed class StaQueue : NativeWindow
{
    const int WM_RUN = 0x8000 + 71;
    readonly int _uiThread = Environment.CurrentManagedThreadId;
    readonly ConcurrentDictionary<int, Action> _jobs = new();
    int _next;

    public StaQueue()
    {
        var cp = new CreateParams
        {
            Caption = "ZuluMcp.Sta",
            Parent = (IntPtr)(-3) // HWND_MESSAGE
        };
        CreateHandle(cp);
    }

    public T Invoke<T>(Func<T> work)
    {
        if (Environment.CurrentManagedThreadId == _uiThread)
            return work();

        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        Post(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        });
        done.Wait();
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    public void Close()
    {
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }

    void Post(Action action)
    {
        int id = Interlocked.Increment(ref _next);
        _jobs[id] = action;
        SendMessage(Handle, WM_RUN, (IntPtr)id, IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_RUN && _jobs.TryRemove(m.WParam.ToInt32(), out var action))
            action();
        else
            base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
