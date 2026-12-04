namespace AuroraCore.Services;

/// <summary>Round-102 / 113: one registry entry the uninstaller may remove.
/// Hive is explicit so HKCU and HKLM targets can coexist in one plan.</summary>
public enum RegistryHiveChoice { CurrentUser, LocalMachine }

public sealed record UninstallRegistryTarget(string Key, string ValueName, string Reason,
    RegistryHiveChoice Hive = RegistryHiveChoice.CurrentUser)
{
    public bool IsValue => ValueName.Length > 0;
    public string Display => (Hive == RegistryHiveChoice.LocalMachine ? "HKLM\\" : "HKCU\\") +
                             (IsValue ? Key + " → " + ValueName : Key);
}

/// <summary>
/// Round-102: fail-closed registry allowlist. The launcher itself writes NO
/// registry keys today, but older installs / optional helpers may have left a
/// few, and users reported "注册表残留". Only these exact, Aurora-specific
/// locations may be touched — no wildcard sweeps, no vendor keys, no Java keys.
/// Everything here is pure so the allowlist is testable without touching the
/// machine's registry.
/// </summary>
public static class UninstallRegistryPolicy
{
    public const string AppKey = @"Software\AuroraLauncher";
    public const string ClassesKey = @"Software\Classes\AuroraLauncher";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AuroraLauncher";
    public const string AppPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\AuroraLauncher.exe";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "AuroraLauncher";

    public const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string WowUninstallRoot = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<UninstallRegistryTarget> Candidates => new[]
    {
        new UninstallRegistryTarget(AppKey, "", "AuroraLauncher 专属设置项"),
        new UninstallRegistryTarget(ClassesKey, "", "AuroraLauncher 文件关联"),
        new UninstallRegistryTarget(UninstallKey, "", "AuroraLauncher 卸载登记项 (HKCU)"),
        new UninstallRegistryTarget(AppPathsKey, "", "AuroraLauncher 应用路径登记 (HKCU)"),
        new UninstallRegistryTarget(RunKey, RunValueName, "AuroraLauncher 开机启动项"),
        // Round-113: HKLM variants for installs that were registered by an
        // elevated installer. Deletion triggers UAC; scan stays read-only.
        new UninstallRegistryTarget(AppKey, "", "AuroraLauncher 专属设置项 (HKLM)", RegistryHiveChoice.LocalMachine),
        new UninstallRegistryTarget(ClassesKey, "", "AuroraLauncher 文件关联 (HKLM)", RegistryHiveChoice.LocalMachine),
        new UninstallRegistryTarget(UninstallKey, "", "AuroraLauncher 卸载登记项 (HKLM)", RegistryHiveChoice.LocalMachine),
        new UninstallRegistryTarget(AppPathsKey, "", "AuroraLauncher 应用路径登记 (HKLM)", RegistryHiveChoice.LocalMachine),
        new UninstallRegistryTarget(RunKey, RunValueName, "AuroraLauncher 开机启动项 (HKLM)", RegistryHiveChoice.LocalMachine)
    };

    /// <summary>The Uninstall root is enumerated dynamically: real installers
    /// name their subkey with a GUID or a version suffix, so a fixed name
    /// misses them. A subkey qualifies ONLY when its name/DisplayName looks
    /// like Aurora AND its command points at this EXE — never a wildcard.</summary>
    public static bool IsDiscoveredUninstallKey(string subKeyName, string? displayName,
        string? uninstallCommand, string? installLocation, string exePath)
    {
        if (string.IsNullOrWhiteSpace(subKeyName)) return false;
        var nameHit = subKeyName.IndexOf("Aurora", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (displayName ?? "").IndexOf("Aurora", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!nameHit) return false;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var pathHit = (uninstallCommand ?? "").IndexOf(exePath, StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (installLocation ?? "").IndexOf(exePath, StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (uninstallCommand ?? "").IndexOf(Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase) >= 0;
        return pathHit;
    }

    public static bool IsAllowedKey(string key, RegistryHiveChoice hive = RegistryHiveChoice.CurrentUser)
        => Candidates.Any(t => t.Hive == hive && string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>A dynamically discovered Uninstall subkey is allowed only if
    /// it lives under one of the two known Uninstall roots.</summary>
    public static bool IsAllowedDiscoveredKey(string key)
        => key.StartsWith(UninstallRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
           key.StartsWith(WowUninstallRoot + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Run value is shared with every other program: delete only
    /// the one value whose command clearly points at THIS launcher.</summary>
    public static bool IsAllowedValue(string key, string valueName, string? data, string exePath)
    {
        if (!string.Equals(key, RunKey, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(valueName, RunValueName, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(data) || string.IsNullOrWhiteSpace(exePath)) return false;
        return data.IndexOf(Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Keys that can be removed without reading their contents: the
    /// namespace is already Aurora-specific. The Uninstall/App Paths keys need
    /// content verification, see <see cref="IsVerifiedKey"/>.</summary>
    public static bool NeedsVerification(string key)
        => string.Equals(key, UninstallKey, StringComparison.OrdinalIgnoreCase) ||
           string.Equals(key, AppPathsKey, StringComparison.OrdinalIgnoreCase);

    public static bool IsVerifiedKey(string key, string? displayName, string? command, string exePath)
    {
        if (!NeedsVerification(key)) return true;
        var nameHit = (displayName ?? "").IndexOf("Aurora", StringComparison.OrdinalIgnoreCase) >= 0;
        var pathHit = !string.IsNullOrWhiteSpace(exePath) &&
                      ((command ?? "").IndexOf(exePath, StringComparison.OrdinalIgnoreCase) >= 0 ||
                       (command ?? "").IndexOf(Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase) >= 0);
        // A key must look like ours AND, when a command exists, actually point
        // at our EXE. Missing command is fine (some entries only have a name).
        return nameHit && (string.IsNullOrWhiteSpace(command) || pathHit);
    }

    public static string Describe(UninstallRegistryTarget target)
        => "注册表：" + target.Display + "（" + target.Reason + "）";
}
