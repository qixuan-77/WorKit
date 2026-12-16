# 给 Agent 的 GitHub 连接指南

> 收到“连接 WorKit”时，默认只验证本机 Git 能否读取远端引用。如果 Codex 沙箱已明确禁网，直接为第 2 步申请联网执行，跳过沙箱内的失败试探。允许联网时直接执行第 2 步。拿到有效结果就停止。本文不授予额外权限。

## 先选通道

| 用户要做什么 | 首选操作 | 能证明什么 |
| --- | --- | --- |
| 查看仓库信息、文件、Issue 或 PR | 有 GitHub 连接器时，直接用对应的只读工具。查询仓库用 `get_repo`，参数为 `repository_full_name = "qixuan-77/WorKit"` | 连接器能读取所查内容 |
| 测试本机 Git 能否连接 | 按下文在允许联网的 PowerShell 中运行 `git ls-remote` | 本机 Git 能否实时读取指定远端的引用 |
| 需要同步、提交或推送 | 先核对用户授权、工作区改动、远端和分支，再按任务另行处理 | 本文的只读测试无法验证写权限 |

只做 Git 测试时，无需依次尝试浏览器、连接器、`gh` 和 SSH。本地 `git status` 和 `origin/main` 可以反映上次同步的状态，无法证明此时远端可达。

## 连接 WorKit

### 1. 离线判断执行环境

在当前工具中运行以下 PowerShell 命令。若工具已明确给出同等信息，可直接使用。

```powershell
git --version
$env:CODEX_SANDBOX_NETWORK_DISABLED
```

- 若工具声明禁止沙箱联网，或本环境的标志为 `1`，跳过沙箱内的联网试探。平台允许申请时，直接为第 2 步的只读命令申请联网执行。Codex 的 `exec_command` 可在工具参数中设置 `sandbox_permissions = "require_escalated"`，理由写明“只读查询 qixuan-77/WorKit 的 HEAD 和 main”。这些参数不属于 PowerShell。
- 若当前环境允许访问 GitHub，直接执行第 2 步。标志缺失时以当前工具的权限说明为准。若无法获批或缺少 Git，可用连接器完成获准的查阅任务，并报告“本机 Git 未验证”。不要绕过限制。

### 2. 在选定的环境中执行一次只读查询

以下命令适用于公开的 WorKit 仓库。在本机可将工作目录设为 `D:\codex_workspace\WorKit`。查询使用完整 URL，无需先克隆或设置 `origin`。复制链接时去掉末尾中文句号。

```powershell
$repo = 'https://github.com/qixuan-77/WorKit.git'
$resolved = git ls-remote --get-url $repo
if ($LASTEXITCODE -ne 0 -or $resolved -cne $repo) {
    throw '无法确认目标地址或 Git 改写了 URL，请核对后再连接。'
}

$previousPrompt = $env:GIT_TERMINAL_PROMPT
try {
    $env:GIT_TERMINAL_PROMPT = '0'
    git -c credential.helper= -c http.extraHeader= -c http.followRedirects=false ls-remote --symref --exit-code $repo HEAD refs/heads/main
    $gitExit = $LASTEXITCODE
} finally {
    $env:GIT_TERMINAL_PROMPT = $previousPrompt
}
"Git exit code = $gitExit"
```

**为什么这样做**

- [`--get-url`](https://git-scm.com/docs/git-ls-remote) 仅在本地展开 Git 的 `insteadOf` 规则。先检查实际目标，可以在联网前发现地址改写。不要打印可能含凭据的改写结果。
- [`-c`](https://git-scm.com/docs/git) 只对本条 Git 命令生效。这里清空[凭据助手列表](https://git-scm.com/docs/gitcredentials)和[额外 HTTP 请求头](https://git-scm.com/docs/git-config)，并禁止自动跟随重定向。公开仓库的读取无需先登录。`GIT_TERMINAL_PROMPT=0` 禁止终端询问密码，结束后恢复原值。
- [`--symref`](https://git-scm.com/docs/git-ls-remote) 让 Git 同时显示 `HEAD` 指向的分支。`--exit-code` 让没有匹配引用的查询返回 `2`。紧接着保存 [`$LASTEXITCODE`](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_automatic_variables#lastexitcode)，避免后续命令改变判断依据。

### 3. 判读结果并停止

以输出中的 `Git exit code` 和实际引用为准。退出码为 `0` 且有提交 ID 和对应引用时，远端读取成功。若 `HEAD` 指向 `refs/heads/main`，两行提交 ID 应一致。仅命中一项时，分别报告已读到的引用与缺失项。默认分支变化时，以本次 `HEAD` 为准。

| 结果或症状 | 下一步 |
| --- | --- |
| 退出码 `2` | 没有匹配引用。为区分空仓库和分支改名，在同一命令中去掉 `--exit-code`、`HEAD` 和 `refs/heads/main`，保留其余选项，再查一次。退出码为 0 且无输出时报告“未列出可见引用”。 |
| DNS 解析失败、超时、连接被拒绝 | 先核对实际执行环境的网络权限、DNS 和已有代理。仅在发现新证据或修正执行条件后重试。 |
| 证书错误、重定向、地址改写 | 核实目标地址、证书信任和已有网络配置。保留 TLS 校验，不擅自切换镜像或修改全局配置。 |
| 401、403、`Repository not found`、要求登录 | 核对仓库路径、可见性与当前身份的读取权限。[GitHub 说明](https://docs.github.com/en/repositories/creating-and-managing-repositories/troubleshooting-cloning-errors)中列出了仓库不存在和缺少权限两种可能。私有库应使用已授权的身份，不能沿用清空认证信息的公开库命令来判定权限。 |

迁移到其他公开仓库时，替换 `$repo` 和待查分支。仅需确认默认分支时，删去命令末尾的 `refs/heads/main`，保留 `HEAD`。不要把令牌放进 URL、命令、文档或日志。不要为测试执行 `fetch`、`pull`、`push` 或 `remote set-url`。

## WorKit 实测记录

2026-12-16，Windows，PowerShell 7.7.0，Git for Windows 2.54.0。通过 GitHub 连接器确认[目标仓库](https://github.com/qixuan-77/WorKit)为公开仓库，默认分支为 `main`。本机 `origin` 与上述 HTTPS 地址一致。

沙箱网络标志为 `1`。直接经审批在沙箱外执行只读查询，首次 Git 联网即成功，退出码为 `0`。远端 `HEAD` 指向 `refs/heads/main`，两者提交 ID 前 12 位均为 `8d14a1793c16`。该值仅记录当时状态，后续不要用它判断连接成败。未验证账户登录、私有库访问或推送权限。
