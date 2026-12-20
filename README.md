# WorKit - Collection of tools

Windows x64 个人工作工具。0.3.0 新增可选的本地通用大模型和截图 AI 生图。跨屏截图、六种标注、浮图、离线中英文 OCR、加密剪贴板历史和快捷粘贴均可独立使用。项目采用 [MIT](LICENSE) 许可，组件和模型许可见 [第三方说明](THIRD-PARTY.md)。

**开始使用**　完整解压 `artifacts/WorKit-0.3.0-win-x64-r2.zip` 到新目录，双击 `WorKit.exe`。按 **Alt+F1** 截图，按 **Alt+F2** 打开历史。若快捷键被占用，请通过设置改键。升级前请保存需要的浮图，从托盘退出旧版。新版沿用已有设置、历史和固定内容。请使用 r2 修订包，其中修复了程序化填入文字后生成按钮仍为灰色、取消更新后模型状态误判和部分已标注图表的分类错配问题。

[使用说明与排障](USAGE.md) · [0.3.0 验证记录](reports/verification-0.3.0/REPORT.md) · [0.2.1 绑定窗口复测](reports/verification-0.2.1/REPORT.md) · [0.2.0 验收报告](reports/verification-0.2.0/REPORT.md) · [0.1.1 验收报告](reports/verification-0.1.1/REPORT.md) · [0.1.0 历史记录](reports/verification/REPORT.md)

## 剪贴板与全局快捷键

| 组合 | 默认行为 |
| --- | --- |
| Alt+F1 | 开始截图 |
| Alt+F2 | 在原输入窗口所在显示器打开或收起历史面板 |
| Alt+0～9 | 主键盘数字行，直接粘贴固定文字或图片。未绑定不注册 |
| Alt+F3、Alt+F5～F11 | 暂未分配 |
| Alt+F4、Alt+F12 | 不占用 |

默认记录启动后的新复制。最新内容在上，悬停预览，单击条目请求一次粘贴，Esc 取消。可在托盘、历史面板或设置中暂停。恢复不补录。按需绑定条目，或在「设置 → 快捷粘贴」编辑多行文本、从历史选取图文及解除绑定。原窗口失效、焦点或权限不符时保留已写入的内容，提示手动粘贴。复制敏感信息前请先暂停记录，应用无法自动识别所有密码或验证码。

以下为使用 DEMO 数据离屏渲染的实际 WinForms 控件。面板支持右侧、左侧、上方、下方及居中。另见[文字预览](docs/text-0.2.0.png)、[全局快捷键](docs/hotkeys-0.2.0.png)及[容量与位置](docs/preferences-0.2.0.png)。

![历史与大图预览](docs/history-0.2.0.png)

![快捷粘贴设置](docs/slots-0.2.0.png)

## 截图与浮图

工具栏右端依次为**取消、图钉、AI、复制图片**。点击图钉后，选区的最终合成图同时出现在剪贴板和独立置顶浮窗中。青绿色双页按钮、Ctrl+C、Enter 和移动模式下双击选区只复制。保存 PNG 和取消截图都不创建浮图。

![截图工具栏，上排未安装模型，下排 AI 可用](docs/toolbar-0.3.0.png)

按住图片内部可跨屏移动，拖动四边或角点等比缩放。可同时保留多张，点击其中一张将其置前。悬停时点右上角叉号，或选中后按 Esc，单独关闭该图。再次截图可直接框入已有浮图。移动、缩放和关闭不会改动剪贴板。退出托盘时释放所有浮图。

## 截图 AI 生图

1. 右键托盘，进入 [设置 → AI 模型](docs/ai-0.3.0.png)，点击「下载模型」。基础包包含推理运行库和 OCR 模型，大模型由用户主动下载。模型未就绪时 AI 按钮置灰，悬停可查看原因。
2. 框选表格、含数据的文字、统计图、流程图或架构图，点击 **AI**。截图编辑器关闭，[独立输入窗](docs/prompt-0.3.0.png) 只保留含标注和马赛克的合成选区。输入「按销售额降序画横向条形图」或「纵向重画并保留判断分支」等要求。空白时「生成」不可用，输入后点「生成」或按 **Ctrl+Enter**。推理时可继续使用桌面，按 Esc 取消任务。
3. 成功后复制生成图并默认展示置顶浮图。关闭「AI 生成图片后自动显示浮窗」仍会自动复制，手动图钉行为不变。若提交后剪贴板有变化或被占用，窗口保留生成图，可点「复制生成图片」取用。

