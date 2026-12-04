namespace AuroraCore.Services;

/// <summary>Round-114: the launcher is now SINGLE-DIRECTORY. Every file it owns
/// — config, instances, libraries, caches, logs, update staging — lives in the
/// EXE's own folder. There is no %APPDATA% installation any more.
///
/// Old %APPDATA%\AuroraLauncher data is NEVER migrated automatically: moving
/// gigabytes across drives behind the user's back is exactly how data gets
/// lost. The launcher only detects and reports the legacy path so the user can
/// decide whether to copy anything manually.</summary>
public static class SingleDirectoryPolicy
{
    /// <summary>The one and only data root: the folder containing the running
    /// EXE. Returns null only when the process path cannot be determined.</summary>
    public static string? ResolveRoot(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
            return string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) ? null : dir;
        }
        catch { return null; }
    }

    /// <summary>Legacy location from rounds before 114. Used only for the
    /// one-time notice — never as a read/write root.</summary>
    public static string LegacyRoot()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AuroraLauncher");

    /// <summary>True when a pre-114 installation left data behind. The notice
    /// is shown once per install (tracked by a marker in the new root).</summary>
    public static bool HasLegacyData()
    {
        var legacy = LegacyRoot();
        if (!Directory.Exists(legacy)) return false;
        try { return Directory.EnumerateFileSystemEntries(legacy).Any(); }
        catch { return false; }
    }

    public const string NoticeMarkerFileName = "legacy-notice-shown.txt";

    public static string NoticeMarkerPath(string root) => Path.Combine(root, NoticeMarkerFileName);

    public static bool ShouldShowNotice(string root)
        => HasLegacyData() && !File.Exists(NoticeMarkerPath(root));

    public static void MarkNoticeShown(string root)
    {
        try { File.WriteAllText(NoticeMarkerPath(root), DateTime.UtcNow.ToString("O")); }
        catch { /* best effort */ }
    }

    /// <summary>User-facing explanation for the settings page.</summary>
    public static string Describe(string root) =>
        $"单目录模式：所有启动器文件（配置 / 实例 / 缓存 / 日志 / 更新暂存）都保存在程序目录 {root}。" +
        "不写入系统用户目录，复制整个文件夹即可迁移。";
}
