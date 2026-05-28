using System.Runtime.InteropServices;
using System.Text;

namespace HornrespBridge.Core.Automation;

/// <summary>
/// Win32 P/Invoke fallbacks for the rare cases UI Automation can't reach a control on the
/// (VB6) Hornresp window — chiefly forcing the window to the foreground.
/// </summary>
internal static class NativeMethods
{
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    internal static extern bool IsIconic(IntPtr hWnd);

    // ---- Child-window enumeration (VB6 ThunderRT6 controls are real child HWNDs) ----

    internal delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    internal static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    internal const uint BM_CLICK = 0x00F5;

    // ---- Classic Win32 menu API (VB6 menus have no UIA peers, so we drive them this way) ----

    [DllImport("user32.dll")]
    internal static extern IntPtr GetMenu(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetSubMenu(IntPtr hMenu, int nPos);

    [DllImport("user32.dll")]
    internal static extern int GetMenuItemID(IntPtr hMenu, int nPos);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetMenuStringW(IntPtr hMenu, uint uIDItem,
        [Out] StringBuilder? lpString, int nMaxCount, uint uFlag);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);

    [DllImport("user32.dll")]
    internal static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, ref RECT lParam);

    internal const uint MF_BYPOSITION = 0x400;
    internal const uint WM_COMMAND = 0x0111;
    internal const uint WM_SETTEXT = 0x000C;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    internal static extern IntPtr SendMessageBuf(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam);

    // List box (selecting a file in the Import form's list to enable its Open button).
    internal const uint LB_SETCURSEL = 0x0186;
    internal const uint LB_GETITEMRECT = 0x0198;
    internal const uint LB_GETCOUNT = 0x018B;
    internal const uint LB_GETTEXT = 0x0189;
    internal const uint LB_GETTEXTLEN = 0x018A;
    internal const uint WM_LBUTTONDOWN = 0x0201;
    internal const uint WM_LBUTTONUP = 0x0202;
    internal const int MK_LBUTTON = 0x0001;
    internal const uint WM_LBUTTONDBLCLK = 0x0203;

    internal const int SW_RESTORE = 9;
    internal const int SW_SHOW = 5;

    /// <summary>Restore (if minimised) and bring a window to the foreground.</summary>
    internal static void BringToFront(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return;
        if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
        else ShowWindow(hWnd, SW_SHOW);
        SetForegroundWindow(hWnd);
    }
}
