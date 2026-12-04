using AuroraCore.Utils;
using Microsoft.Win32;

namespace AuroraCore.Services;

/// <summary>Round-102: reads and removes ONLY the exact registry locations
/// allowlisted by <see cref="UninstallRegistryPolicy"/>. The registry is
/// machine state, so the scan is read-only until the user explicitly ticks
/// the cleanup checkbox on the uninstall dialog.</summary>
public static class UninstallRegistryService
{
    public sealed record Removal(int Removed, int Failed, IReadOnlyList<string> Failures);

    /// <summary>Finds launcher-owned entries that actually exist. Never writes.
    /// Round-113: scans both HKCU and HKLM plus DYNAMICALLY named Uninstall
    /// subkeys (GUID/version suffix) — a fixed key name misses real installers.
    /// HKLM scanning is read-only and needs no elevation; only Remove triggers UAC.</summary>
    public static IReadOnlyList<UninstallRegistryTarget> Scan(string exePath)
    {
        var found = new List<UninstallRegistryTarget>();
        foreach (var candidate in UninstallRegistryPolicy.Candidates)
        {
            try
            {
                using var hive = OpenHive(candidate.Hive);
                if (candidate.IsValue)
                {
                    using var key = hive?.OpenSubKey(candidate.Key);
                    if (key?.GetValue(candidate.ValueName) is string data &&
                        UninstallRegistryPolicy.IsAllowedValue(candidate.Key, candidate.ValueName, data, exePath))
                        found.Add(candidate);
                    continue;
                }

                using var existing = hive?.OpenSubKey(candidate.Key);
                if (existing == null) continue;
                if (UninstallRegistryPolicy.NeedsVerification(candidate.Key))
                {
                    var display = existing.GetValue("DisplayName") as string;
                    var command = existing.GetValue("UninstallString") as string ??
                                  existing.GetValue("") as string;
                    if (!UninstallRegistryPolicy.IsVerifiedKey(candidate.Key, display, command, exePath)) continue;
                }
                found.Add(candidate);
            }
            catch (Exception ex)
            {
                Logger.Instance.Warn("Uninstall", $"注册表读取失败 {candidate.Display}: {ex.Message}");
            }
        }

        // Dynamic Uninstall subkeys under both hives and both 32/64 views.
        foreach (var hiveChoice in new[] { RegistryHiveChoice.CurrentUser, RegistryHiveChoice.LocalMachine })
        {
            try
            {
                using var hive = OpenHive(hiveChoice);
                foreach (var root in new[] { UninstallRegistryPolicy.UninstallRoot,
                                             UninstallRegistryPolicy.WowUninstallRoot })
                using (var parent = hive?.OpenSubKey(root))
                {
                    if (parent == null) continue;
                    foreach (var subName in parent.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = parent.OpenSubKey(subName);
                            if (sub == null) continue;
                            var display = sub.GetValue("DisplayName") as string;
                            var command = sub.GetValue("UninstallString") as string;
                            var location = sub.GetValue("InstallLocation") as string;
                            if (!UninstallRegistryPolicy.IsDiscoveredUninstallKey(
                                    subName, display, command, location, exePath)) continue;
                            var key = root + "\\" + subName;
                            found.Add(new UninstallRegistryTarget(key, "",
                                "AuroraLauncher 卸载登记项（动态发现：" + (display ?? subName) + "）", hiveChoice));
                        }
                        catch { /* one bad subkey must not abort the scan */ }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Instance.Warn("Uninstall", $"枚举卸载登记项失败 ({hiveChoice}): {ex.Message}");
            }
        }
        return found.DistinctBy(t => (t.Hive, t.Key, t.ValueName)).ToList();
    }

    private static RegistryKey? OpenHive(RegistryHiveChoice hive) => hive == RegistryHiveChoice.LocalMachine
        ? Registry.LocalMachine : Registry.CurrentUser;

    public static Removal Remove(IReadOnlyList<UninstallRegistryTarget> targets)
    {
        var removed = 0;
        var failed = 0;
        var failures = new List<string>();
        foreach (var t in targets)
        {
            // Re-check the allowlist at deletion time. Dynamic keys are only
            // allowed under the two known Uninstall roots.
            if (!UninstallRegistryPolicy.IsAllowedKey(t.Key, t.Hive) &&
                !UninstallRegistryPolicy.IsAllowedDiscoveredKey(t.Key))
            {
                failed++;
                failures.Add(t.Display + "：不在白名单");
                continue;
            }
            try
            {
                using var hive = OpenHive(t.Hive);
                if (hive == null) continue;
                if (t.IsValue)
                {
                    using var key = hive.OpenSubKey(t.Key, writable: true);
                    if (key == null) continue;
                    key.DeleteValue(t.ValueName, throwOnMissingValue: false);
                }
                else
                {
                    if (hive.OpenSubKey(t.Key) == null) continue;
                    hive.DeleteSubKeyTree(t.Key, throwOnMissingSubKey: false);
                }
                // Round-113: read back — "removed" must mean actually gone.
                using (var probe = hive.OpenSubKey(t.Key))
                {
                    if (probe != null && (t.IsValue
                        ? probe.GetValueNames().Contains(t.ValueName, StringComparer.OrdinalIgnoreCase)
                        : true))
                    {
                        failed++;
                        failures.Add(t.Display + "：删除后仍存在（权限不足或被占用）");
                        continue;
                    }
                }
                removed++;
                Logger.Instance.Info("Uninstall", "已清理 " + t.Display + "（" + t.Reason + "）");
            }
            catch (Exception ex)
            {
                failed++;
                failures.Add(t.Display + "：" + ex.Message);
                Logger.Instance.Warn("Uninstall", "注册表清理失败 " + t.Display + ": " + ex.Message);
            }
        }
        return new Removal(removed, failed, failures);
    }
}
