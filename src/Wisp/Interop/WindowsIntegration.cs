using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Wisp.Data;
using Wisp.Services;

namespace Wisp.Interop;

/// <summary>Launch-at-sign-in through the per-user Run key (no admin rights, no scheduled tasks).</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Wisp";

    public static string ExecutablePath => Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName;

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string s && s.Contains(ExecutablePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{ExecutablePath}\" --startup");
        else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName);
    }
}

/// <summary>
/// A hidden message-only window shared by the hotkey and tray icon. WPF windows can come and go
/// (the main window is destroyed when hidden to the tray), so these live on their own HWND.
/// </summary>
public sealed class MessageWindow : IDisposable
{
    public HwndSource Source { get; }
    public IntPtr Handle => Source.Handle;
    public event Func<int, IntPtr, IntPtr, bool>? Message;

    public MessageWindow()
    {
        var p = new HwndSourceParameters("WispMessageWindow") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ };
        Source = new HwndSource(p);
        Source.AddHook(Hook);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (Message != null && Message(msg, w, l)) handled = true;
        return IntPtr.Zero;
    }

    public void Dispose() => Source.Dispose();
}

/// <summary>System-wide shortcut via RegisterHotKey (fails gracefully if another app owns the combination).</summary>
public sealed class HotkeyService : IDisposable
{
    [DllImport("user32")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    private const int WM_HOTKEY = 0x0312, Id = 0x5752;
    private const uint MOD_NOREPEAT = 0x4000;

    private readonly MessageWindow _window;
    private bool _registered;
    public event Action? Pressed;
    public string? LastError { get; private set; }

    public HotkeyService(MessageWindow window)
    {
        _window = window;
        _window.Message += (msg, w, l) =>
        {
            if (msg == WM_HOTKEY && w.ToInt32() == Id) { Pressed?.Invoke(); return true; }
            return false;
        };
    }

    public bool Apply(HotkeySetting hk)
    {
        if (_registered) { UnregisterHotKey(_window.Handle, Id); _registered = false; }
        LastError = null;
        if (!hk.Enabled || hk.Key == 0) return true;
        _registered = RegisterHotKey(_window.Handle, Id, hk.Modifiers | MOD_NOREPEAT, hk.Key);
        if (!_registered) LastError = $"{hk} is already used by another app.";
        return _registered;
    }

    public void Dispose() { if (_registered) UnregisterHotKey(_window.Handle, Id); }
}

/// <summary>Notification-area icon using Shell_NotifyIcon directly (no WinForms dependency).</summary>
public sealed unsafe class TrayIcon : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public int uID; public int uFlags; public int uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32")] private static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32")] private static extern int GetSystemMetrics(int i);

    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const int CallbackMsg = 0x8000 + 77;
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B, NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;

    private readonly MessageWindow _window;
    private readonly uint _taskbarCreated;
    private IntPtr _icon;
    private string _tip = "Wisp";
    private bool _added;

    public event Action? LeftClick;
    public event Action? RightClick;

    public TrayIcon(MessageWindow window, string iconPath)
    {
        _window = window;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        int size = GetSystemMetrics(49 /*SM_CXSMICON*/);
        _icon = LoadImage(IntPtr.Zero, iconPath, 1 /*IMAGE_ICON*/, size, size, 0x10 /*LR_LOADFROMFILE*/);
        _window.Message += OnMessage;
        Add();
    }

    private bool OnMessage(int msg, IntPtr w, IntPtr l)
    {
        if (msg == CallbackMsg)
        {
            int ev = l.ToInt32() & 0xFFFF;
            if (ev == WM_LBUTTONUP || ev == NIN_SELECT || ev == NIN_KEYSELECT) LeftClick?.Invoke();
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU)
            {
                // the menu only closes on outside clicks if our process owns the foreground
                SetForegroundWindow(_window.Handle);
                RightClick?.Invoke();
            }
            return true;
        }
        if (msg == _taskbarCreated) { _added = false; Add(); } // Explorer restarted
        return false;
    }

    private NOTIFYICONDATA Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _window.Handle, uID = 1, uFlags = flags,
        uCallbackMessage = CallbackMsg, hIcon = _icon, szTip = _tip, szInfo = "", szInfoTitle = "",
    };

    private void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
        d.uVersion = 4;
        Shell_NotifyIcon(NIM_SETVERSION, ref d);
    }

    public void SetTooltip(string tip)
    {
        _tip = tip.Length > 120 ? tip[..120] : tip;
        var d = Data(NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public void ShowBalloon(string title, string text)
    {
        var d = Data(NIF_INFO);
        d.szInfoTitle = title; d.szInfo = text; d.dwInfoFlags = 0x4 /*NIIF_USER*/ | 0x20 /*NIIF_LARGE_ICON*/;
        d.hBalloonIcon = _icon;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public void Dispose()
    {
        if (_added) { var d = Data(0); Shell_NotifyIcon(NIM_DELETE, ref d); }
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _window.Message -= OnMessage;
    }
}

/// <summary>Dark title bar for the native frame (keeps borders consistent with the dark UI).</summary>
public static class DwmHelper
{
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    public static void UseDarkFrame(Window window)
    {
        var h = new WindowInteropHelper(window).EnsureHandle();
        int on = 1;
        if (DwmSetWindowAttribute(h, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(h, 19, ref on, sizeof(int));
    }
}
