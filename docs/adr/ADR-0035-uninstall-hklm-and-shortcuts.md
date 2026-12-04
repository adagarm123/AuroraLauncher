# ADR-0035：卸载覆盖 HKLM 注册表与快捷方式

- 状态：已采纳（含防线测试）
- 日期：2026-12-04
- 相关：ADR-0024（卸载残留根治）

## 背景

ADR-0024 的一键卸载刻意只扫 HKCU 的 5 个固定注册表键、不碰 HKLM、不管快捷方式，属于 fail-closed 权衡。用户复核后明确要求"确保完全卸载干净，包括启动器本体在不同文件夹的不同文件和注册表"，并选择：注册表 HKCU + HKLM 都扫；快捷方式纳入清理、默认勾选。

复核发现三个真实缺口：
1. 固定键名匹配漏掉 GUID / 带版本号命名的卸载登记项（真实安装器常见写法）。
2. 桌面 / 开始菜单快捷方式完全没清理。
3. 数据目录已清空、只剩 EXE 时，确认按钮被 `_plan.Targets.Count > 0` 卡死，无法卸载本体。

## 决策

1. **双 hive + 双视图**：`UninstallRegistryTarget` 增加 `Hive`；`Candidates` 扩到 10 项（HKCU/HKLM 各 5 项）。扫描与删除统一走 `OpenHive(hive)`。HKLM 扫描只读、不提权；仅删除时由 Windows 触发 UAC。
2. **动态发现卸载登记项**：枚举 `Software\Microsoft\Windows\CurrentVersion\Uninstall` 与 `Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall` 下的所有子键；`IsDiscoveredUninstallKey` 要求子键名或 DisplayName 含 Aurora **且** UninstallString/InstallLocation 指向本 EXE。删除时动态键只允许在这两个根下，杜绝任意键注入。
3. **删除后回读验证**：`Remove` 删除后重新打开键，确认值/子键真的消失；否则计为失败并如实报告。
4. **快捷方式**：新增 `UninstallShortcutService`，用 `IShellLinkW.GetPath` 解析 `.lnk` 真实目标，扫描用户/公共桌面与开始菜单（含 Programs）。只删目标等于本 EXE 的项；删除前再次解析防止 TOCTOU。默认勾选，UI 列出完整路径。
5. **只剩 EXE 也能卸载**：`OnConfirmChanged` / `OnConfirm` 改以 `OkButton.IsEnabled` 为唯一 gate，`hasWork` 包含"有 EXE"。
6. **如实报告**：结果消息分别给出文件、注册表、快捷方式的清理数与失败数，并说明 HKLM 可能提权。

## 后果

- HKLM 删除会弹 UAC；这是用户选择的代价，扫描阶段不受影响。
- 动态枚举增加一次注册表遍历，量级为几十个子键，可忽略。
- 快捷方式解析依赖 COM ShellLink；解析失败时安全跳过（不删），不会误伤。
- ADR-0024 的"绝不写 HKLM"被本 ADR 明确取代；其余 fail-closed 原则（白名单、两次确认、默认保留存档/Java）保持不变。

## 验证

- `--unit` 190/190、`--all` 197/197；机制防线 72→73。
- 新增断言：双 hive 白名单、Java 键即使在 HKLM 也不碰、GUID 卸载项识别、其它应用不被误认、动态键仅在 Uninstall 根下、快捷方式只认指向本 EXE、只剩 EXE 可确认、回读验证、结果文案如实报告提权。
- 旧断言"固定 5 项"/"绝不写 HKLM"/"没有可删文件不许确认"按新决策同步更新。
