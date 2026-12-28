# 听答 v1.10.0 构建与测试

只改 C# 或 XAML 时，准备好编译依赖就能生成程序并跑五组测试。需要实际转写、在本机生成回答或验证完整应用时，再准备运行文件。

以下命令都从 [TTtangtangTT/Tingda](https://github.com/TTtangtangTT/Tingda) 的源码根目录执行。

## 1. 准备环境与编译依赖

- 使用 Windows x64、Windows PowerShell 5.1 或 PowerShell 7，以及 **.NET 9 SDK x64**。可用 `dotnet --list-sdks` 检查。
- 运行 WPF 应用需要 **.NET 桌面运行时 x64**。目标框架为 `net9.0-windows`，主程序允许使用更高主版本。用 `dotnet --list-runtimes` 查看 `Microsoft.WindowsDesktop.App`。测试项目建议保留 9.x 运行时。
- 本地回答需要支持 AVX2、FMA 和 BMI2 的 x64 处理器。按应用收听的测试需要 Windows 11。

**从 GitHub 获取的源码**不带 `nuget/` 和 `managed/`。首次运行下面的命令需要联网和 `curl.exe`。

```powershell
.\RestoreDeps.ps1
```

**已附带依赖的本地源码包**可直接离线检查。也可在联网电脑上完成还原，再把这两个目录复制到离线电脑的源码根目录。

```powershell
.\RestoreDeps.ps1 -VerifyOnly
```

脚本从 NuGet 官方源获取 NAudio.Core、NAudio.Wasapi 2.2.1 和 PdfPig 0.1.12，并从 org.k2fsa.sherpa.onnx 1.13.5 提取 `managed/sherpa-onnx.dll`。包与提取出的 DLL 都会核对 SHA-256。已有文件校验失败时，脚本保留原件。核实并移走异常文件后可重新还原。`NuGet.Config` 只使用本地 `nuget/`。

## 2. 只编译程序

```powershell
.\Build.ps1 -AppDirectory . -AppOnly
```

`-AppDirectory` 是必填参数。此处用 `.` 指向源码根目录，输出为 `build/exe/听答.exe` 和 `LICENSE.txt`。此模式跳过模型和原生运行库，适合检查编译。要运行转写和问答，按下一节构建。

需要同时跑源码测试时，直接执行下面的脚本即可。它会重新校验依赖、执行上述构建，再检查应用归组与断句、长停顿续接、合成音频转换、文件导入和全文检索。全程无需模型、音频设备或外部接口。

```powershell
.\Test-Source.ps1
```

## 3. 配合 Windows 运行包构建

下载[听答 Windows x64 运行包](https://github.com/TTtangtangTT/Tingda/releases/latest/download/Tingda-Windows-x64.zip)，解压到可写目录。链接指向最新版，复现旧版时请选与源码版本一致的运行包。把下面的 `$app` 改为直接包含 `听答 1.10.exe`、`speech/`、`brain/` 和 `licenses/` 的目录。

```powershell
$app = 'D:\听答'
.\Build.ps1 -AppDirectory $app
```

从 `build/app/听答.exe` 启动，保留旁边的资源目录和许可文件。请直接打开 EXE，以便 Windows 应用程序清单中的 UTF-8 设置生效。输入目录与构建输出目录应分开。

GitHub 运行包已带语音模型、词表及原生运行库。**约 2.50 GB 的 Qwen 回答模型需单独准备**。仅转写和使用外部接口回答时可跳过。

要在本机回答或执行完整验证，请打开 **`$app` 里的「听答 1.10.exe」**，点击「获取模型」→「下载回答模型」。已有文件可点「选取已有文件」。听答先校验，再把文件放入当前程序旁的 `brain/`。若在构建前完成安装，上述构建会一并复制模型。若已安装在 `build/app`，可把 `$app` 改为该目录的绝对路径用于下一节的验证。

## 4. 完整离线验证

还原依赖、备齐模型后，可断网运行以下命令。每份包含权重的输出目录约占 2.8 GB，构建中还会产生中间文件。

```powershell
.\Build.ps1 -AppDirectory $app -Verify
```

`-Verify` 在 `build/check/` 生成独立验证版，不能与 `-AppOnly` 同用。验证使用内置合成语音、虚构资料和本机回环模拟接口，检查模型文件、窗口布局、转写、回答和取消等流程。可追加 `-Guide 'D:\听答快速上手.pdf'` 检查配套中文说明的导入。日志和截图在 `build/checks/<时间戳>/`，成功时 `verification.txt` 末尾为 `PASS integration`。

隐身模式测试使用未显示的自有窗口，验证捕获排除标志的设置、回读、失效遮挡、退出恢复和内置音频流程，不录制桌面。若操作系统不支持该功能，日志会标明跳过对应的系统检查。特定会议软件的共享画面需在该软件中另行核对。

聊天和接口测试使用隔离目录、虚构项目和本机回环服务。测试覆盖输入防抖、快速退出恢复、存档冲突、临时聊天、删除、跨聊天隔离、历史记录筛选、改口纠正、上下文长度、资料授权和流式响应。测试程序不会读取实际的聊天目录或真实 API 密钥。

验证长对话时，先核对原聊天和原始发言是否完整。在普通窗口点回答下方的蓝色状态，打开「本轮问题和上下文」。自动收听时用「核对原话」检查条件和相关前文。手动提问时还可以核对「已提炼问题」或「模型总结」的内容。结果不应混入其他聊天、项目或未授权的恢复记录。隐身模式不显示核对入口。重启后从原记录重新选取内容，不复用之前的分析缓存。

用回环服务核对请求次数和正文。自动收听时，临时转写和准备工作留在本机，定稿后只发一次回答请求。若已提交的问题又合并了续说内容，会重新请求。手动提问时，短问题且上下文足够就直接回答。开启「模型分析」后，手动输入的长发言和较早的相关问答可合并为一次额外分析，分析与回答使用同一接口和模型。关闭开关后仍在本机筛选原话，跳过预读、提前起草和单独分析。接口兼容性重试另计。若接口因上下文过长拒绝回答请求，听答会缩短历史重试一次。

无本地回答模型的测试以回环服务核对应用资料前的授权，以及合并整理概览和判断补查内容时的请求次数。测试还会检查模型切换、当前 Windows 账户加密读写、重启复用和删除配置。测试目录不支持创建符号链接时，日志会标明该项跳过。

「联网分析」的离线自测使用模拟响应，覆盖开关、术语筛选、备用来源、引用和缓存隔离。同时检查来源分类和失败重试。

- 分别核对「网页」与「内置参考」、「直接匹配」与「基础概念」，区分请求超时和没有可靠匹配。
- 检查重试是否只查询暂无出处或仅有内置参考的条目，并保留已获取的网页。
- 只开启项目「联网分析」时，检查问答是否只复用已有参考、网页数据是否混入项目实测结果，以及「仅依据资料回答」能否停止分析。

### 单独验证问答联网

「模型设置」中的「问答联网」与「项目资料」中的「联网分析」分开验证。先按上文设置 `$app`。下面四种模式请分别运行，结束后查看 `build/checks/<时间戳>/verification.txt`。最后一行应为 `PASS integration`。

**离线回环**　用 `ECHODESK_QUESTIONWEB_ONLY=1` 模拟检索站点和回答接口，不使用实际会议、线上 API 或真实密钥。让检索请求保持等待，核对回答能否先显示、网页返回后原答是否保留。另检查定稿前不发查询，停止、切换聊天或撤销授权后旧结果不会混入新问题，追问可以复用参考。智能提词测试使用模拟 API，检查每题最多一次额外提词请求、原句匹配、隐私过滤和取消。

```powershell
$previous = $env:ECHODESK_QUESTIONWEB_ONLY
try {
    $env:ECHODESK_QUESTIONWEB_ONLY = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_QUESTIONWEB_ONLY = $previous
}
```

**本地语音计时（预设词）**　用 `ECHODESK_QUESTIONAUDIO_ONLY=1` 预热本机 Qwen，将同一段录音按实际语速回放六次。测试把识别出的语句作为正式提问提交，使用本机模拟检索服务。日常使用中的「试听示例」不会发起查询。

「问答联网」和「智能提词」同时开启、同时关闭各测三次，每组两次有 2.2 秒的句中停顿。“数据库索引”在预设词表中，无需额外调用模型提词。开启时让网页一直不返回，检查每次是否都能在网页返回前显示并完成回答。日志中的 `first` 分别记录从说完（`after voice`）、从转写定稿（`after final`）到窗口显示首字的用时。`18 chars` 从说完算到显示 18 个字。对比开关时请保持同一设备、相同音频和相同停顿时长。

```powershell
$previous = $env:ECHODESK_QUESTIONAUDIO_ONLY
try {
    $env:ECHODESK_QUESTIONAUDIO_ONLY = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_QUESTIONAUDIO_ONLY = $previous
}
```

**可选的真实网页查询（预设词）**　用 `ECHODESK_QUESTIONWEB_ONLINE=1` 检查 ByteTrack 公开论文的引用与追问复用。此模式使用本地回答模型和模拟转写，不调用实际会议或外部回答接口。对照 `question-web.png` 和 `question-follow.png`，检查迟到的「网页补充」是否独立显示，追问引用同一论文时是否只保留「来源」。

检索可能访问 Ultralytics、arXiv、维基百科和 Crossref。站点能看到术语或对应页面以及 IP 地址。此项测试需要实际取得论文，网络超时、站点变更或限流都可能导致失败。

```powershell
$previous = $env:ECHODESK_QUESTIONWEB_ONLINE
try {
    $env:ECHODESK_QUESTIONWEB_ONLINE = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_QUESTIONWEB_ONLINE = $previous
}
```

**本机提词**　设置 `ECHODESK_SMART_LOCAL_ONLY=1` 后运行下面的验证命令，仅用本机 Qwen 处理八个合成问题，覆盖中文新词、英文名称、临时改口和多术语比较。结束后请移除此变量，再做联网测试。

```powershell
$previous = $env:ECHODESK_SMART_LOCAL_ONLY
try {
    $env:ECHODESK_SMART_LOCAL_ONLY = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_SMART_LOCAL_ONLY = $previous
}
```

**可选的真实网页查询（智能提词）**　用 `ECHODESK_SMART_ONLINE=1` 和本机 Qwen 验证词表外技术名。测试提问“FlashInfer 的推理加速原理是什么？”。查看 `smart-settings.png` 和 `smart-web.png`，核对授权状态和单独显示的「网页补充」。测试还会检查追问能否复用来源、新问题能否打断本机提词。这项测试会实际联网，站点可见检索词或对应页面及 IP 地址。无需真实会议或外部回答接口。模型漏选、网络超时或站点变化都可能导致失败。

```powershell
$previous = $env:ECHODESK_SMART_ONLINE
try {
    $env:ECHODESK_SMART_ONLINE = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_SMART_ONLINE = $previous
}
```

### 单独验证实时收听和手动提问

下面的 PowerShell 代码依次运行八组测试。每组在独立的 `--verify` 进程中运行，使用隔离的设置目录和合成输入，不需要实际会议音频或 API 密钥。前五组验证自动收听，第六组检查窗口布局，最后两组验证手动提问。

- `ECHODESK_LIVEAPI_ONLY=1` 使用本机回环服务模拟 API。核对临时转写没有发出，定稿后请求包含更正后的条件，且遵守资料授权和恢复记录权限。检查自动收听和手动提问的请求次数。
- `ECHODESK_LIVEDRAFT_ONLY=1` 用本机 Qwen 起草回答，模拟继续说话、补充条件和最后一个词变化。测试先从 Redis 缓存改口为 MySQL 联合索引，再把另一题末尾的 Oracle 改为 MySQL。查看 `draft/verification.txt`，确认旧稿撤回，只有修正后的内容出现在回答、存档和导出中。定稿末尾有变化时按新问题重新回答。
- `ECHODESK_LIVELATENCY_ONLY=1` 模拟转写逐步更新，用本机 Qwen 回答短问题、1,205 字长发言和临时改口的问题。查看 `latency/live-long.png` 和日志。`first model text` 记录程序收到第一段回答的用时，`visible from final` 记录从转写定稿到窗口显示回答的用时。`visible from voice end` 还包括模拟的停顿等待。这组测试不经过语音识别。
- `ECHODESK_LIVEAUDIO_ONLY=1` 按实际语速将内置音频送入本机语音识别和回答流程，包含句中停顿 2.2 秒的样本。查看 `audio/verification.txt` 的 `PCM gap` 和 `visible`。`after voice` 从语音结束算起，`after final` 从转写定稿算起，都计到窗口显示回答。检查每次回放是否只生成一条问答。模型预热、处理器和问题内容都会影响结果。
- `ECHODESK_LIVEPROJECT_ONLY=1` 用 33 份合成文件、单独一句口头背景和分段提问检查资料预读，核对选中的原文和最终回答。结果在 `project/project-live.png`。
- `ECHODESK_LAYOUT_ONLY=1` 检查单排工具栏、窄窗口、隐身浮窗和恢复布局。使用模拟会议来源，需系统支持捕获保护。
- `ECHODESK_SEMANTICLOCAL_ONLY=1` 使用本机 Qwen。测试把“如何保证重复通知不会导致订单重复扣款？”放在 1,205 字的门店收银介绍中间。检查 `local/verification.txt` 中提炼的问题和背景是否保留唯一交易流水号、只能用现有 MySQL、不能增加 Redis 等条件，再对照 `local/long-question.png` 核对回答。第二个样本隔了 85 道其他练习，再用较长的会议背景追问 YOLOv8。查看 `local/combined-vision.png`，应能答出瓶盖缺陷和最新的单帧耗时上限 40 毫秒。
- `ECHODESK_SEMANTICAPI_ONLY=1` 使用本机回环服务模拟 API。检查短问题直答、关闭模型分析、合并处理长发言和早期记录、无效分析结果、换题、跨服务重试、认证与限流错误、停止与切换聊天，以及仅查原文时是否跳过模型请求。

```powershell
$exe = (Resolve-Path -LiteralPath 'build/check/听答.exe').Path
$report = Join-Path (Split-Path -Parent $exe) ('questions-' + [Guid]::NewGuid().ToString('N'))
$oldPrefs = $env:ECHODESK_PREFS_DIR
$oldLocal = $env:ECHODESK_SEMANTICLOCAL_ONLY
$oldApi = $env:ECHODESK_SEMANTICAPI_ONLY
$oldLiveApi = $env:ECHODESK_LIVEAPI_ONLY
$oldDraft = $env:ECHODESK_LIVEDRAFT_ONLY
$oldLatency = $env:ECHODESK_LIVELATENCY_ONLY
$oldAudio = $env:ECHODESK_LIVEAUDIO_ONLY
$oldProject = $env:ECHODESK_LIVEPROJECT_ONLY
$oldLayout = $env:ECHODESK_LAYOUT_ONLY
try {
    foreach ($mode in 'live-api','draft','latency','audio','project','layout','local','api') {
        $folder = Join-Path $report $mode
        $env:ECHODESK_PREFS_DIR = Join-Path $folder 'isolated-prefs'
        $env:ECHODESK_SEMANTICLOCAL_ONLY = if ($mode -eq 'local') { '1' } else { '0' }
        $env:ECHODESK_SEMANTICAPI_ONLY = if ($mode -eq 'api') { '1' } else { '0' }
        $env:ECHODESK_LIVEAPI_ONLY = if ($mode -eq 'live-api') { '1' } else { '0' }
        $env:ECHODESK_LIVEDRAFT_ONLY = if ($mode -eq 'draft') { '1' } else { '0' }
        $env:ECHODESK_LIVELATENCY_ONLY = if ($mode -eq 'latency') { '1' } else { '0' }
        $env:ECHODESK_LIVEPROJECT_ONLY = if ($mode -eq 'project') { '1' } else { '0' }
        $env:ECHODESK_LAYOUT_ONLY = if ($mode -eq 'layout') { '1' } else { '0' }
        $env:ECHODESK_LIVEAUDIO_ONLY = if ($mode -eq 'audio') { '1' } else { '0' }
        $job = Start-Process -FilePath $exe -ArgumentList '--verify', ('"' + $folder + '"') -WindowStyle Hidden -PassThru -Wait
        $log = Get-Content -LiteralPath (Join-Path $folder 'verification.txt') -Encoding UTF8 -ErrorAction Stop
        $log
        if ($job.ExitCode -ne 0 -or $log[-1] -ne 'PASS integration') { throw "Verification failed in $folder" }
    }
    $report
} finally {
    $env:ECHODESK_PREFS_DIR = $oldPrefs
    $env:ECHODESK_SEMANTICLOCAL_ONLY = $oldLocal
    $env:ECHODESK_SEMANTICAPI_ONLY = $oldApi
    $env:ECHODESK_LIVEAPI_ONLY = $oldLiveApi
    $env:ECHODESK_LIVEDRAFT_ONLY = $oldDraft
    $env:ECHODESK_LIVELATENCY_ONLY = $oldLatency
    $env:ECHODESK_LIVEAUDIO_ONLY = $oldAudio
    $env:ECHODESK_LIVEPROJECT_ONLY = $oldProject
    $env:ECHODESK_LAYOUT_ONLY = $oldLayout
}
```

### 可选的跨进程续问验证

完整验证生成 `build/check/听答.exe` 后，可以在本机用两个独立进程测试退出和恢复。测试使用临时目录内的合成问答、本机模型和当前 Windows 账户的加密存档。第一个进程完成四轮问答，期间从订单缓存转到联合索引，再回到缓存，把时间从 5 分钟更正为 20 秒，并留下一条未发送的草稿。第二个进程恢复草稿，发出第五问。查看最后的输出和 `resumed-answer.png`，核对回答是否沿用更正后的 20 秒和订单查询结果。程序检查历史引用情况，生成的文字需人工核对。

要复现第 123 问的长对话示例，将下面代码中所有 `ECHODESK_SAVELOCAL_ONLY` 和 `ECHODESK_RESUMELOCAL_ONLY` 分别换成 `ECHODESK_SAVELONG_ONLY` 和 `ECHODESK_RESUMELONG_ONLY`，再完整运行一次。第一个进程写入 122 轮合成问答及草稿，另存一段内容冲突的聊天。第二个进程恢复记录，提交第 123 问。查看 `long-answer.png` 和日志，核对「模型总结」是否包含第 1 轮的订单查询结果和第 7 轮更正的 20 秒，检查回答有没有混入另一段聊天的访客头像。

```powershell
$exe = (Resolve-Path -LiteralPath 'build/check/听答.exe').Path
$report = Join-Path (Split-Path -Parent $exe) ('restart-' + [Guid]::NewGuid().ToString('N'))
$oldPrefs = $env:ECHODESK_PREFS_DIR
$oldWrite = $env:ECHODESK_SAVELOCAL_ONLY
$oldRead = $env:ECHODESK_RESUMELOCAL_ONLY
try {
    $env:ECHODESK_PREFS_DIR = Join-Path $report 'isolated-appearance'
    foreach ($phase in 'write','read') {
        $env:ECHODESK_SAVELOCAL_ONLY = if ($phase -eq 'write') { '1' } else { '0' }
        $env:ECHODESK_RESUMELOCAL_ONLY = if ($phase -eq 'read') { '1' } else { '0' }
        $job = Start-Process -FilePath $exe -ArgumentList '--verify', ('"' + $report + '"') -WindowStyle Hidden -PassThru -Wait
        Get-Content -LiteralPath (Join-Path $report 'verification.txt') -Encoding UTF8
        if ($job.ExitCode -ne 0) { throw 'Restart check failed' }
    }
} finally {
    $env:ECHODESK_PREFS_DIR = $oldPrefs
    $env:ECHODESK_SAVELOCAL_ONLY = $oldWrite
    $env:ECHODESK_RESUMELOCAL_ONLY = $oldRead
}
```

### 可选的项目资料联网分析验证

准备好本地回答模型并允许联网后，单独运行以下命令。此模式保持「问答联网」关闭，用两份虚构项目分别测试导入前和导入后勾选「联网分析」。本地模型从项目片段中筛选技术概念，测试检查能否找到 DINOv2、FlashAttention 和 YOLOv8 的出处，以及提问和追问时是否只复用已查到的内容、避免把网页数据当成项目实测结果。

第三份合成资料停用筛选模型，核对六个候选概念的直接匹配、基础概念和内置参考，随后用本地模型回答 ByteTrack 相关问题。日志分别给出网页和内置参考数量。

检索可能访问 Ultralytics、arXiv、维基百科和 Crossref。站点可见查询术语或对应页面及你的 IP 地址。测试不调用外部回答模型。网络状况、站点限流或网页变化可能影响结果。

```powershell
$previous = $env:ECHODESK_WEB_ONLINE
try {
    $env:ECHODESK_WEB_ONLINE = '1'
    .\Build.ps1 -AppDirectory $app -Verify
} finally {
    $env:ECHODESK_WEB_ONLINE = $previous
}
```

### 按需运行专项测试

下面三项复用 `$app\speech` 和内置 `Example.wav`，分别检查停顿续说、已提交问题之间的语音间隔、连续发言的长度保护。它们不需要 Qwen。

```powershell
dotnet run -c Release --project .\speech-test\SpeechTest.csproj "-p:AssetsDir=$app" -- --pause-test
dotnet run -c Release --project .\speech-test\SpeechTest.csproj "-p:AssetsDir=$app" -- --gap-test
dotnet run -c Release --project .\speech-test\SpeechTest.csproj "-p:AssetsDir=$app" -- --pause-stress
```

外观测试使用独立的空目录，检查中文字体和设置读写。窗口效果测试只创建隐藏窗口。

```powershell
$profileDir = Join-Path $PWD ("build/style-" + [Guid]::NewGuid().ToString('N'))
dotnet run -c Release --project .\style-data-test\StyleTest.csproj -- $profileDir
dotnet run -c Release --project .\effects-test\EffectsTest.csproj
```

Windows 11 上可用静默子进程验证进程身份。第二条命令还会通过已连接的输出设备播放极低电平测试信号，检查进程树的音频隔离和退出行为。

```powershell
dotnet run -c Release --project .\capture-test\CaptureTest.csproj -- --identity-test
dotnet run -c Release --project .\capture-test\CaptureTest.csproj -- --process-test
```

## 5. 自编译 C++ 回答引擎

一般构建可以直接用运行包中的 `brain/EchoBrain.dll`。如需修改引擎，准备 Visual Studio 2022 的「使用 C++ 的桌面开发」工具和 CMake 3.22 以上版本。按[原生组件说明](Desk/LocalBrainNative/README.md)获取并核验 llama.cpp **b6760** 源码。假设已解压到 `build/llama.cpp-b6760/`，在仓库根目录的开发者 PowerShell 执行

```powershell
$llama = (Resolve-Path -LiteralPath '.\build\llama.cpp-b6760').Path
cmake -S .\Desk\LocalBrainNative -B .\build\native -G 'Visual Studio 17 2022' -A x64 "-DLLAMA_SOURCE=$llama"
cmake --build .\build\native --config Release --target EchoBrain --parallel 6
```

将 `build/native/Release/EchoBrain.dll` 放到一份独立测试用的应用副本的 `brain/`，保留原版 DLL。把 `$app` 指向这份副本，运行加载、生成和中断测试。

```powershell
.\Desk\LocalBrainNative\Tests\Run.ps1 -AppDirectory $app
```

### 文件校验与版本

- `Desk/LocalBrain.cs` 在加载前校验 `brain/Qwen3-4B-Instruct-2507-Q4_K_M.gguf`。v1.10.0 使用的文件为 2,497,281,120 字节，SHA-256 为 `3605803B982CB64AEAD44F6C1B2AE36E3ACDB41D8E46C8A94C6533BC4C67E597`。其他量化版本仅改名无法通过校验。
- `Desk/Transcriber.cs` 固定语音模型、词表和原生语音库的校验值。组件来源和许可见运行目录的 `speech/NOTICE.txt`、`brain/SOURCES.txt` 和 `licenses/`。
- `Desk/ModelCatalog.cs` 按发布版 `EchoBrain.dll` 的大小和 SHA-256 检查文件。自编译的 DLL 可能与原版不同，此时「校验文件」或完整验证会报差异。需要复现发布版时，请使用原版 DLL。
