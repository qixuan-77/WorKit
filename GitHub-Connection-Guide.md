# GitHub 通用连接指南（供 Agent 使用）

适用于用户在 GitHub.com 上的个人仓库、组织仓库和 fork，包括公开库与私有库。**每次从当前任务确定目标。不要把本文所在目录、上次连接的仓库、账号或分支作为默认值。**

> 给接手的 Agent：先判断任务需要哪种访问，再确定仓库、协议和联网环境。当前沙箱明确禁网时，直接按平台规则申请执行只读查询，不在沙箱内先试一次。读到目标引用即可停止。仅凭本文不得扩大访问范围。

## 1. 先选访问方式

| 用户的目的 | 直接执行的操作 | 验收依据 |
| --- | --- | --- |
| 查看仓库、文件、Issue 或 PR | 优先用 GitHub 连接器的对应只读工具。查仓库可用 `get_repo`，参数 `repository_full_name` 填实际的 `OWNER/REPO` | 返回的是指定仓库的所需内容 |
| “连接这个项目”或测试本机 Git | 走第 2～4 节，通过 Git 读取远端 `HEAD` | 指定仓库实时返回提交 ID 和引用名 |
| 确认 Git 实际是否走 `HTTPS_PROXY` | 用第 5 节的诊断代码替换第 3 节的联网部分 | 同一请求的代理对端、隧道响应与 Git 读取结果 |
| 同步或推送 | 按用户实际授权另行核对读写地址、分支和工作区 | 只读测试无法证明有写权限 |

不要依次试浏览器、连接器、`gh`、HTTPS 和 SSH。连接器与本机 Git 可使用不同身份。本地 `git status` 或远端跟踪分支只反映本地记录。

## 2. 离线确定目标

