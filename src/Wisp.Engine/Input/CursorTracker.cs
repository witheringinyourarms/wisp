using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Wisp.Engine.Native;

namespace Wisp.Engine.Input;

/// <summary>
/// Samples the cursor on its own thread using Raw Input (RIDEV_INPUTSINK), so positions are
/// recorded at the mouse's report rate rather than the display's frame rate. Raw Input only
/// observes input; it never delays or swallows it, unlike a low-level mouse hook.
/// </summary>
public sealed unsafe class CursorTracker : IDisposable
{
    private readonly object _lock = new();
    private List<CursorSample> _samples = new(256), _spare = new(256);
    private List<InputEvent> _events = new(16), _spareEvents = new(16);
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake;
    private readonly ManualResetEventSlim _ready = new();
    private IntPtr _hwnd;
    private uint _threadId;
    private Win32.WndProc? _proc; // kept alive for the native side
    private double _lastLeftDown = -10;
    private Vector2 _lastLeftPos;
    private readonly double _doubleClickTime;
    private readonly Func<double> _clock;

    public bool RawInputAvailable { get; private set; }

    /// <param name="clock">Seconds on the engine clock.</param>
    /// <param name="wake">Signalled whenever new input arrives so the render loop can wake.</param>
    public CursorTracker(Func<double> clock, AutoResetEvent wake)
    {
        _clock = clock;
        _wake = wake;
        _doubleClickTime = GetDoubleClickTime() / 1000.0;
        _thread = new Thread(Run) { IsBackground = true, Name = "Wisp input", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _ready.Wait(2000);
    }

    [DllImport("user32")] private static extern uint GetDoubleClickTime();
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32")] private static extern bool UnhookWinEvent(IntPtr hook);
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0;
    private const int OBJID_CURSOR = -9;
    private WinEventProc? _winEvent;
    private IntPtr _hook;

    private void Run()
    {
        Win32.SetThreadDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        _threadId = Win32.GetCurrentThreadId();
        _proc = WndProc;
        var hInst = Win32.GetModuleHandle(null);
        string cls = "WispInputSink_" + Environment.ProcessId;
        var wc = new Win32.WNDCLASSEX { cbSize = Marshal.SizeOf<Win32.WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = hInst, lpszClassName = cls };
        Win32.RegisterClassEx(ref wc);
        _hwnd = Win32.CreateWindowEx(0, cls, "Wisp input", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, IntPtr.Zero, hInst, IntPtr.Zero);
        var rid = new Win32.RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02, dwFlags = Win32.RIDEV_INPUTSINK, hwndTarget = _hwnd };
        RawInputAvailable = Win32.RegisterRawInputDevices(&rid, 1, (uint)sizeof(Win32.RAWINPUTDEVICE));
        // Cursor moves that are not mouse reports (touch, pen, remote sessions, SetCursorPos)
        // still raise an out-of-context location event; it is queued to this thread, never blocking input.
        _winEvent = OnLocationChange;
        _hook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _winEvent, 0, 0, WINEVENT_OUTOFCONTEXT);
        _ready.Set();
        while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            Win32.TranslateMessage(ref msg);
            Win32.DispatchMessage(ref msg);
        }
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        Win32.DestroyWindow(_hwnd);
        Win32.UnregisterClass(cls, hInst);
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == Win32.WM_INPUT)
        {
            HandleRawInput(l);
            return Win32.DefWindowProc(hwnd, msg, w, l);
        }
        return Win32.DefWindowProc(hwnd, msg, w, l);
    }

    private void OnLocationChange(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_CURSOR || hwnd != IntPtr.Zero) return;
        if (!Win32.GetCursorPos(out var pt)) return;
        var pos = new Vector2(pt.X, pt.Y);
        double now = _clock();
        lock (_lock)
        {
            if (_samples.Count > 0 && _samples[^1].Position == pos) return;
            if (_samples.Count < 4096) _samples.Add(new CursorSample(pos, now));
        }
        _wake.Set();
    }

    private void HandleRawInput(IntPtr hRaw)
    {
        Win32.RAWINPUTMOUSE data;
        uint size = (uint)sizeof(Win32.RAWINPUTMOUSE);
        if (Win32.GetRawInputData(hRaw, Win32.RID_INPUT, &data, ref size, (uint)sizeof(Win32.RAWINPUTHEADER)) == unchecked((uint)-1)) return;
        if (data.header.dwType != Win32.RIM_TYPEMOUSE) return;
        if (!Win32.GetCursorPos(out var pt)) return;
        double now = _clock();
        var pos = new Vector2(pt.X, pt.Y);
        ushort flags = data.mouse.usButtonFlags;
        lock (_lock)
        {
            if (_samples.Count == 0 || _samples[^1].Position != pos)
            {
                if (_samples.Count < 4096) _samples.Add(new CursorSample(pos, now));
            }
            if ((flags & Win32.RI_MOUSE_LEFT_BUTTON_DOWN) != 0)
            {
                bool dbl = now - _lastLeftDown <= _doubleClickTime && Vector2.Distance(pos, _lastLeftPos) < 8;
                _events.Add(new InputEvent(dbl ? BurstKind.DoubleClick : BurstKind.Click, pos, now));
                _lastLeftDown = dbl ? -10 : now;
                _lastLeftPos = pos;
            }
            if ((flags & Win32.RI_MOUSE_RIGHT_BUTTON_DOWN) != 0) _events.Add(new InputEvent(BurstKind.RightClick, pos, now));
            if ((flags & Win32.RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0) _events.Add(new InputEvent(BurstKind.MiddleClick, pos, now));
            if ((flags & Win32.RI_MOUSE_WHEEL) != 0)
            {
                short delta = (short)data.mouse.usButtonData;
                _events.Add(new InputEvent(delta > 0 ? BurstKind.WheelUp : BurstKind.WheelDown, pos, now));
            }
        }
        _wake.Set();
    }

    /// <summary>Takes all samples and events recorded since the last call. The returned lists are reused.</summary>
    public (List<CursorSample> samples, List<InputEvent> events) Drain()
    {
        lock (_lock)
        {
            (_samples, _spare) = (_spare, _samples);
            (_events, _spareEvents) = (_spareEvents, _events);
            _samples.Clear();
            _events.Clear();
            return (_spare, _spareEvents);
        }
    }

    public void Dispose()
    {
        if (_threadId != 0) Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }
}
