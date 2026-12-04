# ADR-0036：单目录存储（所有文件在 EXE 文件夹）

- 状态：已采纳（含防线测试）
- 日期：2026-12-04
- 相关：ADR-0012（存储白名单）、ADR-0035（卸载）

## 背景

此前启动器默认把数据写到 `%APPDATA%\AuroraLauncher`，只有在 EXE 旁放 `portable.txt` 或 `config.json` 时才进入便携模式。用户明确要求："所有文件都放在 exe 文件夹下，不要分别存储到别的文件夹"。经确认选择：**强制单目录** + **旧数据只提示不迁移**。

复核还发现诊断包固定写到 `文档\AuroraLauncher`，是唯一一个绕开数据根的输出。

## 决策

1. **数据根永远 = EXE 所在文件夹**：`SingleDirectoryPolicy.ResolveRoot(exePath)` 返回 EXE 目录；`LauncherConfig.Load()` 无条件采用，`DataRootPolicy.DefaultRoot()` 同步。`portable.txt` 不再需要——`PortableModePolicy` 保留为底层工具（历史实现与测试仍可用），但不再控制默认行为。设置页存储位置改为只读展示，端口径统一为「单目录」。
2. **诊断包归位**：从 `Environment.SpecialFolder.MyDocuments` 改为 `RootDirectory/diagnostics/`，并加入卸载白名单 `OwnedDirectories`，避免卸载残留。
3. **旧数据只提示不迁移**：`SingleDirectoryPolicy.HasLegacyData()` 检测 `%APPDATA%\AuroraLauncher` 是否非空；`ShouldShowNotice` + `MarkNoticeShown` 保证每个安装只提示一次；启动时用 toast + 日志告知路径并明确"未自动迁移"。**绝不自动复制**——跨盘搬数 GB 实例、同名覆盖都可能丢数据。
4. **卸载链路同步**：`diagnostics/` 进白名单；卸载对话框的单目录说明与实际一致。

## 后果

- 复制到 U 盘 / 另一台机器：整个文件夹自带全部数据，无需 marker。
- 若 EXE 放在只读目录（如 Program Files），启动器将无法写入数据——这是单目录模式的固有限制，需把整个文件夹放到可写位置。
- 已经用 `%APPDATA%` 的用户首次升级会看到一次性提示；旧数据原封不动保留，不存在丢失风险。
- 测试隔离机制 `LauncherConfig.UseTestRoot` 仍有效（测试环境显式覆盖根）。

## 验证

- `--unit` 191/191、`--all` 198/198；机制防线 73→74。
- 新增断言：数据根永远取 EXE 目录、DefaultRoot 同步、旧数据只检测/一次性提示不迁移、诊断包不写 MyDocuments、设置页只读单目录、diagnostics 进卸载白名单。
