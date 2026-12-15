using System.Runtime.InteropServices;
using static Conduit.App.Native.Shell32;
using static Conduit.App.Native.User32;

namespace Conduit.App.Services;

/// <summary>
/// Notification-area icon (Shell_NotifyIcon, version 4) on a message-only window owned by the UI thread.
/// Left click opens the window; right click shows the profiles (click to connect or disconnect) and Exit.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 1;
    private const int CmdOpen = 1, CmdExit = 2, CmdProfileBase = 100;

    private static readonly Dictionary<nint, TrayIcon> Instances = [];

    private readonly string _className = "ConduitTrayWindow_" + Environment.ProcessId;
    private readonly nint _hwnd;
    private readonly uint _taskbarCreated, _exit;
    private readonly Dictionary<IconState, nint> _icons = [];
    private readonly Guid _id = new("3F1B8E52-6C2D-4A7E-9B41-0D5E7C2A9F13");
    private IconState _state = IconState.Disconnected;
    private string _tooltip = "Conduit";
    private bool _added;

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action<string>? ToggleProfileRequested;

    /// <summary>Supplies (id, name, connected/connecting) for the menu.</summary>
    public Func<IReadOnlyList<(string Id, string Name, bool Active)>>? ProfilesProvider { get; set; }

    public TrayIcon()
    {
        nint instance = GetModuleHandle(null);
        fixed (char* cls = _className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &StaticWndProc,
                hInstance = instance,
                lpszClassName = cls,
            };
            RegisterClassEx(wc);
        }
        _hwnd = CreateWindowEx(0, _className, "", 0, 0, 0, 0, 0, HWND_MESSAGE, 0, instance, 0);
        Instances[_hwnd] = this;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _exit = RegisterWindowMessage("ConduitExit");   // sent by Setup before it installs an update
        Add();
    }

    public void Update(IconState state, string tooltip)
    {
        tooltip = tooltip.Length > 120 ? tooltip[..120] : tooltip;
        if (state == _state && tooltip == _tooltip) return;
        _state = state;
        _tooltip = tooltip;
        if (_added) Shell_NotifyIcon(NIM_MODIFY, Data());
    }

    private nint Icon(IconState state)
    {
        if (_icons.TryGetValue(state, out nint icon)) return icon;
        int size = GetSystemMetrics(SM_CXSMICON);
        byte[] res = IconRenderer.ToIconResource(IconRenderer.Render(size, state), size);
        fixed (byte* p = res) icon = CreateIconFromResourceEx(p, (uint)res.Length, true, 0x00030000, size, size, 0);
        return _icons[state] = icon;
    }

    private void Add()
    {
        _added = Shell_NotifyIcon(NIM_ADD, Data());
        if (!_added)
        {
            // A stale icon with our GUID (e.g. after a crash) blocks NIM_ADD: remove it and retry.
            Shell_NotifyIcon(NIM_DELETE, Data());
            _added = Shell_NotifyIcon(NIM_ADD, Data());
        }
        if (_added)
        {
            var data = Data();
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, data);
        }
    }

    private NOTIFYICONDATAW Data()
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hwnd,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_GUID | NIF_SHOWTIP,
            uCallbackMessage = CallbackMessage,
            hIcon = Icon(_state),
            guidItem = _id,
        };
        data.SetTip(_tooltip);
        return data;
    }

    [UnmanagedCallersOnly]
    private static nint StaticWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (Instances.TryGetValue(hwnd, out var tray)) return tray.WndProc(hwnd, msg, wParam, lParam);
        }
        catch (Exception) { /* never let an exception cross the native boundary */ }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == CallbackMessage)
        {
            switch ((uint)(lParam & 0xFFFF))
            {
                case NIN_SELECT or NIN_KEYSELECT:   // a click also sends WM_LBUTTONUP: handling both would open the window twice
                    OpenRequested?.Invoke();
                    break;
                case WM_CONTEXTMENU or WM_RBUTTONUP:
                    ShowMenu();
                    break;
            }
            return 0;
        }
        if (msg == _exit && _exit != 0)
        {
            ExitRequested?.Invoke();
            return 0;
        }
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            _added = false;   // Explorer restarted: add the icon again
            Add();
            return 0;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, MF_STRING | MF_DEFAULT, CmdOpen, "&Open Conduit");
            var profiles = ProfilesProvider?.Invoke() ?? [];
            if (profiles.Count > 0) AppendMenu(menu, MF_SEPARATOR, 0, null);
            for (int i = 0; i < profiles.Count; i++)
                AppendMenu(menu, MF_STRING | (profiles[i].Active ? MF_CHECKED : 0), (nuint)(CmdProfileBase + i), profiles[i].Name.Replace("&", "&&"));
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, CmdExit, "E&xit");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);   // so the menu closes when clicking elsewhere
            int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, _hwnd, 0);
            PostMessage(_hwnd, WM_NULL, 0, 0);

            if (cmd == CmdOpen) OpenRequested?.Invoke();
            else if (cmd == CmdExit) ExitRequested?.Invoke();
            else if (cmd >= CmdProfileBase && cmd - CmdProfileBase < profiles.Count) ToggleProfileRequested?.Invoke(profiles[cmd - CmdProfileBase].Id);
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (_added) Shell_NotifyIcon(NIM_DELETE, Data());
        _added = false;
        Instances.Remove(_hwnd);
        DestroyWindow(_hwnd);
        UnregisterClass(_className, GetModuleHandle(null));
        foreach (nint icon in _icons.Values) if (icon != 0) DestroyIcon(icon);
        _icons.Clear();
    }
}
