# WorKit - Collection of tools

Windows x64 个人工作工具。0.1.1 提供托盘截图、跨屏框选、六种标注、图片浮窗和离线简体中文及英文识别。项目采用 [MIT](LICENSE) 许可。第三方组件和模型的许可见 [THIRD-PARTY.md](THIRD-PARTY.md)。

**使用**　完整解压本地交付的 `artifacts/WorKit-0.1.1-win-x64.zip`，双击 `WorKit.exe`，按 **Ctrl+Alt+A**。若被占用，请通过设置改键。详见 [使用说明](USAGE.md)、[0.1.1 验收报告](reports/verification-0.1.1/REPORT.md) 和 [0.1.0 历史记录](reports/verification/REPORT.md)。

工具栏右端依次为**取消、浮窗并复制、复制图片**。点击图钉后，选区的最终合成图同时出现在剪贴板和独立置顶浮窗中。青绿色双页按钮、Ctrl+C、Enter 和移动模式下双击选区只复制。保存 PNG 和取消截图都不创建浮图。

![实际工具栏在不同工具和缩放比例下的渲染](docs/toolbar-0.1.1.png)

按住图片内部可跨屏移动，拖动四边或角点等比缩放。可同时保留多张，点击其中一张将其置前。悬停时点右上角叉号，或选中后按 Esc，单独关闭该图。再次截图可直接框入已有浮图。移动、缩放和关闭不会改动剪贴板。退出托盘时释放所有浮图。

## 设计与模块

采用 C#、.NET 10 Windows Forms 和 Win32。托盘、输入法、保存对话框与热键使用 Windows 桌面能力。程序仅在触发截图时申请大图，在识别时创建推理会话。采用 [win-x64 自包含发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/#self-contained-deployment)，无需用户安装 .NET 或 Python。CPU 推理避免要求特定显卡。项目未引入通用插件系统。

| 入口 | 职责 |
| --- | --- |
| [Program.cs](src/Program.cs)、[Shell](src/Shell) | 进程入口、STA 消息循环、单实例、托盘、快捷键注册与持久化 |
| [Desktop.cs](src/Capture/Desktop.cs) | 虚拟桌面、显示器坐标、一次性屏幕采集及浮动区域布局 |
| [CaptureForm.cs](src/Capture/CaptureForm.cs)、[Overlay.cs](src/Capture/Overlay.cs)、[EditBar.cs](src/Capture/EditBar.cs) | 框选、移动、调整边缘、绘制状态，界面绘制、按键和命中区域 |
| [Editing](src/Editing) | 历史栈、矢量标注、像素化、文字图层替换、裁切 |
| [Interaction.cs](src/Capture/Interaction.cs)、[Outputs.cs](src/Capture/Outputs.cs)、[OcrPanel.cs](src/Capture/OcrPanel.cs) | 文字输入、后台识别与取消、结果面板、剪贴板和保存 |
| [PinForm.cs](src/Capture/PinForm.cs)、[PinGeometry.cs](src/Capture/PinGeometry.cs) | 独立图片窗口、悬停关闭、跨屏手势、等比缩放与可见区域约束 |
| [Ocr](src/Ocr)、[models](src/models) | PP-OCRv4 检测与识别、行排序、字符与空格解码、本地 ONNX 文件 |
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
    F --> I[PP-OCRv4 本地推理]
    I --> J[可选择文字的结果面板]
    J -->|返回编辑| E
