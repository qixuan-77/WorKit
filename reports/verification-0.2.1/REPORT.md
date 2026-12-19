# WorKit 0.2.1 绑定窗口复测

2026-12-19 在本机复现了从剪贴板历史点击「绑定」后看不到弹窗、面板无法点击的问题。0.2.1 修复后，用最终 ZIP 中的应用库在上下两块显示器各打开弹窗 6 次，全部通过。操作均使用 DEMO 数据。

## 为什么看起来像卡死

旧版历史面板置顶，绑定窗口没有置顶。[修复前的窗口记录](before.log)显示，弹窗已经获得前台焦点，历史面板仍排在弹窗上方，而且已被禁用。十个数字键和「取消」按钮的中心都无法点到。Windows 的 [TopMost](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.topmost?view=windowsdesktop-10.0) 规则允许置顶窗口盖住普通前台窗口，而 [ShowDialog](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.showdialog?view=windowsdesktop-10.0) 会等待对话框关闭。

[历史面板](../../src/Clipboard/HistoryPanel.cs)现在在显示前让绑定窗口沿用面板的置顶状态。退出对话框时清除弹窗标记，并在面板仍可见时恢复列表焦点。历史数据、快捷键注册和粘贴逻辑保持原样。

此前的[桌面测试](../../tests/Desktop/ClipboardChecks.cs)通过窗口句柄直接触发按钮，漏掉了遮挡问题。[IsWindowVisible](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-iswindowvisible) 对被完全遮挡的窗口也可能返回真。现在测试会先核对前台窗口，再用 [WindowFromPoint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-windowfrompoint) 检查屏幕坐标处实际可点到的控件。

## 双屏复测

使用[独立窗口测试](../../tests/BindingTests.cs)及[构建与验证说明](../../README.md#构建与验证)中的 `--binding` 模式。两块屏幕的工作区均为 2476 × 1600，均为 168 DPI，顶部坐标分别为 0 和 1600。[包内复测记录](binding.log)中的第 0 行是图片，第 1 行是文字，键位 -1 表示取消。

| 检查 | 实测结果 |
| --- | --- |
| 弹窗位置和可点击性 | 12 次均位于来源屏幕工作区内，位于历史面板上方且拥有焦点。每次均验证 11 个按钮中心，遮挡数均为 0。 |
| 绑定、取消和返回 | 文字绑定 Alt+1，图片绑定 Alt+2。分别从图片和文字条目取消，十个键位均保持原值。每次返回后列表重新获得焦点，无粘贴回调。 |
| 已有内容替换 | 文字换图片、图片换文字均先拒绝再确认。共检查 8 次确认框，拒绝保留原值，确认只更新所选键位。 |

下图是用包内 WinForms 控件绘制的绑定窗口。内容和注册状态均为 DEMO。窗口遮挡由上面的坐标检查验证。

![DEMO 绑定图片时的快捷键窗口](binding.png)

## 发布包与验证范围

- 交付包为 `artifacts/WorKit-0.2.1-win-x64.zip`，共 68,549,367 字节，SHA-256 为 `5EBDF927E834D59FF23659DA9530A749B174385FD88B72FCA3706931BC53EEA2`。两次解压各 245 个文件的哈希均与发布目录一致。包内包含运行时、OCR 模型及许可，未发现个人设置、历史存储、测试程序或测试日志。
- 两个测试项目 Release 构建均为 0 警告、0 错误。[包内自动化记录](package.log)中 13 组均通过。OCR 两份样本的英文叹号识别为全角叹号，已保留原始比对结果。
- 本次显示实际窗口并只向测试控件发送消息，快捷键注册使用模拟实现。未读取用户历史，未读写系统剪贴板，未移动系统光标或注入键盘输入。未在本版重跑全量桌面测试、实际按 Alt+F2 或 Esc、对其他应用粘贴或实测混合 DPI。此前的[桌面验收](../verification-0.2.0/REPORT.md)对应 0.2.0 R2。
