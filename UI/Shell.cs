using Microsoft.Win32;

namespace Alchemy;

/// <summary>
/// Explorer integration: right-click menu and "Send to" shortcut (current user only, HKCU).
/// Key name is Creaps.Alchemy; the uninstaller removes the same keys and Alchemy.lnk.
/// In tests (CREAPS_DATA_DIR), AppPaths.ShellClassesRoot / AppPaths.SendTo are used instead of the real menu.
/// </summary>
public static class Shell
{
    static string Exe => Environment.ProcessPath;
    public static string[] Keys =>
    [
        AppPaths.ShellClassesRoot + @"\*\shell\" + AppPaths.Id,
        AppPaths.ShellClassesRoot + @"\Directory\shell\" + AppPaths.Id,
    ];
    public static string SendToLnk => Path.Combine(AppPaths.SendTo, AppPaths.Name + ".lnk");

    public static bool ContextMenuOn
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Keys[0]); return k != null; }
    }

    public static void SetContextMenu(bool on)
    {
        try
        {
            foreach (var key in Keys)
            {
                if (!on) { Registry.CurrentUser.DeleteSubKeyTree(key, false); continue; }
                using var k = Registry.CurrentUser.CreateSubKey(key);
                k.SetValue("", Loc.T("shell.convertWith"));
                k.SetValue("Icon", $"\"{Exe}\",0");
                k.SetValue("MultiSelectModel", "Player");
                using var c = k.CreateSubKey("command");
                c.SetValue("", $"\"{Exe}\" --quick \"%1\"");
            }
        }
        catch (Exception e) { Ff.Log("context menu: " + e.Message); }
    }

    /// <summary>
    /// Installer hooks: --register after install/update (turns the right-click entry on unless the user turned it off,
    /// and points existing entries at the current exe), --unregister before uninstall (removes both entries).
    /// </summary>
    public static void Register(bool on)
    {
        if (!on) { SetContextMenu(false); SetSendTo(false); return; }
        if (Program.S.ContextMenu != false) SetContextMenu(true);
        if (SendToOn) SetSendTo(true);
    }

    /// <summary>Also updates the menu text when the language changes (if the menu is enabled).</summary>
    public static void RefreshText()
    {
        if (ContextMenuOn) SetContextMenu(true);
        if (SendToOn) SetSendTo(true);
    }

    public static bool SendToOn => File.Exists(SendToLnk);

    public static void SetSendTo(bool on)
    {
        try
        {
            if (!on) { if (File.Exists(SendToLnk)) File.Delete(SendToLnk); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(SendToLnk));
            CreateShortcut(SendToLnk, Exe, "", Loc.T("shell.convertWith"));
        }
        catch (Exception e) { Ff.Log("send-to menu: " + e.Message); }
    }

    public static void CreateShortcut(string lnk, string target, string args, string desc)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        dynamic sh = Activator.CreateInstance(t);
        dynamic s = sh.CreateShortcut(lnk);
        s.TargetPath = target;
        s.Arguments = args;
        s.Description = desc;
        s.IconLocation = target + ",0";
        s.WorkingDirectory = Path.GetDirectoryName(target);
        s.Save();
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(s);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh);
    }
}