```

### 维护要点

- 使用 [Per-Monitor V2](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows) 和 [虚拟桌面](https://learn.microsoft.com/en-us/windows/win32/gdi/the-virtual-screen)。通过 [BitBlt](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-bitblt) 将整个桌面复制一次。屏幕坐标减去虚拟桌面原点即为图中像素坐标，不逐屏重采样。显示器缩放只影响界面。显示布局变化时关闭本次编辑。
- 标注存储在整张冻结图的坐标系中。移动选区只改变裁切框。已提交标注就地重绘，撤销或修改时按顺序重建。马赛克按单元求当前合成像素均值。扩展工具时修改 Tool、MarkRenderer、EditBar 和手势分发，保留 Export 作为输出入口。
- [TrayApp](src/Shell/TrayApp.cs) 分开管理单个截图编辑窗与多张独立浮图。图钉与普通复制共用一次 Export 和 Outputs.Copy。复制失败不建窗，建窗失败时告知已复制并保留选区。成功时浮图只接管裁切位图，编辑器随即释放冻结图和画布。每次缩放从原图绘制。
- 浮图使用 [ShowWithoutActivation](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.showwithoutactivation?view=windowsdesktop-10.0) 显示。跨屏时通过 [DpiChanged](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.form.ondpichanged?view=windowsdesktop-10.0) 更新控件比例，保持图片物理尺寸。再次截图前释放鼠标捕获，刷新临时关闭按钮并等待[桌面合成](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmflush)，随后冻结桌面、置前编辑窗。浮图始终可见。
- [RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) 使用两个编号切换。新组合注册且设置写入成功后，才释放旧组合。禁用 F12 和 Alt+F4，不使用 Win 组合。图片使用 [Windows 剪贴板格式](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats) 中的 DIB 和额外 PNG 流。文字使用 Unicode 文本，成功交给 [SetClipboardData](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setclipboarddata) 后由系统管理内存。
- 本地 OCR 只接收独立裁切图。后台任务串行限制内存占用，按条带与文本行检查取消信号。结果面板关闭后忽略晚到的结果。除用户指定的 PNG 及快捷键设置外，不主动落盘用户数据。Windows 对剪贴板、文件对话框和输入法的处理取决于系统设置。
- 未来增加其他工具时，可在 src 下新建同级目录，由 TrayApp 添加入口并管理启动与释放。当前没有剪贴板监听、历史库、云端服务或后台录屏。

## 构建与验证

开发使用 Windows x64、PowerShell 7 和 .NET 10 x64 SDK。验收版本为 10.0.405，发布运行时为 10.0.16。依赖见 [项目文件](src/WorKit.csproj) 与 [NuGet 锁文件](src/packages.lock.json)。仓库使用 SHA-256 对象格式，构建配置禁用只接受 40 位提交号的 Source Link 查询，不更改 Git 历史。

在新 PowerShell 会话进入仓库根目录。环境脚本优先使用本地 `.work/dotnet`，将可指定的依赖缓存、临时文件放入项目内。已有图标和模型可直接构建。首次从干净源码构建需要访问 NuGet。

```powershell
. .\scripts\Environment.ps1
dotnet build tests/WorKit.Tests.csproj -c Release
& .\tests\bin\Release\net10.0-windows\win-x64\WorKit.Tests.exe
dotnet build tests/Desktop/Desktop.csproj -c Release
.\scripts\Package.ps1 -Name WorKit-local
.\scripts\VerifyPackage.ps1 -Name WorKit-local
```

本机已准备离线包源。需要离线重新构建时先执行以下命令，然后按上面的步骤为两项 build 增加 `--no-restore`，给 Package.ps1 增加 `-Offline`。本地源位于忽略目录 .work/feed，仅用于开发。

```powershell
. .\scripts\Environment.ps1
dotnet restore tests/WorKit.Tests.csproj --configfile .work/NuGet.Config -p:NuGetAudit=false
dotnet restore tests/Desktop/Desktop.csproj --configfile .work/NuGet.Config -p:NuGetAudit=false
```

- Package.ps1 验证两份模型的 SHA-256，再发布到新目录，复制使用说明、工具栏实图和许可证、整理 ZIP。默认名称为 `WorKit-0.1.1-win-x64`。请为后续构建换用未占用的名称。模型来源、原始文件名和哈希见第三方说明。图标源在 [Icon.ps1](scripts/Icon.ps1)，常规构建无需再生成。
- VerifyPackage.ps1 将 ZIP 解压两次并与原发布目录逐文件核对。在其中一个副本只增加测试入口与清单，使用包内库和模型执行验证。脚本本身不禁用网络。另一份干净副本用于真实桌面验收。
- **桌面验收会临时覆盖所有显示器、发送测试按键并替换系统剪贴板**。仅在已保存所需剪贴板内容、没有运行中的 WorKit、允许这些操作并可暂时停止键鼠输入时运行。传入 VerifyPackage 输出的全新桌面副本绝对路径，目录须在项目 .work 下。测试不会读取先前的剪贴板内容。

```powershell
& .\tests\Desktop\bin\Release\net10.0-windows\win-x64\Desktop.exe $desktopExe --allow-clipboard
```

测试工具查询 [Shell_NotifyIconGetRect](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shell_notifyicongetrect) 验证托盘，通过 [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) 触发快捷键。点击和拖动消息定向发送给测试实例，悬停测试会短暂移动系统光标并在结束时复位。每次截图前核对受控底图，仅允许已登记的测试浮图位于其上。测试比较普通复制与图钉命令的窗口数、剪贴板像素、六种标注的 PNG 和浮图画面，受控样图保存在专用解压目录中。
