using System.Text;

namespace HornrespBridge.Core.Automation;

/// <summary>
/// Reads and drives a window's classic Win32 menu bar. Hornresp (VB6) draws its menus the old way,
/// so they have no UI Automation peers — but the Win32 menu API still exposes them, and menu items
/// can be invoked by posting <c>WM_COMMAND</c> with their command id.
/// </summary>
public static class Win32Menu
{
    /// <summary>True if the window owns a standard Win32 menu bar.</summary>
    public static bool HasMenu(IntPtr hWnd) => NativeMethods.GetMenu(hWnd) != IntPtr.Zero;

    /// <summary>Human-readable dump of the whole menu tree, with command ids — used by M1a discovery.</summary>
    public static string Dump(IntPtr hWnd)
    {
        var sb = new StringBuilder();
        var menu = NativeMethods.GetMenu(hWnd);
        if (menu == IntPtr.Zero)
        {
            sb.AppendLine("(window has no standard Win32 menu — menus may be owner-drawn/popup)");
            return sb.ToString();
        }
        DumpMenu(menu, 0, sb);
        return sb.ToString();
    }

    /// <summary>
    /// Find the command id of a menu item addressed by its text path (e.g. "File", "Import").
    /// Matching is case-insensitive and ignores accelerator ampersands and trailing "…"/tabs.
    /// Returns -1 if not found.
    /// </summary>
    public static int FindCommandId(IntPtr hWnd, params string[] path)
    {
        var menu = NativeMethods.GetMenu(hWnd);
        return menu == IntPtr.Zero ? -1 : FindInMenu(menu, path, 0);
    }

    /// <summary>Post a menu command to the window (equivalent to clicking that menu item).</summary>
    public static bool PostCommand(IntPtr hWnd, int commandId) =>
        NativeMethods.PostMessageW(hWnd, NativeMethods.WM_COMMAND, new IntPtr(commandId), IntPtr.Zero);

    private static int FindInMenu(IntPtr hMenu, IReadOnlyList<string> path, int level)
    {
        int count = NativeMethods.GetMenuItemCount(hMenu);
        for (int i = 0; i < count; i++)
        {
            if (!Matches(GetText(hMenu, i), path[level])) continue;

            var sub = NativeMethods.GetSubMenu(hMenu, i);
            if (level == path.Count - 1)
                return sub != IntPtr.Zero ? -1 : NativeMethods.GetMenuItemID(hMenu, i);

            return sub != IntPtr.Zero ? FindInMenu(sub, path, level + 1) : -1;
        }
        return -1;
    }

    private static void DumpMenu(IntPtr hMenu, int depth, StringBuilder sb)
    {
        int count = NativeMethods.GetMenuItemCount(hMenu);
        for (int i = 0; i < count; i++)
        {
            string text = GetText(hMenu, i);
            var sub = NativeMethods.GetSubMenu(hMenu, i);
            string indent = new(' ', depth * 2);
            if (sub != IntPtr.Zero)
            {
                sb.AppendLine($"{indent}+ \"{text}\"  (submenu)");
                DumpMenu(sub, depth + 1, sb);
            }
            else
            {
                int id = NativeMethods.GetMenuItemID(hMenu, i);
                sb.AppendLine(string.IsNullOrEmpty(text)
                    ? $"{indent}  ---- separator ----"
                    : $"{indent}- \"{text}\"  id={id}");
            }
        }
    }

    private static string GetText(IntPtr hMenu, int pos)
    {
        var sb = new StringBuilder(256);
        int len = NativeMethods.GetMenuStringW(hMenu, (uint)pos, sb, sb.Capacity, NativeMethods.MF_BYPOSITION);
        return len > 0 ? sb.ToString() : "";
    }

    private static bool Matches(string menuText, string wanted)
    {
        return Normalize(menuText).Equals(Normalize(wanted), StringComparison.OrdinalIgnoreCase);

        static string Normalize(string s)
        {
            int tab = s.IndexOf('\t');
            if (tab >= 0) s = s[..tab];
            s = s.Replace("&", "").Replace("…", "").Replace(".", "").Trim();

            // Strip a leading menu number like "4 " (VB6 Window menu lists charts as "4 Acoustical Power").
            int k = 0;
            while (k < s.Length && char.IsDigit(s[k])) k++;
            if (k > 0 && k < s.Length && s[k] == ' ') s = s[(k + 1)..].Trim();
            return s;
        }
    }
}
