# WorKit 0.3.0 Windows x64 验证记录

**交付文件为 `artifacts/WorKit-0.3.0-win-x64-r2.zip`。** 项目在 `feature/ai-generate` 上从 0.2.1 增量开发，起点为 `8cf71c6`。保留了原有发行包及本次第一次打包的 0.3.0。r2 修复了整段填字后生成按钮仍置灰、取消更新错误恢复可用状态、部分数据标签和分类错配三个问题。

**验收结论为部分通过。** r2 构建成功，19 组自动化测试与 14 组真实视觉模型 DEMO 均符合对应断言。系统剪贴板与真实双屏的 AI 联合验收中断，不能据此声明所有桌面交互通过。下文区分第一次打包的桌面记录、r2 实测、离屏控件以及测试替身。

## 交付与构建

| 项目 | 结果 |
| --- | --- |
| ZIP | 89,657,946 字节，约 85.50 MiB |
| SHA-256 | `3672B0522423F5D87DC66D5B0F14AAE87CE768D1867C5D68366E62683F5E7EF0` |
| 展开后 | 277 个文件，195,025,904 字节。两个全新解压目录均逐个校验文件数量和 SHA-256 |
| 平台 | Windows NT 10.0.26300.0，PowerShell 7.7.0，.NET SDK 10.0.405，.NET 与 Windows Desktop 运行时 10.0.16，win-x64 自包含 |
| 依赖 | ONNX Runtime CPU 1.20.1 与 PP-OCRv4，另有 23 个经清单校验的推理运行库文件及声明。包内无 GGUF、大模型下载片段、测试程序、调试符号、个人设置或剪贴板历史 |
| 可复核记录 | [构建、解压及自动化](package-r2.log) · [内容与哈希](manifest-r2.log) · [推理库清单](../../scripts/llama-b13494.sha256) · [许可与官方来源](../../THIRD-PARTY.md) |

[打包脚本](../../scripts/Package.ps1) 在项目内的新目录发布，拒绝覆盖现有包。[包验证脚本](../../scripts/VerifyPackage.ps1) 仅向第二份解压目录另加 4 个测试入口文件。测试加载该 ZIP 中的 WorKit.dll、coreclr、ONNX 原生库、托管程序集与模型。运行库、使用说明与许可均来自 ZIP。未在全新 Windows 虚拟机验证。实测使用了本机 Microsoft VC++ 14.50.35719.0 系统库，未将系统目录的 DLL 复制入包，详见[第三方说明](../../THIRD-PARTY.md)。

## 技术选择与边界

