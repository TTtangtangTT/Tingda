# 本地回答组件

听答在进程内载入 `brain/EchoBrain.dll`。只改 C# 代码时，沿用发布目录中的 DLL 和已安装的回答模型即可。本地回答无需启动服务器、占用端口或另装 Python 和 CUDA。

## 权重和授权

本地回答使用 [Qwen3-4B-Instruct-2507](https://modelscope.cn/models/Qwen/Qwen3-4B-Instruct-2507) 的 [Unsloth Q4_K_M 量化权重](https://modelscope.cn/models/unsloth/Qwen3-4B-Instruct-2507-GGUF)，共 2,497,281,120 字节，采用 Apache License 2.0。推理后端来自 [llama.cpp b6760](https://github.com/ggml-org/llama.cpp/tree/b6760)，使用 MIT 许可。许可原文和校验值位于程序的 `brain` 目录。

GitHub 下载包中未附 GGUF。点「获取模型」可下载或导入已有文件。也可以在新目录中用 PowerShell 下载，校验通过后将 GGUF 放入程序旁的 `brain` 目录。装好后可离线使用。

```powershell
$model = 'Qwen3-4B-Instruct-2507-Q4_K_M.gguf'
curl.exe -fsSL --continue-at - "https://modelscope.cn/models/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/master/$model" -o $model
if ((Get-FileHash -LiteralPath $model -Algorithm SHA256).Hash -ne '3605803B982CB64AEAD44F6C1B2AE36E3ACDB41D8E46C8A94C6533BC4C67E597') {
    throw '模型校验未通过。请核实文件版本是否正确。'
}
```

## 运行本地问答测试

安装 .NET 9 SDK 后，在当前目录执行以下命令。把路径替换为含 `brain` 文件夹的程序目录。测试直接使用这份模型，默认在系统临时目录生成独立的测试程序。可用 `-BuildDirectory` 指定存放编译产物的目录。

```powershell
.\Tests\Run.ps1 -AppDirectory 'D:\听答'
```

测试记录加载时间、前缀预热时间、首段文字和完整回答的用时。它还检查生成中断、长输入中断、回调异常、超出上下文长度、取消后重试和带排队任务的释放流程。测试直接调用本地引擎，绕过桌面端的个人信息填空模板。模型输出会随采样发生变化，尤其要核对个人资料、研究结论和数字。所有问题及背景均为合成示例。

## 重新构建原生 DLL

需要 Windows x64、Visual Studio 2022 的 C++ 桌面开发工具和 CMake 3.22 或更高版本。用开发者 PowerShell 进入当前目录，执行以下命令。构建在独立的 `_native_build` 目录进行。

```powershell
New-Item -ItemType Directory -Force -Path _native_build | Out-Null
curl.exe -fsSL https://codeload.github.com/ggml-org/llama.cpp/zip/refs/tags/b6760 -o _native_build/llama-b6760.zip
$hash = (Get-FileHash -LiteralPath _native_build/llama-b6760.zip -Algorithm SHA256).Hash
if ($hash -ne '15317B3EEE4A60C1783FE88AFB0D2F18182DDAC430D9DA6ABEDA4CF1E53609FB') {
    throw '请核实 llama.cpp b6760 源码来源和版本。'
}
tar.exe -xf _native_build/llama-b6760.zip -C _native_build
$source = (Resolve-Path -LiteralPath _native_build/llama.cpp-b6760).Path
cmake -S . -B _native_build/x64 -G "Visual Studio 17 2022" -A x64 "-DLLAMA_SOURCE=$source"
cmake --build _native_build/x64 --config Release --target EchoBrain --parallel 6
```

产物位于 `_native_build/x64/Release/EchoBrain.dll`。关闭软件后把它放到程序旁的 `brain` 目录。原生库静态链接 CPU 后端和 MSVC 运行库，目标处理器需要 AVX2、FMA 和 BMI2。

## 接口约定

- `LocalBrain.cs` 通过绝对路径加载 DLL，每个实例串行处理推理请求。`brain_cancel` 可以在模型加载、上下文计算和逐词生成时发出停止信号。
- `brain_generate` 的回调接收原始 UTF-8 片段。调用方须使用增量解码器，避免在中文字符中间断开。回调返回 0 时停止生成。
- 上下文共 4,096 个词元，其中给回答预留 512 个。前一轮与本轮逐词元相同的前缀可复用，首个差异及之后的旧内容在计算前移除。
- 原模型文件名、字节数和 SHA-256 固定在 `LocalBrain.cs` 中。更换模型时要同步检查分词规则、对话格式、计算后端兼容性和许可证。
