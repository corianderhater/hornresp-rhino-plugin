using System.Text;

namespace HornrespBridge.Core.Automation;

/// <summary>A child control discovered by Win32 enumeration.</summary>
public readonly record struct Win32Control(
    IntPtr Handle, string ClassName, string Text, bool Visible, int X, int Y, int Width, int Height);

/// <summary>
/// Enumerates and drives the child-window controls of a VB6 window. Hornresp's buttons are real
/// child HWNDs (e.g. <c>ThunderRT6CommandButton</c>) that UIA can't see, but Win32 can: we find a
/// control by its caption and click it with <c>BM_CLICK</c>.
/// </summary>
public static class Win32Controls
{
    /// <summary>All top-level windows owned by a process (a VB6 app's UI may span several forms).</summary>
    public static List<Win32Control> TopLevelWindowsOfProcess(uint pid)
    {
        var results = new List<Win32Control>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out uint owner);
            if (owner == pid) results.Add(Describe(hWnd));
            return true;
        }, IntPtr.Zero);
        return results;
    }

    public static List<Win32Control> Enumerate(IntPtr parent)
    {
        var results = new List<Win32Control>();
        if (parent == IntPtr.Zero) return results;

        NativeMethods.EnumChildWindows(parent, (hWnd, _) =>
        {
            results.Add(Describe(hWnd));
            return true;
        }, IntPtr.Zero);

        return results;
    }

    /// <summary>Find the first visible control whose caption matches (ignoring &amp; and case).</summary>
    public static Win32Control? FindByText(IntPtr parent, string text)
    {
        string wanted = Normalize(text);
        foreach (var c in Enumerate(parent))
        {
            if (c.Visible && Normalize(c.Text).Equals(wanted, StringComparison.OrdinalIgnoreCase))
                return c;
        }
        return null;
    }

    /// <summary>Click a button-like control via BM_CLICK.</summary>
    public static bool Click(IntPtr controlHandle) =>
        NativeMethods.PostMessageW(controlHandle, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Set a control's text via WM_SETTEXT (works on VB6 text boxes).</summary>
    public static void SetText(IntPtr controlHandle, string text) =>
        NativeMethods.SendMessageW(controlHandle, NativeMethods.WM_SETTEXT, IntPtr.Zero, text);

    /// <summary>First visible control of the given window class under <paramref name="parent"/>.</summary>
    public static Win32Control? FirstVisibleOfClass(IntPtr parent, string className)
    {
        foreach (var c in Enumerate(parent))
            if (c.Visible && c.ClassName == className)
                return c;
        return null;
    }

    private static Win32Control Describe(IntPtr hWnd)
    {
        var cls = new StringBuilder(256);
        NativeMethods.GetClassName(hWnd, cls, cls.Capacity);

        string text = "";
        int len = NativeMethods.GetWindowTextLength(hWnd);
        if (len > 0)
        {
            var sb = new StringBuilder(len + 1);
            NativeMethods.GetWindowTextW(hWnd, sb, sb.Capacity);
            text = sb.ToString();
        }

        bool visible = NativeMethods.IsWindowVisible(hWnd);
        int x = 0, y = 0, w = 0, h = 0;
        if (NativeMethods.GetWindowRect(hWnd, out var r))
        {
            x = r.Left; y = r.Top; w = r.Right - r.Left; h = r.Bottom - r.Top;
        }

        return new Win32Control(hWnd, cls.ToString(), text, visible, x, y, w, h);
    }

    private static string Normalize(string s) => s.Replace("&", "").Trim();
}
