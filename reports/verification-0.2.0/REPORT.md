# WorKit 0.2.0 R2 验收报告

**交付包为 `artifacts/WorKit-0.2.0-win-x64-r2.zip`。** 2026-12-19 在本机完成包内自动化、受控双屏全量回归及 R2 解压副本的剪贴板专项复测。历史文字和图片、固定键 Alt+1 与 Alt+2 均在独立测试进程实际插入，校验位置、次数、内容及再次粘贴。尚未对所有第三方应用、权限组合和混合 DPI 真机逐项验证。

## 复核入口

- 源码基线为本地 `main` 的 `d7931fc3b075405a44373fbc34034204186ba36e504a887037b05413ad70ae77`，开发分支为 `feature/workit-clipboard`。原版本报告见 [0.1.1](../verification-0.1.1/REPORT.md) 和 [0.1.0](../verification/REPORT.md)。
- [包内测试记录](package.log)使用 ZIP 的运行时、应用 DLL 和模型，13 组全部通过。[全量桌面记录](desktop.log)来自同一修复源码的独立发布目录。[最终 ZIP 桌面记录](desktop-r2.log)来自新解压副本，执行新版剪贴板专项测试。所有样本均为 DEMO。测试给子进程指定独立的本地数据目录，不读取原剪贴板，退出时不尝试恢复其内容。
- 实际 WinForms 控件离屏渲染使用 DEMO 样本与模拟注册状态。已逐张检查[图片历史](../../docs/history-0.2.0.png)、[文字历史](../../docs/text-0.2.0.png)、[全局快捷键](../../docs/hotkeys-0.2.0.png)、[容量与位置](../../docs/preferences-0.2.0.png)和[固定内容](../../docs/slots-0.2.0.png)。使用方法见[说明](../../USAGE.md)，复现命令见[构建与验证](../../README.md#构建与验证)。
- 运行环境为 Windows x64、上下两块 2560 × 1600 屏幕，虚拟桌面 2560 × 3200，实测两个屏幕均为 168 DPI。使用项目本地 .NET SDK 10.0.405、离线 NuGet 源和锁文件。两个测试项目 Release 构建均为 0 警告、0 错误。

## 验收矩阵

“桌面”指实际 Windows 消息、独立应用进程和受控界面。“自动化”包含真实文件、当前用户 DPAPI、WinForms 离屏控件及真实 OCR 模型。明确标注的“模拟”仅测试对应规则。

| 编号 | 结果和证据 |
| --- | --- |
| K01、K04、K08、K10 | 桌面通过。默认 Alt+F1 打开截图，Alt+F2 打开面板，未绑定的 1、2 可注册。改为 Ctrl+Shift+F9、退出重启后生效，退出时核对已用测试键释放。 |
| K02、K03 | 自动化通过。无旧文件、旧默认、自定义、Alt+F2、Alt+9、失败保留原文件、未来版本拒绝覆盖。 |
| K05、K06、K07 | 模拟注册表通过。包括修改历史键、重复绑定、外部占用错误 1409、持久化失败回滚、键位互换和部分失败隔离。未让另一款真实软件争用。 |
| K09、K11 | 自动化验证所有注册均带 MOD_NOREPEAT、拒绝 Alt+F4 及 F12，未物理长按或触发系统关闭。 |
| C01～C03、C10、C11 | 桌面通过。原生编辑框和延迟提供的外部位图、Unicode、多行与制表符、原图逐像素校验、重启恢复。粘贴回写后索引哈希不变。 |
| C04～C08 | 桌面通过。核对普通复制、带六种标注的浮窗复制、OCR 所选与全部的索引更新，浮窗复制仅增加一份数据，PNG 保存与失败操作不改索引。取消截图核对系统剪贴板序列未变。 |
| C09、C12～C14、C17、C18 | 自动化通过。重复复制移至顶部，202 条测试及 9 份各 32 MiB 的内容跨越 256 MiB 限制，动态缩减上限、超大单条跳过、单条移除及清空后固定内容可重启读回。未对清空操作额外做真实系统剪贴板序列检查。 |
| C15、C16 | 桌面通过。暂停及恢复之间没有新增文件，恢复后新复制才收录。 |
| P01、P06～P09、P11、P15 | 桌面通过。原屏右侧工作区、悬停和绑定不改剪贴板、历史点击后在中间位置只插入一次、完整文字和图片、再次 Ctrl+V、写入被锁时不误贴。删除与主体的命中区域另有离屏测试。 |
| P02～P05、P14 | 自动化通过。五种位置 × 六种工作区 × 七档缩放，持久化往返、文字及图片预览实图。真实双屏同 DPI。未逐屏切换五种位置或实测异比缩放。 |
| P10 | 桌面验证 Esc 和再次按快捷键均关闭，12 次开合无额外粘贴。未单独实测外部鼠标点击。 |
| P12、P13 | R2 桌面验证原输入控件失效，备用编辑框未收到输入，所选文字留在剪贴板。模拟目标消失、换窗、换焦点、插入符变化、修饰键按住、权限不符和部分输入。未实测进程销毁或提升权限窗口。 |
| S01、S02、S04、S05、S13、S14 | 桌面通过。历史文字和图片分别绑定 1、2，重启后在受控编辑框插入，按 Ctrl+V 可再次粘贴。受控图片为外部 DEMO 位图，截图进入历史另测。 |
| S03、S06～S12 | 自动化通过。多行文字、10 个槽位的写入及读回、注册分发模拟、后续复制、移除来源、清空、淘汰、替换、解绑和释放。未手工逐键操作所有数字或逐个点击编辑对话框。 |

各项断言见 [ShellTests](../../tests/ShellTests.cs)、[HistoryTests](../../tests/HistoryTests.cs)、[ClipboardIoTests](../../tests/ClipboardIoTests.cs)、[InterfaceTests](../../tests/InterfaceTests.cs)、[LayoutTests](../../tests/LayoutTests.cs) 和 [Desktop](../../tests/Desktop/ClipboardChecks.cs)。

## 关键实测和局限

- 独立进程的原生多行编辑框接收文字。图片由该进程的受控编辑器插入内联对象并记录位置，比较所有 320 × 154 像素。另在 RichEdit 验证截图可粘贴。未覆盖 Word、浏览器、聊天软件和终端的所有输入语义，不能从 SendInput 返回值推断这些程序已接收内容。
- 全量桌面回归覆盖单实例、托盘双击、两屏正反向框选、移动和缩放选区、六种标注、撤销重做、输入法、保存 PNG、OCR 复制、剪贴板被锁后的截图重试、浮图八向缩放、跨屏拖动、重叠、再次截入和退出释放。真实模型的混合及马赛克样图把半角感叹号识别成了全角，原始对照保留在日志中。
- 受控测试确认 CanIncludeInClipboardHistory=0 时不收录。其他禁止标记和异常格式使用内存模拟。DPAPI 实测覆盖原件及缩略图、错熵拒绝、3840 × 2160 透明像素、索引或单条损坏、并发读写与目录不可用。无明文测试针对已知 DEMO 内容和 PNG 签名。未实际耗尽磁盘、断电、切换 Windows 账号或重启操作系统。
- 最终包测试中，200 条列表滚动与离屏绘制 196 步共 368 ms。按实际 ShowAt 的先布局后建句柄顺序，150 次离屏创建绘制释放的 GDI 对象为 48 → 50。相反顺序的诊断试验出现延迟回收，48 → 200，强制回收后为 51。最终测试不强制回收。真实桌面 12 次开合的 GDI 对象为 43 → 70，USER 为 35 → 35，句柄为 463 → 463，私有内存为 17 → 21 MiB。不能由短期试验推断长期占用稳定。没有进行长时间空闲 CPU 或全天压力测试。
- 初测中，测试源的 WinForms OLE 立即刷写曾报 0x800401D0。改用独立原生文字控件和保持存活的延迟 OLE 图片源，监听侧在工作线程短暂让出时间再核对序列。系统内容在采样之前被再次覆盖、持续占用或队列已满时仍可能漏记。未证实所有即时 OLE 写入方都不会遭遇该错误。
- 初次 0.2.0 构建在外部位图测试中发现额外 RGB 掩码被当成三个像素。修正后保留逐像素断言并增加带重复掩码和透明通道的回归用例。请使用带 **-r2** 后缀的交付包。

## 发布核验

- ZIP 为 68,549,227 字节，SHA-256 为 `804ECB1950AD8933DF19638DA8C8678854729390C7337115935143CE9ACB08BC`。脚本核对模型哈希，两次解压各 245 个文件，逐文件哈希一致。另查清单、说明、模型、许可证及隐私文件排除项。未打包用户设置、历史库、测试用例或构建目录。
- 两次独立发布的 227 个程序、依赖、JSON 和模型文件中，226 个逐字节一致。`WorKit.dll` 的文件哈希有差异，使用 PEReader 比较两份程序集的 894 个有实现的方法体，差异为 0。R2 解压副本独立完成了上述专项复测。自包含运行时仍使用本机已有的 VC++ 运行库，未在全新系统或物理断网环境另测。
- 技术依据见 [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey)、[AddClipboardFormatListener](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-addclipboardformatlistener)、[Clipboard Formats](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats)、[CryptProtectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata)、[SetForegroundWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow) 和 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)。
