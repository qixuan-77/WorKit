using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WorKit;

// Capture only window identity and focus state, never text, selections or
// application documents. Some applications use a single HWND for many fields.
internal sealed record PasteTarget(nint Window, int ProcessId, uint ThreadId, nint Focus, nint Caret, Rectangle Position)
{
    public static PasteTarget? Capture()
    {
        nint window = GetForegroundWindow();
        uint thread = GetWindowThreadProcessId(window, out int process);
        if (window == 0 || thread == 0 || process == 0 || process == Environment.ProcessId ||
            window == GetShellWindow()) return null;

        var state = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        const uint MovingOrInMenu = 0x1E;
        if (!GetGUIThreadInfo(thread, ref state) || state.Active != window || state.Focus == 0 ||
            (state.Flags & MovingOrInMenu) != 0 || state.Capture != 0) return null;
        var result = new PasteTarget(window, process, thread, state.Focus, state.Caret,
            state.Caret == 0 ? Rectangle.Empty : Rectangle.FromLTRB(state.Left, state.Top, state.Right, state.Bottom));
        return result.Exists() && GetForegroundWindow() == window ? result : null;
    }

    private bool Exists() =>
        GetWindowThreadProcessId(Window, out int process) == ThreadId && process == ProcessId &&
        GetWindowThreadProcessId(Focus, out int owner) != 0 && owner == ProcessId &&
        GetAncestor(Focus, 2 /* GA_ROOT */) == Window && IsWindowVisible(Focus) &&
        IsWindowEnabled(Window) && IsWindowEnabled(Focus) && !IsIconic(Window);

    internal bool Restore(Form? panel)
    {
        if (!Exists() || !CanSend(Integrity(Environment.ProcessId), Integrity(ProcessId))) return false;
        if (panel == null) return GetForegroundWindow() == Window;
        // A click can be followed by an asynchronous disk read. If the user
        // has switched away in the meantime, never steal the foreground back.
        return panel is { IsDisposed: false, IsHandleCreated: true, Visible: true } &&
               GetForegroundWindow() == panel.Handle && SetForegroundWindow(Window);
    }

    internal static bool CanSend(int? source, int? target) => source >= 0 && target >= 0 && target <= source;

    // Query only the integrity label. Do not attempt to elevate or bypass UIPI.
    private static int? Integrity(int processId)
    {
        const uint QueryLimitedInformation = 0x1000, QueryToken = 0x0008;
        const int TokenIntegrityLevel = 25;
        using var process = OpenProcess(QueryLimitedInformation, false, processId);
        if (process.IsInvalid || !OpenProcessToken(process, QueryToken, out var token)) return null;
        using (token)
        {
            const int size = 128; // TOKEN_MANDATORY_LABEL and the inline integrity SID.
            nint buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return null;
                nint sid = Marshal.ReadIntPtr(buffer);
                int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return count > 0 ? Marshal.ReadInt32(GetSidSubAuthority(sid, count - 1)) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public nint Active, Focus, Capture, Menu, Move, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint GetShellWindow();
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int process);
    [DllImport("user32")] private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32")] private static extern bool IsIconic(nint hwnd);
    [DllImport("kernel32")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int process);
    [DllImport("advapi32")] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access,
        out SafeAccessTokenHandle token);
    [DllImport("advapi32")] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type,
        nint buffer, int length, out int required);
    [DllImport("advapi32")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32")] private static extern nint GetSidSubAuthority(nint sid, int index);
}
