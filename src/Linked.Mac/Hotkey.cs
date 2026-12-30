using System.Runtime.InteropServices;

namespace Linked.Mac;

/// <summary>A keyboard shortcut that works in every program while Linked is running. Uses the Mac's own hot key service, which needs no special permission.</summary>
public sealed unsafe class GlobalHotkey : IDisposable
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private static GlobalHotkey? _only;
    private static bool _installed;
    private IntPtr _ref;
    public event Action? Pressed;

    [StructLayout(LayoutKind.Sequential)] private struct EventTypeSpec { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] private struct HotKeyId { public uint Signature, Id; }

    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> handler, uint count, EventTypeSpec* types, IntPtr data, out IntPtr handlerRef);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, HotKeyId id, IntPtr target, uint options, out IntPtr hotKeyRef);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);

    [UnmanagedCallersOnly]
    private static int Handle(IntPtr next, IntPtr evt, IntPtr data)
    {
        var me = _only;
        if (me is not null) Avalonia.Threading.Dispatcher.UIThread.Post(() => me.Pressed?.Invoke());
        return 0;
    }

    /// <summary>Returns false when these keys can't be used, for example because another program has them.</summary>
    public bool Set(string? keys)
    {
        try
        {
            if (_ref != IntPtr.Zero) { UnregisterEventHotKey(_ref); _ref = IntPtr.Zero; }
            if (keys is null) return true;
            if (!OperatingSystem.IsMacOS() || Parse(keys) is not var (code, mods)) return false;
            if (!_installed)
            {
                var spec = new EventTypeSpec { Class = 0x6B657962 /* 'keyb' */, Kind = 5 /* hot key pressed */ };
                if (InstallEventHandler(GetApplicationEventTarget(), &Handle, 1, &spec, IntPtr.Zero, out _) != 0) return false;
                _installed = true;
            }
            _only = this;
            return RegisterEventHotKey(code, mods, new HotKeyId { Signature = 0x4C4E4B44 /* 'LNKD' */, Id = 1 }, GetApplicationEventTarget(), 0, out _ref) == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    }

    private static readonly Dictionary<string, uint> Codes = new()
    {
        ["A"] = 0, ["S"] = 1, ["D"] = 2, ["F"] = 3, ["H"] = 4, ["G"] = 5, ["Z"] = 6, ["X"] = 7, ["C"] = 8, ["V"] = 9, ["B"] = 11, ["Q"] = 12, ["W"] = 13, ["E"] = 14, ["R"] = 15, ["Y"] = 16, ["T"] = 17,
        ["O"] = 31, ["U"] = 32, ["I"] = 34, ["P"] = 35, ["L"] = 37, ["J"] = 38, ["K"] = 40, ["N"] = 45, ["M"] = 46,
        ["F1"] = 122, ["F2"] = 120, ["F3"] = 99, ["F4"] = 118, ["F5"] = 96, ["F6"] = 97, ["F7"] = 98, ["F8"] = 100, ["F9"] = 101, ["F10"] = 109, ["F11"] = 103, ["F12"] = 111,
    };

    /// <summary>Turns "Cmd + Alt + B" into the Mac's key number and modifier flags.</summary>
    public static (uint Code, uint Mods)? Parse(string keys)
    {
        uint mods = 0, code = 0;
        var found = false;
        foreach (var part in keys.Split('+', StringSplitOptions.TrimEntries))
            switch (part)
            {
                case "Cmd": mods |= 256; break;
                case "Shift": mods |= 512; break;
                case "Alt": mods |= 2048; break;
                case "Ctrl": mods |= 4096; break;
                default: found = Codes.TryGetValue(part.ToUpperInvariant(), out code); if (!found) return null; break;
            }
        return found && mods != 0 ? (code, mods) : null;
    }

    public void Dispose() => Set(null);
}