统计图支持柱状图、分组柱状图、横向条形图、折线图和饼图。原图无数值标签时，仅在单系列图的刻度与图形位置可交叉核实时估算，成图标明「估算值」。依据不足时停止生成。单次指令只输出图片，请对照原图复核数值、单位、箭头和层级。

**资源与隐私**　[Qwen3-VL-4B-Instruct](THIRD-PARTY.md) 使用 Q4_K_M 量化和 Q8_0 视觉投影，合计 2,951,255,968 字节（约 2.75 GiB）。建议使用 16 GiB 或以上内存的电脑，预留 4 GiB 磁盘空间和 6 GiB 可用内存。安装后可完全离线使用 CPU 推理。WorKit 不上传选区和指令，不保存对话或中间截图。复制成功的生成图按原有剪贴板策略收录，敏感内容请先暂停记录。

## 设计与模块

采用 C#、.NET 10 Windows Forms 和 Win32。托盘、输入法、保存对话框与热键使用 Windows 桌面能力。剪贴板图片按需解码，截图时冻结桌面，识别时创建推理会话。采用 [win-x64 自包含发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/#self-contained-deployment)，无需用户安装 .NET 或 Python。CPU 推理避免要求特定显卡。项目未引入通用插件系统。

| 入口 | 职责 |
| --- | --- |
| [Program.cs](src/Program.cs)、[Shell](src/Shell) | 进程入口、STA 消息循环、单实例、托盘、快捷键注册与持久化 |
| [Hotkey.cs](src/Shell/Hotkey.cs)、[AppSettings.cs](src/Shell/AppSettings.cs)、[ClipboardController.cs](src/Shell/ClipboardController.cs) | 注册与回滚、版本化设置、迁移、协调绑定与容量变更 |
| [ClipboardMonitor.cs](src/Clipboard/ClipboardMonitor.cs)、[ClipboardNative.cs](src/Clipboard/ClipboardNative.cs)、[ClipboardFormats.cs](src/Clipboard/ClipboardFormats.cs) | 变化通知与工作队列、系统剪贴板读写、隐私标记和格式解析 |
| [HistoryStore.cs](src/Clipboard/HistoryStore.cs)、[HistoryFiles.cs](src/Clipboard/HistoryFiles.cs)、[HistoryContent.cs](src/Clipboard/HistoryContent.cs) | 历史和固定槽位、加密索引、内容及缩略图 |
| [PasteTarget.cs](src/Clipboard/PasteTarget.cs)、[PasteService.cs](src/Clipboard/PasteService.cs) | 目标窗口和焦点校验、完整性级别、单次粘贴与手动回退 |
| [HistoryPanel.cs](src/Clipboard/HistoryPanel.cs)、[HistoryPanelList.cs](src/Clipboard/HistoryPanelList.cs)、[ShortcutForm.cs](src/Shell/ShortcutForm.cs)、[SettingsSlots.cs](src/Shell/SettingsSlots.cs) | 历史列表与预览、统一设置、固定内容管理 |
| [Desktop.cs](src/Capture/Desktop.cs) | 虚拟桌面、显示器坐标、一次性屏幕采集及浮动区域布局 |
| [CaptureForm.cs](src/Capture/CaptureForm.cs)、[Overlay.cs](src/Capture/Overlay.cs)、[EditBar.cs](src/Capture/EditBar.cs) | 框选、移动、调整边缘、绘制状态，界面绘制、按键和命中区域 |
| [Editing](src/Editing) | 历史栈、矢量标注、像素化、文字图层替换、裁切 |
| [Interaction.cs](src/Capture/Interaction.cs)、[Outputs.cs](src/Capture/Outputs.cs)、[OcrPanel.cs](src/Capture/OcrPanel.cs) | 文字输入、后台识别与取消、结果面板、剪贴板和保存 |
| [PinForm.cs](src/Capture/PinForm.cs)、[PinGeometry.cs](src/Capture/PinGeometry.cs) | 独立图片窗口、悬停关闭、跨屏手势、等比缩放与可见区域约束 |
| [Ocr](src/Ocr)、[models](src/models) | PP-OCRv4 检测与识别、行排序、字符与空格解码、本地 ONNX 文件 |
| [AiService](src/Ai/AiService.cs)、[ModelStore](src/Ai/ModelStore.cs)、[LlamaEngine](src/Ai/LlamaEngine.cs) | 共享推理、下载与校验、llama.cpp 进程生命周期 |
| [AiPrompt](src/Capture/AiPrompt.cs)、[ChartGenerator](src/Charts/ChartGenerator.cs)、[Charts](src/Charts) | 指令与结果交付、结构化提取、数值和关系校验、统计图与关系图绘制 |
| [tests](tests)、[tests/Desktop](tests/Desktop) | 合成图测试、实际模型推理和 Windows 跨进程桌面验收 |

