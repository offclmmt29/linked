using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Linked.App;

internal static partial class Native
{
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(IntPtr window, int id);

    /// <summary>Dark title bar, in the same color as the app.</summary>
    internal static void DarkTitle(Window w)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        int on = 1, color = 0x1C1C1C;
        _ = DwmSetWindowAttribute(h, 20, ref on, sizeof(int));
        _ = DwmSetWindowAttribute(h, 35, ref color, sizeof(int));
    }
}

/// <summary>A keyboard shortcut that works in every program while Linked is running.</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int Id = 0x4C4B, WmHotkey = 0x0312;
    private readonly HwndSource _source;
    private bool _on;
    public event Action? Pressed;

    public GlobalHotkey()
    {
        _source = new(new HwndSourceParameters("LinkedHotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _source.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WmHotkey && w == Id) { handled = true; Pressed?.Invoke(); }
            return IntPtr.Zero;
        });
    }

    /// <summary>Returns false when another program already uses these keys.</summary>
    public bool Set(string? keys)
    {
        if (_on) { Native.UnregisterHotKey(_source.Handle, Id); _on = false; }
        if (keys is null) return true;
        uint mods = 0x4000; // don't repeat while held
        var key = Key.None;
        foreach (var part in keys.Split('+', StringSplitOptions.TrimEntries))
            switch (part)
            {
                case "Ctrl": mods |= 2; break;
                case "Alt": mods |= 1; break;
                case "Shift": mods |= 4; break;
                default: _ = Enum.TryParse(part, out key); break;
            }
        if (key == Key.None) return false;
        return _on = Native.RegisterHotKey(_source.Handle, Id, mods, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    public void Dispose() { Set(null); _source.Dispose(); }
}
