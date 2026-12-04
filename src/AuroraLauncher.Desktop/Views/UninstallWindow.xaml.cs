using System.Windows;
using AuroraCore.Services;

namespace AuroraLauncher.Desktop.Views;

/// <summary>Round-99: every destructive path is listed in full and the user
/// must tick an explicit acknowledgement. Changing the save/Java switches
/// REBUILDS the plan, so the list always matches what will actually happen.</summary>
public partial class UninstallWindow : Window
{
    private readonly string _root;
    private readonly string? _exe;
    private readonly bool _portable;
    private readonly IReadOnlyList<string> _entries;
    // Assigned by Rebuild() inside the constructor before any handler runs.
    private UninstallPlan _plan = null!;

    public UninstallPlan ResultPlan => _plan;

    /// <summary>Round-102: registry cleanup is opt-out, but strictly allowlisted.</summary>
    public bool ResultRemoveRegistry => RemoveRegistryBox.IsChecked == true;

    private readonly IReadOnlyList<UninstallShortcut> _shortcuts;

    public UninstallWindow(string root, string? exe, bool portable, IReadOnlyList<string> entries)
    {
        InitializeComponent();
        _root = root;
        _exe = exe;
        _portable = portable;
        _entries = entries;
        _shortcuts = UninstallShortcutService.Scan(exe ?? "");
        ShortcutHintText.Text = _shortcuts.Count == 0
            ? "当前未检测到指向本启动器的快捷方式。"
            : "检测到 " + _shortcuts.Count + " 个：" + string.Join("、", _shortcuts.Select(s => s.DisplayName));
        var regEntries = UninstallRegistryService.Scan(exe ?? "");
        RegistryHintText.Text = (regEntries.Count == 0
            ? "当前未检测到属于启动器的注册表项。"
            : "检测到 " + regEntries.Count + " 项：" + string.Join("、", regEntries.Select(r => r.Display))) +
            "（含 HKLM，删除时可能请求管理员权限）";
        Rebuild();
    }

    private void Rebuild()
    {
        _plan = UninstallPolicy.BuildPlan(new UninstallRequest(
            _root, _exe, _portable,
            DeleteSavesBox.IsChecked == true,
            DeleteJavaBox.IsChecked == true,
            _entries,
            DeleteShortcutsBox.IsChecked == true,
            _shortcuts));
        TargetList.ItemsSource = _plan.Targets;
        KeepList.ItemsSource = _plan.Kept;
        WarningText.Text = UninstallPolicy.Warning(_plan);
        OnConfirmChanged(null, null);
    }

    private void OnOptionsChanged(object sender, RoutedEventArgs e) => Rebuild();

    private void OnConfirmChanged(object? sender, RoutedEventArgs? e)
    {
        // Round-113: an already-clean data root left only the EXE (plus maybe
        // registry/shortcuts). Blocking on Targets.Count>0 made self-removal
        // impossible in exactly that case.
        var hasWork = _plan.Targets.Count > 0 || !string.IsNullOrWhiteSpace(_exe) ||
                      (_shortcuts.Count > 0 && DeleteShortcutsBox.IsChecked == true);
        OkButton.IsEnabled = ConfirmBox.IsChecked == true && hasWork;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (!OkButton.IsEnabled) return;
        DialogResult = true;
        Close();
    }
}