对照了 Qwen 官方 [2B GGUF](https://huggingface.co/Qwen/Qwen3-VL-2B-Instruct-GGUF) 和 [4B GGUF](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF) 的图文输入说明、文件、许可及 llama.cpp 集成方法。2B 的同类量化组合磁盘开销更低，4B 的 Q8_0 主模型单文件约 4.28 GB。考虑中文图表、分支关系和同一服务处理纯文本的需要，选择只下载一套 4B Instruct 的 Q4_K_M 主模型与 Q8_0 视觉投影。最终保留该方案依据是本机 CPU 在下列三类截图、文本隔离、内存释放上的实测。不声称对 2B、不同量化或显卡做过实机对比。

| [Qwen 固定版本 1cd86af](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/tree/1cd86afb9a95c410a6038ab3b40d8b578c892266) | 字节 |
| --- | ---: |
| Qwen3VL-4B-Instruct-Q4_K_M.gguf | 2,497,281,664 |
| mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf | 453,974,304 |
| 合计 | 2,951,255,968，约 2.75 GiB |

权重许可为 Apache 2.0，按需下载。使用 [llama.cpp b13494 官方 Windows x64 CPU 版本](https://github.com/ggml-org/llama.cpp/releases/tag/b13494)，[MIT 许可](https://github.com/ggml-org/llama.cpp/blob/b13494/LICENSE)。分离推理进程便于控制故障与空闲回收，也避免 C# 直接依赖频繁变化的原生推理结构体。首版使用 CPU，未启用 GPU 后端。使用 WinForms 已有 GDI+ 绘制中文、数值和有向连线，不运行模型输出的脚本、命令、网页或程序。

### 应用级共享

[TrayApp](../../src/Shell/TrayApp.cs) 持有单个 [AiService](../../src/Ai/AiService.cs)。新业务构造独立的 `AiRequest(SystemPrompt, Prompt, Image, JsonSchema, MaxTokens)` 并调用 `CompleteAsync(request, token, progress)`。纯文本省略 Image。业务自行校验返回内容，图表实现见 [ChartGenerator](../../src/Charts/ChartGenerator.cs)。推理引擎经 IAiEngine 接入，模型来源、大小和 SHA-256 固定在清单中。任务独立上下文，实时请求总数上限 4，推理串行，排队和推理合计限时四分钟。安装、检查、删除和加载共用独占锁。

[LlamaEngine](../../src/Ai/LlamaEngine.cs) 按需创建 CPU 子进程，仅绑定 127.0.0.1 随机端口，每次启动随机令牌和模型别名，客户端不使用代理或重定向。关闭 Web UI、代理工具、日志和提示缓存，启用离线模式。使用 Windows 作业对象随应用关闭回收。图片来自 [CanvasModel](../../src/Editing/CanvasModel.cs) 的最终合成选区。截图窗交出裁切图后关闭。提示词、模型请求和中间图片不写用户日志。生成图片复制后按现有历史开关处理。

### 下载与恢复

- 开发权重只放在项目内 `.work`，未纳入 Git。正式应用只在设置中主动下载，生产存储为当前用户的 `%LOCALAPPDATA%\WorKit\AI`。版本更新随应用清单发布，按文件摘要复用。安装后做完整性和实际加载检查。默认不启用下载或启动推理服务。
- [模拟 HTTP 与推理引擎](../../tests/AiSettingsTests.cs) 测试失败、取消、修复、兼容性、删除。新增的[服务回归](../../tests/AiServiceTests.cs) 首次复现“损坏文件长度不变，修复中取消后显示可用”，见 [中间失败记录](input-after.log)。r2 持有独占锁重新检查运行库和权重哈希，退出可取消复核，修复后通过。
- [离线权重回放](install-replay.log) 仅读已下载的两份真权重，替换 HTTP 传输，执行实际 ModelStore 安装逻辑。写入 29,622,272 字节后取消，在新测试目录断点续传，354 个范围响应，进度覆盖 0 到 100，双哈希匹配，复装零请求。
- [首次在线检查](install-resume.log) 在沙箱遇到 SocketException。[独立 HTTPS 复测](install-resume-online.log) 使用 ZIP 的安装器和经验证的本地文件前缀，向官方固定源请求两个末尾各 1 MiB。均得到 HTTP 206，安装后两份完整 SHA-256 匹配。仅本项联网，未向源发送截图。未在用户可见设置页从零到完整下载重跑一次。

## 真实模型结果

使用 [AiSamples](../../tests/AiSamples.cs) 自绘的 640×360 DEMO，预期值由 [AiExpectations](../../tests/AiExpectations.cs) 独立核对，不参与提示或绘图。实测下游路径是实际的图文模型、[JSON Schema 约束](https://github.com/ggml-org/llama.cpp/blob/b13494/grammars/README.md)、结构校验、OCR 与图像证据复核、本地绘制。首轮调试发现模型会猜测坐标、误把已标注图当估算图、重复列层级标题，这些错误直接影响了复核逻辑的设计。[r2 推理原始记录](inference-r2.log) 中保留了模型原始 JSON，不把修正后的字段冒充模型的直接输出。

每项可在 [DEMO-R2](DEMO-R2/) 中按同名查找输入 PNG、指令及标准答案 TXT、原始 JSON、校验后 `-checked.json` 和成图 `-result.png`。两项拒绝生成，无成图。已逐张对照输入与输出，未观察到明显乱码、裁切、系列串色、文字遮盖或分支反向。

| DEMO 输入 | 对照结果 | r2 实测 |
| --- | --- | --- |
| [中文表格](DEMO-R2/sales.png) | 华东、华南、华北为 12、25、18 万元 | [柱状图](DEMO-R2/sales-result.png) |
| [英文表格](DEMO-R2/grouped.png) | Alpha、Beta、Gamma 的 F1 为 82、91、85%，AUC 为 89、95、90%，图例对应正确 | [分组柱状图](DEMO-R2/grouped-result.png) |
| [小数与百分号](DEMO-R2/percent.png) | 12.5%、8.25%、14.75%，精确标签在横轴下 | [折线图](DEMO-R2/percent-result.png) |
| [负号与缺失值](DEMO-R2/missing.png) | −12.5、缺失、8.5 万元，负柱向下，缺失用横线 | [柱状图](DEMO-R2/missing-result.png) |
| [中文段落](DEMO-R2/paragraph.png) | 游泳 20、跑步 30、篮球 50 人，扇区与图例对应 | [饼图](DEMO-R2/paragraph-result.png) |
| [已有折线图](DEMO-R2/line.png) | 模型返回 scale，独立复核存在明确的 15、35、20 件标注，保留精确值 | [柱状图](DEMO-R2/line-result.png) |
| [重新配色](DEMO-R2/recolor.png) | 从橙色改为蓝色，25、10、30 件 | [蓝色重绘](DEMO-R2/recolor-result.png) |
| [明确标签](DEMO-R2/labels.png) | A、B、C 对应 18、29、13 件 | [横向条形图](DEMO-R2/labels-result.png) |
| [无标签但有刻度](DEMO-R2/estimate.png) | 从柱高复核为 10、30、20，图内右上角红色“估算值” | [估算标记](DEMO-R2/estimate-result.png) |
| [无刻度](DEMO-R2/unscaled.png) | [模型猜测 100、300、200](DEMO-R2/unscaled.json)，因缺少可用刻度被软件拦截 | 按预期拒绝 |
| [条件分支](DEMO-R2/branch.png) | 4 节点，3 条有向边。提交申请到审批通过，肯定分支到发放，否定分支到退回 | [纵向流程图](DEMO-R2/branch-result.png) |
| [系统架构](DEMO-R2/architecture.png) | 折叠模型重复输出的无连线层名，三层四模块，网页和手机分别到接口，接口到数据库 | [层级与箭头](DEMO-R2/architecture-result.png) |
| [空白](DEMO-R2/blank.png) | [模型返回 unreadable](DEMO-R2/blank.json) | 按预期拒绝 |
| [马赛克与标框](DEMO-R2/annotated.png) | 仅用遮挡后的可见表格，苹果、梨、橙子为 9、16、12 件 | [柱状图](DEMO-R2/annotated-result.png) |

### 耗时与资源

本机 Intel Core i9-13900HX，32 逻辑处理器，运行时可用总内存 16,907,100,160 字节。CPU 推理 8 线程，6144 上下文，图像上限 1280 tokens，温度 0。[测量脚本](../../tests/AiVerification.cs) 记录墙钟时间与各自进程工作集。测试集中运行，结果受文件缓存和系统负载影响，不是最低硬件要求。显存没有测量。

| 条件 | 实测 |
| --- | --- |
| 未安装模型的应用 | [第一次打包的启动测试](smoke-retry.log) 在暂停记录约 2.2 秒时工作集 60,698,624 字节，私有内存 15,409,152 字节 |
| r2 验证已有模型 | 初始化校验 3.026 秒，测试进程从 31 到 38 MiB，无推理子进程 |
| r2 首次截图 | 冷加载含二次校验 23.800 秒，首次推理 11.287 秒，提交至校验、绘制和保存共 35.589 秒 |
| 后续成功生成的 11 张 | 8.407 至 24.179 秒，中位数 11.836 秒。两次预期拒绝不计入成图时间 |
| 连续推理 | 同一子进程 PID 16664，首次、第四次、第十四次后工作集为 3132、3142、3170 MiB，峰值 5453 MiB。测试宿主峰值 366 MiB |
| 跨业务隔离 | 视觉请求后，两个独立纯文本请求分别仅返回 DEMO-783 和 BLUE-921，耗时 496 和 430 毫秒，进程未更换 |
| 空闲回收 | r2 加速测试配置 5 秒，5.190 秒后进程不再存在，宿主 160 MiB。[正式时限单独实测](lifetime-r2.log) 使用 HTTPS 续传后的权重，纯文本冷请求 24.724 秒，120.085 秒后 loaded=False，宿主从 47 到 46 MiB |

## 界面事故与复测

### 双屏停留及灰色按钮

用户提供的照片与 [DisplayChecks](../../tests/Desktop/DisplayChecks.cs) 的蓝紫色置顶底图、白色和金色定位线、销售额 DEMO 完全相符。当时截图编辑器已经关闭，AI 输入窗口出现。[当次记录](ai-desktop.log) 只到托盘启动。旧验收程序向多行输入框发送 WM_SETTEXT 后立即模拟 Ctrl+Enter，未确认提交成功。生成未启动，测试仍等待浮图，最长 245 秒，用户关掉输入窗也无法提前结束等待。底图没有 Esc 退出逻辑，用户重启电脑。该次测试失败，不能确认整个操作系统死锁，也没有依据把它归因于模型内存耗尽。

在隐藏的真实输入控件上[复现](input-before.log)了逐字输入可用、整段填字已有 5 个字却仍不可提交的差异。[微软 EN_CHANGE 文档](https://learn.microsoft.com/en-us/windows/win32/controls/en-change) 说明多行编辑框收到 WM_SETTEXT 时不会发送该通知。[AiPrompt](../../src/Capture/AiPrompt.cs) 已在这种填字完成后同步按钮状态，普通键入继续使用 TextChanged。输入为空、纯空白或任务正在运行时禁用“生成”符合设计。Ctrl+Enter 提交，Esc 取消任务后保留输入，再按 Esc 关闭。已测试输入法组合状态保护，未用真实键盘重测 AI 输入法候选。

修订后的 [AI 跨进程测试](../../tests/Desktop/AiChecks.cs) 使用 EM_REPLACESEL，检查按钮启用及“取消任务”状态。底图仅在取 DEMO 选区时存在，选区交接后立即在 finally 中释放，先于输入和推理。关窗、拒绝或取消会提前结束。底图支持单击和 Esc，独立线程为单次 AI 底图设置 12 秒时限，常规全屏验收为 240 秒，超时或请求停止后若 UI 仍无响应，1.5 秒后退出测试程序。[退出保护模拟测试](guards.log) 覆盖超时、按键、界面无响应、关窗及生成失败。没有在用户工作桌面再次覆盖双屏或注入键鼠。

### r2 实测与替身范围

- [最终检查](final-checks.log) 含两个 Release 测试工程，0 警告、0 错误，打包后 19 组通过。工具栏在 100%、125%、150%、175%、200%、250% 缩放下检查中心和边界命中。设置迁移保留原快捷键、历史开关、容量和位置，缺少 AI 字段时默认开启浮窗。旧 OCR 对照记录了中英文感叹号差异。图表核对独立使用精确数值、单位、分类、序列顺序和 null，不套用忽略标点的规则。
- [离屏控件](UI/) 包括[未安装设置](UI/ai-settings.png)、[不可用和可用两排工具栏](UI/toolbar.png)、[失败重试](UI/error.png)、[复制占用](UI/busy.png)、[浮窗失败](UI/pin-error.png)。这些故障用测试回调注入，检查取消、退出、保留结果、重试不重复提交、不重复复制或创建浮窗。
- [原生剪贴板隔离尝试](verify-ai-private1-isolated.log) 遇到默认窗口站已存在，改用唯一名称后 [Windows 拒绝创建](private-station.log)。依照[窗口站隔离边界](https://learn.microsoft.com/en-us/windows/win32/winstation/window-stations)，测试在操作剪贴板之前退出。没有改为使用当前窗口站的系统剪贴板。
- 隐藏桌面验证第一、二轮使用单独 STA，[第一轮](verify-ai-hidden1.log) 的测试进程超时后单独结束，[第二轮](verify-ai-hidden2.log) 由独立截止时间退出。[第三轮](verify-ai-hidden3.log) 使用正式消息循环，仍出现 [DestroyWindow 等待](hidden3-destroy-stack.log)。该栈只含本次测试程序。将整个验证子进程通过 [STARTUPINFO.lpDesktop](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/ns-processthreadsapi-startupinfow) 放入同一个新桌面后，[第四轮](verify-ai-hidden4.log) 四个窗体场景完成，但父进程取退出码报错。改为用创建句柄查询退出码后，[第五轮](verify-ai-hidden5.log) 通过，返回 0。这个独立测试环境中的销毁延迟与照片里旧验收程序持续覆盖底图的问题分开记录。
- [隐藏桌面程序](../../tests/AiDemoDesktop.cs) 在经名称确认的独立桌面运行，没有切换显示桌面。检测到已有 WorKit 实例，跳过启动第二个实例。只读检查观察到运行中程序的版本为 0.3.0.0，包目录为 WorKit-0.3.0-win-x64-r2。没有关闭或自动操作这个实例。测试从 r2 解压目录加载正式程序集、OCR 和 llama.cpp。使用实际模型、销售额 DEMO、WinForms 和 168 DPI 的浮窗。交付对象是**内存剪贴板**，序列号变化通过测试宿主产生，没有写入真实系统剪贴板。

| AI 浮窗 | 推理后序列 | 实测结果 |
| --- | --- | --- |
| 开 | 未变 | 自动交付 1 张，置顶浮窗 1 个，位于工作区内，关闭后已释放 |
| 开 | 已变 | 不覆盖，显示恢复入口，手动交付 1 次，浮窗仍为 1 个 |
| 关 | 未变 | 自动交付 1 张，无浮窗 |
| 关 | 已变 | 不覆盖，手动取得 1 张，无浮窗 |

四次均从原生 WM_SETTEXT 填入“弄成柱状图”，确认焦点、按钮启用、只提交一次、交付图片与销售额标准成图逐像素一致、窗口正常关闭。已核对正式控件绘制的[可用设置](UI-R2/ready.png)、[指令输入](UI-R2/prompt.png)、[加载与取消](UI-R2/loading.png)、[冲突手动恢复](UI-R2/recovery.png)及[浮窗](UI-R2/pin.png)。未见明显文字遮挡或控件裁切。未采集工作桌面。

### 选区交接、图片格式与真实推理取消

[补充回归](handoff-checks.log) 19 组通过。[首次交接测试](handoff-hidden.log) 在提交时中断。定位到测试底图使用的 PNG 约为 96 DPI，175% 缩放下绘制后与原始像素不一致。将测试底图改为指定源像素范围和目标矩形，保留逐像素断言。[两个测试工程重新构建](handoff-dpi-build.log) 均为 0 警告、0 错误，退出保护模拟测试通过。此次仅改测试代码，沿用同一个 r2 ZIP。

[隐藏桌面复测](handoff-dpi.log) 返回 0，四种浮窗与冲突组合全部通过。使用带有选区外对照色和马赛克的 DEMO 画布，在 (113, 85) 裁切 640×360 区域。释放原画布后，交给模型的图片与输入样图逐像素一致。生成结果在内存中分别编码为 PNG 和 Windows DIB，用现有剪贴板读取代码解码，均与标准成图逐像素一致。此项没有调用系统剪贴板读写，不能证明真实剪贴板占用或历史监听行为。

第五次在同一模型正在执行 CPU 推理时点击“取消任务”。454 毫秒后确认引擎已卸载、指令保留、可重新提交，未触发复制或浮窗。检测到已有实例，跳过 r2 独立启动检查。

### 原有功能回归

[首次启动被已有进程阻止](smoke.log)，旧实例退出后[启动与退出通过](smoke-retry.log)。[首包完整桌面验收](desktop.log) 在上下两块 2560×1600、均为 168 DPI 的显示器上执行，虚拟桌面 2560×3200。覆盖 Alt+F1、Alt+F2、组合键保存及重启、单实例、正反跨屏、选区调整、画笔、矩形、椭圆、箭头、文字与马赛克、撤销重做、中文输入法、PNG 像素、OCR 局部与全文复制、普通复制、图钉复制与多浮图跨屏、拖动缩放、剪贴板锁定、历史、暂停恢复、快捷粘贴和托盘退出。该记录对应首次 0.3.0 包，r2 仅复跑隔离测试。两块不同缩放的物理显示器未实测。

## 已知限制及后续复核

1. 真实前台 Alt+F1 到 AI 生成、系统剪贴板、历史监听、冲突和浮窗的整条路径未通过联合验收。r2 独立实例无模型启动与退出被已有实例阻止，不能把首包的实测移作 r2 的结论。只有在另行准备的可恢复 Windows 测试会话内才适合补做这些检查。运行正式程序不需要运行验收程序。
2. 14 项是公开可复核的自制 DEMO，不能外推为真实文档识别率。单轴单系列明确标签图在可定位时按类别检查。多系列和部分表格的 OCR 一致性检查以数字、符号及出现次数为主，不能保证消除一切行列互换。单系列估算要求至少三处可读线性刻度、可定位分类和可交叉核对的彩色图形，模型值和测量偏差超过刻度跨度 8% 时拒绝。多系列无标签、灰度、复杂或不清晰图可能被拒绝。
3. 统计图最多 48 分类、8 系列，饼图一个完整非负系列且最多 16 分类。关系图最多 40 节点、64 条边，支持单层分组和跨层连接，复杂嵌套和交叉路径需要人工核对。生成图片最大边长 10,000 像素，总计不超过 2,000 万像素。过大时提示缩小选区。
4. 仅 CPU 实测。未测独显、混合 DPI 真机、全新系统依赖和断电场景。模型下载需要直达 Hugging Face 及文件分发服务。没有云端推理或在线兜底。所有实际权重、测试副本、依赖及诊断中间文件位于项目 `.work`。未提交模型、未对外推送或上传项目。
5. 本次只选用一套模型。开发目录中保留了原始验证、桌面验证、离线安装回放和两次续传验证用的同一版本副本或片段。大于 100 MB 的 GGUF 及其片段逻辑长度合计约 13.74 GiB，未扣除可能的硬链接共享。该数字只涉及开发目录，普通用户安装一份约 2.75 GiB。

[使用说明](../../USAGE.md) · [项目与开发说明](../../README.md) · [组件与许可](../../THIRD-PARTY.md)