```mermaid
flowchart LR
    A[托盘或全局热键] --> B[冻结虚拟桌面]
    B --> C[原始图与标注历史]
    C --> D[合成位图 Frame]
    D --> E[编辑预览]
    U[遮罩、尺寸与工具栏] --> E
    D --> F[Export 按选区裁切]
    F --> G[剪贴板 DIB 与 PNG]
    G -->|图钉命令且复制成功| K[浮窗接管裁切图]
    K -->|再次截图时保留可见图片| B
    F --> H[另存为 PNG]
    F -->|AI| V[关闭截图并输入指令]
    V --> W[本地视觉模型提取结构]
    W --> X[校验数据和关系后绘图]
    X -->|剪贴板未变化且可写| G
    X -->|冲突或占用| Y[保留生成图供手动复制]
    X -->|按设置| Z[生成图浮窗]
    F --> I[PP-OCRv4 本地推理]
    I --> J[可选择文字的结果面板]
    J -->|返回编辑| E
    G --> L[剪贴板通知]
    J -->|复制文字| L
    M[其他应用复制] --> L
    L --> N[检查隐私标记与数据格式]
    N --> O[去重与加密存储]
    O --> P[历史面板]
    O --> Q[数字键固定内容]
    P --> S[回写并排除重复收录]
    Q --> S
    S --> T[核对焦点与权限后请求粘贴]
```

### 复用本地 AI

[TrayApp](src/Shell/TrayApp.cs) 持有一个 `AiService`。新功能调用 `await service.CompleteAsync(new AiRequest(systemPrompt, instruction, selection, jsonSchema), token, progress)`。纯文本可只传前两个参数，图像调用方须保留位图至请求结束。各次请求独立构造消息，服务检查 JSON 语法，业务层负责约束和核验字段。截图业务由本地绘图组件生成图片，不执行模型输出的代码。

- [ModelStore](src/Ai/ModelStore.cs) 依照内置版本和哈希将文件保存在 `%LOCALAPPDATA%\WorKit\AI`，可续传并复用同一权重。更新按当前清单检查与修复。替换模型时同步核对许可、视觉投影、哈希、输出约束和真实样例。
- 启动时检查本地文件，按需启动 llama.cpp。进程限本机回环地址，使用随机端口及访问密钥。最多接收四个任务，串行推理，含排队和加载限时四分钟，空闲约两分钟卸载。取消或退出时终止相关推理，Windows 作业对象负责子进程清理。
- 提交时记录剪贴板序列号，自动复制前在打开剪贴板后复核。复制和展示浮图分别处理，暂停历史不影响写入。

### 维护要点

