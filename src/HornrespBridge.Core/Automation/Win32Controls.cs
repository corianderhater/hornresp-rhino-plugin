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

    /// <summary>Read all strings currently in a list box.</summary>
    public static List<string> GetListItems(IntPtr listBox)
    {
        var items = new List<string>();
        int count = NativeMethods.SendMessageW(listBox, NativeMethods.LB_GETCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
        for (int i = 0; i < count; i++)
        {
            int len = NativeMethods.SendMessageW(listBox, NativeMethods.LB_GETTEXTLEN, new IntPtr(i), IntPtr.Zero).ToInt32();
            var sb = new StringBuilder(Math.Max(len + 1, 8));
            NativeMethods.SendMessageBuf(listBox, NativeMethods.LB_GETTEXT, new IntPtr(i), sb);
            items.Add(sb.ToString());
        }
        return items;
    }

    /// <summary>
    /// Select a list-box item matching <paramref name="text"/> (exact or filename-without-extension,
    /// case-insensitive) and simulate a click so VB6 fires the list's Click handler (which enables the
    /// "Open" button). Returns false if not found; <paramref name="items"/> always returns the list.
    /// </summary>
    public static bool ClickListItem(IntPtr listBox, string text, out IReadOnlyList<string> items)
    {
        var list = GetListItems(listBox);
        items = list;

        int index = -1;
        for (int i = 0; i < list.Count; i++)
        {
            string it = list[i];
            if (it.Equals(text, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileNameWithoutExtension(it).Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        if (index < 0) return false;

        NativeMethods.SendMessageW(listBox, NativeMethods.LB_SETCURSEL, new IntPtr(index), IntPtr.Zero);

        var rect = new NativeMethods.RECT();
        NativeMethods.SendMessage(listBox, NativeMethods.LB_GETITEMRECT, new IntPtr(index), ref rect);
        int x = (rect.Left + rect.Right) / 2;
        int y = (rect.Top + rect.Bottom) / 2;
        IntPtr lParam = new((y << 16) | (x & 0xFFFF));

        NativeMethods.PostMessageW(listBox, NativeMethods.WM_LBUTTONDOWN, new IntPtr(NativeMethods.MK_LBUTTON), lParam);
        NativeMethods.PostMessageW(listBox, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
        return true;
    }

    /// <summary>
    /// Post a synthetic double-click to a control: down → up → dbl-click → up, the sequence the
    /// window manager itself sends on a real mouse double-click. VB6 labels (ThunderRT6Label) receive
    /// double-clicks this way; <c>BM_CLICK</c> alone is button-only and is silently ignored.
    /// </summary>
    public static void DoubleClick(IntPtr controlHandle) => DoubleClickAt(controlHandle, 5, 5);

    /// <summary>
    /// Post a double-click at specific client-coordinates of a control. Use this when the
    /// "control" is a VB6 picture box that paints multiple hit-regions directly onto its canvas
    /// (e.g. Hornresp's input form, where labels like Nd/TH are drawn, not real HWNDs).
    /// </summary>
    public static void DoubleClickAt(IntPtr controlHandle, int clientX, int clientY)
    {
        IntPtr lParam = new((clientY << 16) | (clientX & 0xFFFF));
        NativeMethods.PostMessageW(controlHandle, NativeMethods.WM_LBUTTONDOWN,    new IntPtr(NativeMethods.MK_LBUTTON), lParam);
        NativeMethods.PostMessageW(controlHandle, NativeMethods.WM_LBUTTONUP,      IntPtr.Zero,                          lParam);
        NativeMethods.PostMessageW(controlHandle, NativeMethods.WM_LBUTTONDBLCLK,  new IntPtr(NativeMethods.MK_LBUTTON), lParam);
        NativeMethods.PostMessageW(controlHandle, NativeMethods.WM_LBUTTONUP,      IntPtr.Zero,                          lParam);
    }

    /// <summary>Current window text of a control (GetWindowText), or empty if unreadable.</summary>
    public static string ReadText(IntPtr controlHandle)
    {
        int len = NativeMethods.GetWindowTextLength(controlHandle);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        NativeMethods.GetWindowTextW(controlHandle, sb, sb.Capacity);
        return sb.ToString();
    }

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
