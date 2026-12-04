using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZuluMcp.Com;

sealed class StaQueue : NativeWindow
{
    const int WM_RUN = 0x8000 + 71;
    readonly int _uiThread = Environment.CurrentManagedThreadId;
    readonly ConcurrentDictionary<int, Action> _jobs = new();
    readonly Queue<int> _deferred = new();
    int _next;
    int _depth;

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
        {
            T inline = default!;
            Run(() => { inline = work(); });
            return inline;
        }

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
        {
            // StartEdit качает очередь. Вложенную команду сюда не пускать:
            // второй StartEdit внутри первого откатывает уже созданный объект.
            if (_depth > 0)
            {
                _jobs[m.WParam.ToInt32()] = action;
                _deferred.Enqueue(m.WParam.ToInt32());
                return;
            }
            Run(action);
            return;
        }
        base.WndProc(ref m);
    }

    void Run(Action action)
    {
        _depth++;
        try
        {
            action();
        }
        finally
        {
            _depth--;
            if (_depth == 0)
                Drain();
        }
    }

    void Drain()
    {
        while (_deferred.Count > 0)
        {
            int id = _deferred.Dequeue();
            if (_jobs.TryRemove(id, out var action))
                Run(action);
        }
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