- 使用 [Per-Monitor V2](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows) 和 [虚拟桌面](https://learn.microsoft.com/en-us/windows/win32/gdi/the-virtual-screen)。通过 [BitBlt](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-bitblt) 将整个桌面复制一次。屏幕坐标减去虚拟桌面原点即为图中像素坐标，不逐屏重采样。显示器缩放只影响界面。显示布局变化时关闭本次编辑。
- 标注存储在整张冻结图的坐标系中。移动选区只改变裁切框。已提交标注就地重绘，撤销或修改时按顺序重建。马赛克按单元求当前合成像素均值。扩展工具时修改 Tool、MarkRenderer、EditBar 和手势分发，保留 Export 作为输出入口。历史布局见 [0.1.1 工具栏实图](docs/toolbar-0.1.1.png)。
- [TrayApp](src/Shell/TrayApp.cs) 分开管理单个截图编辑窗与多张独立浮图。图钉与普通复制共用一次 Export 和 Outputs.Copy。复制失败不建窗，建窗失败时告知已复制并保留选区。成功时浮图只接管裁切位图，编辑器随即释放冻结图和画布。每次缩放从原图绘制。
- 浮图使用 [ShowWithoutActivation](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.showwithoutactivation?view=windowsdesktop-10.0) 显示。跨屏时通过 [DpiChanged](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.ondpichanged?view=windowsdesktop-10.0) 更新控件比例，保持图片物理尺寸。再次截图前释放鼠标捕获，刷新临时关闭按钮并等待[桌面合成](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmflush)，随后冻结桌面、置前编辑窗。浮图始终可见。
- [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) 为不同组合分配独立编号和 MOD_NOREPEAT，支持已有键位互换。新组合注册且设置写入成功后，才释放旧组合。禁用 F12 和 Alt+F4，不使用 Win 组合。图片使用 [Windows 剪贴板格式](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats) 中的 DIB 和额外 PNG 流。文字使用 Unicode 文本，成功交给 [SetClipboardData](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setclipboarddata) 后由系统管理内存。
- 本地 OCR 只接收独立裁切图。后台任务串行限制内存占用，按条带与文本行检查取消信号。结果面板关闭后忽略晚到的结果。OCR 与截图复制都通过系统剪贴板统一收录，单独保存 PNG、移动浮图或取消操作不增加历史。Windows 对剪贴板、文件对话框和输入法的处理取决于系统设置。
- 非内容设置在 `%LOCALAPPDATA%\WorKit\WorKit.settings.json`。首次无新版设置时兼容程序旁的 `WorKit.hotkey`，旧默认 Ctrl+Alt+A 迁移至 Alt+F1，保留自定义和原文件。旧截图若用 Alt+F2 则优先截图，提示更换冲突键。新版设置先写同目录临时文件，再替换。
- [变化通知](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-addclipboardformatlistener)结合[序列号](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclipboardsequencenumber)，启动与恢复时只记当前序列。检查[禁止历史记录标记](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats)，排除文件拖放，按 PNG、Unicode、DIBV5/DIB 优先级读取一份表示。历史回写附带排除标记并检查所有者。后台待处理队列限 64 条和约 256 MiB，短时占用重试，快速覆盖可能漏记。
- `%LOCALAPPDATA%\WorKit\WorKit.data\` 下按当前 Windows 用户 [DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) 分别保护索引、完整内容、缩略图。普通历史按类型及 SHA-256 去重，重复复制移到顶部，直到满足 200 条和 256 MiB 两个默认限制。容量按 UTF-8 或完整 PNG 统计，固定槽位另持引用，普通历史清空后仍可用。先写加密内容再原子更换版本化索引，回收失去引用的文件。索引损坏或版本不受支持时保留数据并停写。
- [前台激活](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow)可能被系统拒绝。保存并复核 PID、线程、窗口、[焦点和可用的插入符信息](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguithreadinfo)。确认剪贴板仍属于本次写入且修饰键已释放后用 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) 发送一次 Ctrl+V。遵守 UIPI，不提升权限、不自动按 Enter。按键入队不能证明目标接受内容。

## 构建与验证

开发使用 Windows x64、PowerShell 7 和 .NET 10 x64 SDK。验收版本为 10.0.405，发布运行时为 10.0.16。依赖见 [项目文件](src/WorKit.csproj) 与 [NuGet 锁文件](src/packages.lock.json)。仓库使用 SHA-256 对象格式，构建配置禁用只接受 40 位提交号的 Source Link 查询，不更改 Git 历史。

在新 PowerShell 会话进入仓库根目录。环境脚本优先使用本地 `.work/dotnet`，将可指定的依赖缓存、临时文件放入项目内。首次构建需要访问 NuGet 和 GitHub。[PrepareAi.ps1](scripts/PrepareAi.ps1) 获取 llama.cpp b13494 Windows x64 CPU 发行包，验证压缩包和[文件清单](scripts/llama-b13494.sha256)，将运行库放入 `.work/llama-b13494`，不下载大模型。

```powershell
. .\scripts\Environment.ps1
.\scripts\PrepareAi.ps1
dotnet build tests/WorKit.Tests.csproj -c Release
& .\tests\bin\Release\net10.0-windows\win-x64\WorKit.Tests.exe
dotnet build tests/Desktop/Desktop.csproj -c Release
.\scripts\Package.ps1 -Name WorKit-local
.\scripts\VerifyPackage.ps1 -Name WorKit-local
```

离线构建需预先缓存推理发行包、`.work/feed` 和 `.work/NuGet.Config`。先按下列步骤还原，再为上面的两个 build 增加 `--no-restore`，给 PrepareAi.ps1 和 Package.ps1 增加 `-Offline`。

```powershell
. .\scripts\Environment.ps1
dotnet restore tests/WorKit.Tests.csproj --configfile .work/NuGet.Config -p:NuGetAudit=false
dotnet restore tests/Desktop/Desktop.csproj --configfile .work/NuGet.Config -p:NuGetAudit=false
```

- [Package.ps1](scripts/Package.ps1) 调用 PrepareAi，校验两份 OCR 模型的 SHA-256，再发布到新目录并打包使用说明、界面图片和许可证。默认名称为 `WorKit-0.3.0-win-x64`，后续构建请改用未占用的名称。包内排除 GGUF 权重和用户数据。图标源在 [Icon.ps1](scripts/Icon.ps1)。
- [VerifyPackage.ps1](scripts/VerifyPackage.ps1) 两次解压 ZIP 并逐文件比对。在一个副本增加测试入口和清单，使用包内库和 OCR 模型验证。脚本本身不禁用网络。
- [真实 AI 验证](tests/AiVerification.cs) 与默认测试分开。测试入口的 `--ai-real` 参数需指定项目 `.work` 内已安装模型的隔离用户目录及全新输出目录，均使用绝对路径。查看 [DEMO 输入、结构化结果和成图](reports/verification-0.3.0/DEMO-R2/) 及 [推理记录](reports/verification-0.3.0/inference-r2.log)。
- [安装器验证](tests/AiInstallReplay.cs) 的 `--ai-install-replay` 用本地权重模拟分段 HTTP 响应。`--ai-install-resume` 会联网向官方源请求两个文件各自最后 1 MiB。两者均需显式传入项目内 `.work/ai-verify/profile` 和 `.work` 下全新的输出目录，均使用绝对路径。日常无参数测试不需要网络或模型。

### 桌面验收风险

**请勿在日常工作桌面运行全屏验收。** [桌面测试](tests/Desktop) 会覆盖所有显示器、模拟键鼠并替换系统剪贴板。隔离测试用户目录无法隔离这些操作。本次 [AI 桌面验收](reports/verification-0.3.0/ai-desktop.log) 曾卡在全屏 DEMO，Esc 未能退出，用户重启了电脑。该次验收中断，离屏检查和模型推理记录均不能证明真实桌面交付流程通过。

修订后的测试在 AI 输入前释放所有测试底图，检查按钮启用和提交状态。底图支持 Esc、单击及独立超时，`Desktop.exe --guard-test` 用模拟信号验证这些路径，无需启动 WorKit。独立桌面仍与同一窗口站共享剪贴板，因此 [隐藏桌面测试](tests/AiDemoDesktop.cs) 只向内存回调交付图片。[原生剪贴板专项](tests/AiIsolated.cs) 必须成功创建全新的非交互窗口站才允许继续，失败时不回退到当前窗口站。

绑定窗口专项测试也会短暂显示置顶面板。全屏测试使用 [Shell_NotifyIconGetRect](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shell_notifyicongetrect) 核查托盘，通过 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) 触发快捷键，核对粘贴次数、内容、截图标注与浮图像素。仅在获授权、可独立恢复的专用 Windows 环境评估，执行前需验证退出和超时清理机制。
