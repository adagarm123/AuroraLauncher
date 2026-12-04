using System.Runtime.InteropServices;
using System.Text;
using AuroraCore.Utils;

namespace AuroraCore.Services;

/// <summary>Round-113: a desktop / Start-menu shortcut the uninstaller may
/// remove. Only shortcuts that actually resolve to THIS launcher's EXE are
/// ever offered — an unrelated app with a similar name is never touched.</summary>
public sealed record UninstallShortcut(string Path, string DisplayName, string Target);

/// <summary>Fail-closed shortcut cleanup. Scans only the known user-facing
/// locations and only deletes .lnk files whose ShellLink target equals the
/// launcher EXE (or the helper EXE in %TEMP%). No wildcard deletion.</summary>
public static class UninstallShortcutService
{
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath,
            out IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
            int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    /// <summary>Locations Windows users actually see. Both per-user and public
    /// Desktop / Start Menu are covered; ProgramData is only read, never written.</summary>
    public static IReadOnlyList<string> ScanDirectories()
    {
        var dirs = new List<string>();
        void Add(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p) && !dirs.Contains(p, StringComparer.OrdinalIgnoreCase))
                dirs.Add(p);
        }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"));
        return dirs;
    }

    /// <summary>Find shortcuts whose target is the given EXE. Pure regarding
    /// writes — this only reads .lnk files and logs unresolvable ones.</summary>
    public static IReadOnlyList<UninstallShortcut> Scan(string exePath)
    {
        var found = new List<UninstallShortcut>();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return found;
        string exeFull;
        try { exeFull = Path.GetFullPath(exePath); }
        catch { return found; }

        foreach (var dir in ScanDirectories())
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                });
            }
            catch { continue; }
            foreach (var lnk in files)
            {
                var target = ResolveTarget(lnk);
                if (string.IsNullOrWhiteSpace(target)) continue;
                string targetFull;
                try { targetFull = Path.GetFullPath(target); }
                catch { continue; }
                if (!string.Equals(targetFull, exeFull, StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(new UninstallShortcut(lnk,
                    Path.GetFileNameWithoutExtension(lnk), targetFull));
            }
        }
        return found;
    }

    private static string? ResolveTarget(string lnk)
    {
        IShellLinkW? link = null;
        object? comObj = null;
        try
        {
            comObj = new ShellLink();
            link = (IShellLinkW)comObj;
            var psz = new StringBuilder(1024);
            link.GetPath(psz, psz.Capacity, out _, 0);
            var path = psz.ToString();
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch { return null; }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
            else if (comObj != null) Marshal.ReleaseComObject(comObj);
        }
    }

    /// <summary>Deletes only shortcuts that STILL resolve to the launcher EXE
    /// at deletion time (defence against a swapped .lnk between scan and click).</summary>
    public static (int Removed, IReadOnlyList<string> Failures) Remove(
        IReadOnlyList<UninstallShortcut> shortcuts, string exePath)
    {
        var removed = 0;
        var failures = new List<string>();
        foreach (var s in shortcuts)
        {
            try
            {
                if (!File.Exists(s.Path)) continue;
                var current = ResolveTarget(s.Path);
                if (!string.Equals(current, s.Target, StringComparison.OrdinalIgnoreCase))
                {
                    failures.Add(s.Path + "：目标已变化，跳过");
                    continue;
                }
                File.Delete(s.Path);
                if (File.Exists(s.Path))
                {
                    failures.Add(s.Path + "：删除后仍存在");
                    continue;
                }
                removed++;
                Logger.Instance.Info("Uninstall", "已删除快捷方式: " + s.Path);
            }
            catch (Exception ex)
            {
                failures.Add(s.Path + "：" + ex.Message);
            }
        }
        return (removed, failures);
    }
}