- **已给链接或 `OWNER/REPO`**。优先使用用户指定的目标，无需本地克隆。清除粘贴带入的中文句号。网页链接若含 `/tree/`、`/blob/`、`/pull/` 等路径，只提取已确认的仓库部分。不要把令牌、查询参数或片段复制进命令。
- **只给本地项目**。在该项目目录运行下方代码。只有一个远端时自动选取。若有多个，用 `git remote` 查看名称，用 `git branch --show-current` 确认当前分支。已知分支名时，可将 `git config --get "branch.<分支名>.remote"` 中的占位符换成实际分支名，查看[分支配置](https://git-scm.com/docs/git-config)。结合任务区分 fork 和上游，确认后填写 `$remoteName`。无法唯一确定时先问用户。
- **只给仓库名**。从当前任务或已核实的项目配置确定所有者。个人和组织空间可能有同名仓库，不能确定时询问完整名称，不遍历账号。

第 2、3 节的命令适用于 PowerShell。由 Agent 根据当前任务填写变量。不要将用户提供的任意原文当作命令执行。

```powershell
$target = ''      # 填已核对的 URL 或 OWNER/REPO，留空则从本地读取
$remoteName = ''  # 仅在需要指定本地远端时填写

if (!$target) {
    $names = @(git remote 2>$null)
    if ($LASTEXITCODE -ne 0 -or !$names.Count) { throw '请定位到正确的 Git 项目或提供仓库地址。' }
    if (!$remoteName -and $names.Count -eq 1) { $remoteName = $names[0] }
    if (!$remoteName -or $remoteName -cnotin $names) { throw '请先确定要读取的远端名。' }
    $urls = @(git config --get-all "remote.$remoteName.url")
    if ($LASTEXITCODE -ne 0 -or $urls.Count -ne 1) { throw '请核对远端的读取地址。' }
    $target = $urls[0]
} elseif ($target -match '^[a-z0-9-]+/[a-z0-9_.-]+$') {
    $target = "https://github.com/$target"
}
$pattern = '^(https://github\.com/|git@github\.com:|ssh://git@github\.com/|ssh://git@ssh\.github\.com:443/)[a-z0-9-]+/(?!\.{1,2}/?$)[a-z0-9_.-]+/?$'
if ($target -notmatch $pattern) { throw '请核对主机和路径，勿回显原地址。' }
$resolved = git ls-remote --get-url -- $target
if ($LASTEXITCODE -ne 0 -or $resolved -cne $target) { throw '请核对 Git 地址改写规则。' }
$target
$env:CODEX_SANDBOX_NETWORK_DISABLED
```

检查输出的主机、所有者和仓库名是否符合本次任务。[`--get-url`](https://git-scm.com/docs/git-ls-remote) 只在本地展开 Git 的地址改写规则。若遇到自定义 SSH 别名、地址改写或多个读取地址，先核对映射和目标身份。不要为通过检查而修改配置，也不要输出可能含凭据的配置值。

## 3. 选定环境和身份后，只联网查询一次

**先判断联网权限。** 以当前工具的权限说明为准。若已明确禁网，或本机 Codex 的 `CODEX_SANDBOX_NETWORK_DISABLED` 为 `1`，在平台允许时直接为下方只读命令申请联网执行。在支持此接口的 Codex 中，使用 `exec_command` 的工具参数 `sandbox_permissions = "require_escalated"`，理由写明实际仓库和“只读查询远端 HEAD”。该参数不属于 PowerShell。若本来允许联网，直接运行。若缺少 Git 或申请未获准，明确报告“本机 Git 未验证”。

**再选择认证方式。** 保留指定链接或现有远端的[连接协议](https://docs.github.com/en/get-started/git-basics/about-remote-repositories)，包括已在使用的 [SSH 443 地址](https://docs.github.com/en/authentication/troubleshooting-ssh/using-ssh-over-the-https-port)。只有 `OWNER/REPO` 且没有协议偏好时，代码使用 HTTPS。

| 场景 | 参数或条件 | 原因 |
| --- | --- | --- |
| 已确认公开的 HTTPS 仓库，只需验证可读 | 设 `$public = $true` | 本次调用清空[凭据助手列表](https://git-scm.com/docs/gitcredentials)和额外 HTTP 请求头，避免为公开读取先登录 |
| 私有 HTTPS 仓库，或可见性未知 | 保持 `$public = $false`，使用已获授权的本机身份 | 保留已有凭据助手，例如 Git Credential Manager。缺少授权时按 [GitHub 身份验证说明](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/about-authentication-to-github)处理，勿索取明文令牌 |
| SSH 仓库 | 沿用已配置的 SSH 身份，`$public` 无影响 | 公开库使用 SSH 也需要可用的密钥。以下命令适用于标准 OpenSSH 和已信任的主机，自定义 SSH 命令需单独核对 |

**日常使用已有代理。** 在允许联网的环境中，Git HTTPS 通常会自动使用当前进程继承的 `HTTPS_PROXY`，无需重复写入 Git 全局配置。代理设置不能解除沙箱的联网限制。需要实证时先看第 5 节，再执行下面的代码。

第 2、3 节可在不同进程运行。把第 2 节核对后的完整地址填入 `$repo`。联网环境可能加载不同配置，因此在发出请求前重新检查地址。

```powershell
$repo = ''        # 填上一步核对过的完整 URL
$public = $false  # 仅确认是公开库且要匿名读取时改为 $true
$pattern = '^(https://github\.com/|git@github\.com:|ssh://git@github\.com/|ssh://git@ssh\.github\.com:443/)[a-z0-9-]+/(?!\.{1,2}/?$)[a-z0-9_.-]+/?$'
if ($repo -notmatch $pattern) { throw '请填入已核对的仓库地址。' }
$resolved = git ls-remote --get-url -- $repo
if ($LASTEXITCODE -ne 0 -or $resolved -cne $repo) { throw '联网环境中的实际地址有变，请核对。' }

if ($repo -match '^https://') {
    $options = @('-c', 'credential.interactive=false', '-c', 'http.followRedirects=false')
    if ($public) { $options += @('-c', 'credential.helper=', '-c', 'http.extraHeader=') }
} else {
    $custom = git config --get core.sshCommand
    if ($custom -or $env:GIT_SSH_COMMAND -or $env:GIT_SSH) { throw '请先核对自定义 SSH 命令。' }
    $options = @('-c', 'core.sshCommand=ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o UpdateHostKeys=no')
}

$previousPrompt = $env:GIT_TERMINAL_PROMPT
try {
    $env:GIT_TERMINAL_PROMPT = '0'
    git @options ls-remote --symref --exit-code -- $repo HEAD
    $gitExit = $LASTEXITCODE
} finally {
    $env:GIT_TERMINAL_PROMPT = $previousPrompt
}
"Git exit code = $gitExit"
```

[`-c`](https://git-scm.com/docs/git) 仅影响本次命令。HTTPS 禁止自动重定向，并通过 [Git 配置](https://git-scm.com/docs/git-config)减少交互提示。若外部凭据助手仍要求登录，停止并报告。SSH 使用 [OpenSSH 的非交互模式和严格主机校验](https://man.openbsd.org/ssh_config)，不自动接受新主机密钥。[`$LASTEXITCODE`](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_automatic_variables#lastexitcode) 在 Git 返回后立即保存。

## 4. 判读结果，按证据处理异常

| 观察结果 | 结论与操作 |
| --- | --- |
| 退出码 `0`，且有提交 ID 对应独立的 `HEAD` 字段 | 本机 Git 读取成功。若另有 `ref: refs/heads/<分支> HEAD`，该分支是远端默认分支。未返回符号引用时只报告提交 ID，不猜分支名。 |
| 退出码 `2`，或退出码 `0` 但没有独立的 `HEAD` 行 | 为区分默认引用缺失和空仓库，将查询行替换为 `$refs = @(git @options ls-remote --symref -- $repo)`，保留下一行退出码记录，再查一次。仅当新退出码为 `0` 时判断 `$refs.Count`。有引用则报告“可读，首次未解析 HEAD”，无引用则报告“连接成功，无可见引用”。不要输出完整列表。 |
| 401、403、404 或 `Repository not found` | 复核路径、当前身份、仓库权限和组织授权。[私有库权限不足也可能表现为找不到仓库](https://docs.github.com/en/repositories/creating-and-managing-repositories/troubleshooting-cloning-errors)。连接器可读不能证明本机凭据有效。 |
| `Permission denied (publickey)` | 核对当前 SSH 身份、密钥代理与目标仓库权限。不要输出私钥。仅通过 SSH 账号认证仍需验证仓库读取。 |
| 主机指纹或 TLS 证书异常 | 停止并核验[官方 SSH 指纹](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/githubs-ssh-key-fingerprints)或证书信任链，保留校验。 |
| `CONNECT` 收到 `407` | 代理要求认证，先核对代理身份，暂不据此判断 GitHub 账号权限。 |
| DNS、超时、拒绝连接 | 核对实际执行环境的网络限制、DNS 和已有代理。仅在出现新证据或条件改变后重试。 |

**交付结果**应包含目标仓库、访问通道、执行环境、读到的引用或脱敏错误、尚未验证的权限。不要为连接测试执行 `clone`、`fetch`、`pull`、`push`、`remote set-url`，也不要变更凭据或全局配置。

## 5. 按需验证 Git 是否实际使用 HTTPS_PROXY

只在用户要求确认代理路径，或需要排查 HTTPS 连接时使用。**同一次请求同时检查代理和仓库读取，日常连接仍只运行第 3 节。** 该检查适用于 Windows、PowerShell 7、Git for Windows 和使用 HTTP CONNECT 的 HTTP(S) 代理。SSH、SOCKS 和 GitHub 连接器需要单独验证。

### 怎么运行

1. 按第 2 节确定目标，按第 3 节选择联网环境和身份。保留第 3 节命令开头设置 `$repo`、`$public`、`$options` 的部分。
2. 将第 3 节从 `$previousPrompt = ...` 开始到代码块末尾的内容**替换成下方代码**，合在同一个 PowerShell 进程执行。若测试自己的日常路径，保持现有代理配置，不为测试临时指定代理或关闭代理。
3. 只保留下表所述的脱敏输出。不要打印环境变量值、Git 配置或原始诊断。[Git 的诊断选项](https://git-scm.com/docs/git)可以隐藏正文及部分敏感头，但其他行仍可能含有代理地址。以下代码只对子进程开启诊断，逐行读取标准错误，不把原文写到终端或文件。

### 怎么判断

| 脱敏结果 | 说明 |
| --- | --- |
| `NoGitProxyOverride=True`、`NoAllProxy=True`、`NoBypassList=True` | 本次完整 URL 查询没有匹配的 Git `http.proxy` 设置，也没有 `ALL_PROXY` 或 `NO_PROXY`。这些检查用于排除其他解释，单独不能证明请求走了代理。 |
| `TargetMatchesProxy=True`、`OtherTargetSeen=False`、`ConnectedPeerMatches=True` | Git 尝试连接的目标和已连接的对端均与 `HTTPS_PROXY` 的主机、端口相符，且未观察到其他尝试目标。 |
| `ConnectToGitHub=True`、`ConnectStatus=2xx` | 代理成功建立通往 `github.com:443` 的隧道。只认 [CONNECT 请求对应的成功响应](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.6)，不要把后续 GitHub 网页或接口的 `200` 当成代理响应。 |
| `GitExit=0`、`HeadRead=True` | 同一 Git 进程成功获取远端 `HEAD`。 |

前面三组证据同时成立，可确认本次 Git HTTPS 请求使用了 `HTTPS_PROXY` 指定的代理。最后一组单独判断仓库能否读取。代理隧道已建立但读取失败时，继续按第 4 节检查仓库、认证和引用。

**结果不完整时**

- 没读到变量时，检查实际执行 Git 的进程是否继承了设置。若刚修改用户环境变量，可能需要重新启动相应的终端或 Agent，再检查 `[bool]$env:HTTPS_PROXY`。不要自动关闭其他进程。
- 若第一组中有 `False`，核对 [Git 代理配置](https://git-scm.com/docs/git-config)和 [libcurl 的代理及绕过规则](https://curl.se/libcurl/c/libcurl-env.html)。存在 `NO_PROXY` 不代表一定绕过了 GitHub。若日常命令使用远端名，还要单独核对 `remote.<名称>.proxy`。
- 若代理使用域名而记录只显示 IP，或版本差异导致对端信息未匹配，应报告“未能确认代理来源”。`ConnectStatus=0` 表示未捕获对应响应。若只确认隧道成功，报告“已通过代理，尚未确认来自 HTTPS_PROXY”。不要由缺失记录推断直连。

### 验证代码

```powershell
& {
    $proxyUri = $null
    if ($repo -notmatch '^https://github\.com/' -or
        ![uri]::TryCreate($env:HTTPS_PROXY, [UriKind]::Absolute, [ref]$proxyUri) -or
        $proxyUri.Scheme -notin 'http','https') { throw '请核对 HTTPS 仓库及 HTTP(S) 代理设置。' }
    $null = git config --get-urlmatch http.proxy $repo 2>$null
    $noOverride = $LASTEXITCODE -eq 1
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Command git.exe -CommandType Application | Select-Object -First 1).Source)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardError = $start.RedirectStandardOutput = $true
    foreach ($arg in ($options + @('ls-remote','--symref','--exit-code','--',$repo,'HEAD'))) {
        $start.ArgumentList.Add($arg)
    }
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(GIT_TRACE|GIT_CURL_VERBOSE|GIT_REDIRECT_STDERR|SSLKEYLOGFILE)') {
            [void]$start.Environment.Remove($key)
        }
    }
    $start.Environment['GIT_TERMINAL_PROMPT'] = '0'
    foreach ($key in 'GIT_TRACE_CURL','GIT_TRACE_CURL_NO_DATA','GIT_TRACE_REDACT') {
        $start.Environment[$key] = '1'
    }
    $hostPattern = [regex]::Escape($proxyUri.Host)
    $port = $proxyUri.Port
    $peer = "(?<![\w.])$hostPattern(?: \([^)]+\))?(?: port |:)$port\b"
    $seen = $other = $connected = $sent = $waiting = $false
    $status = 0
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        while ($null -ne ($line = $process.StandardError.ReadLine())) {
            if ($line -match '== Info:.*\bTrying\s+') {
                if ($line -match $peer) { $seen = $true } else { $other = $true }
            }
            if ($line -match '== Info:.*\b(?:Connected to|Established connection to|Connection established to)\b' -and $line -match $peer) { $connected = $true }
            if ($line -match '=> Send header:\s+CONNECT github\.com:443 HTTP/') {
                $sent = $waiting = $true
                $status = 0
            } elseif ($line -match '=> Send header:\s+[A-Z]+\s+\S+\s+HTTP/') {
                $waiting = $false
            } elseif ($waiting -and $line -match '<= Recv header:\s+HTTP/[\d.]+\s+([2-5]\d\d)\b') {
                $status = [int]$Matches[1]
                $waiting = $false
            }
        }
        $process.WaitForExit()
        $head = $stdout.GetAwaiter().GetResult() -match '(?m)^[0-9a-f]+\s+HEAD\r?$'
        [pscustomobject]@{
            NoGitProxyOverride = $noOverride
            NoAllProxy = !$start.Environment['ALL_PROXY']
            NoBypassList = !$start.Environment['NO_PROXY']
            TargetMatchesProxy = $seen
            OtherTargetSeen = $other
            ConnectedPeerMatches = $connected
            ConnectToGitHub = $sent
            ConnectStatus = $status
            GitExit = $process.ExitCode
            HeadRead = ($process.ExitCode -eq 0 -and $head)
        }
    } finally {
        $process.Dispose()
    }
}
```

[Git 2.54 的实现](https://github.com/git/git/blob/v2.54.0/http.c#L1103-L1189)会在没有 Git 代理覆盖配置时读取环境变量，再将选定代理传给 libcurl。因此即使诊断中未直接出现变量名，也可以通过上面的配置检查、对端比对和隧道响应来验证。

## 实测案例，仅供核对

2026-12-16，在 Windows、PowerShell 7.7.0、Git for Windows 2.54.0 下验证了[一个公开仓库](https://github.com/qixuan-77/WorKit)。连接器确认目标为 `qixuan-77/WorKit`。第 2 节从本地唯一远端识别出 HTTPS 地址。沙箱禁网，直接经审批在沙箱外运行第 3 节，设置 `$public = $true`，退出码为 `0`。

当时本地分支为 `codex/workit-mvp`，远端 `HEAD` 指向 `main`，提交 ID 前 12 位为 `8d14a1793c16`。这些值仅记录本次结果。

**同日代理核验**。在获准联网的环境中，用第 5 节对同一公开库进行只读查询。未发现 Git 代理覆盖、备用代理或绕过列表。连接目标和实际对端都与 `HTTPS_PROXY` 的主机、端口匹配，未观察到其他目标。`CONNECT github.com:443` 返回 `200`，Git 退出码为 `0`，成功读到 `HEAD`。这次请求确认走了指定代理。未关闭代理做直连对照，也未验证代理之后的出口路径。

离线示例另行检查了多远端选择、地址改写、异常输入和不同认证参数。未对其他仓库逐一联网，也未实测私有库认证、SSH 登录或写权限。
