<img src="logo.png" alt="" width="60">

# 听答 · 面试与答辩助手

听答把会议里的问题转成文字，从简历、论文和项目资料中找出相关段落，整理成一份参考回答。也可以直接打字提问，或只看原文。

**[下载 Windows 版](https://github.com/TTtangtangTT/Tingda/releases/latest/download/Tingda-Windows-x64.zip)**　·　[项目主页](https://tttangtangtt.github.io/Tingda/)　·　[两页使用指南](docs/Tingda-Guide.pdf)　·　[构建与测试](BUILDING.md)

![一条订单查询的提问和回答，右侧为深色外观设置](docs/assets/preview.png)

## 第一次使用

1. 下载 `Tingda-Windows-x64.zip`，完整解压到可写目录。保留 `brain`、`speech`、`licenses` 文件夹和 `LICENSE.txt`，双击 **听答 1.1.exe**。如提示缺少运行环境，请安装 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。
2. **仅转写或查找原文**可以直接使用。需要在本机生成回答时，点「获取模型」，从魔搭社区下载约 2.50 GB 的回答模型，或选取已有的同版 GGUF 文件。安装时会核对 SHA-256。也可在「设置」中接入兼容 Chat Completions 的外部接口。
3. 点「试用内置音频」，听答会转写一个中途停顿的问题。这一步只用随程序提供的示例，已安装本地模型时还会显示回答。
4. 在「背景资料」中导入文件，核对项目概览，点「应用资料」。可先问一句“我在这个项目里负责什么？”，再点「核对资料」查看出处。

适用 Windows 10 / 11 x64。按应用收听建议使用 Windows 11，其他情况下可选会议所用的扬声器或耳机。本地回答需要支持 AVX2、FMA 和 BMI2 的处理器。

## 提问和资料

- **实时转写**　选「指定应用」时，同一软件的多个进程归到一行。选「播放设备」时，其他软件在该设备上播放的声音也可能被转写。
- **停顿和追问**　对方接着说时，听答根据前后措辞判断是否合并，最多回看 30 秒。补充条件会触发重答，原回答会保留到新内容可以阅读。独立问题另起一条。遇到误判，可编辑问题重新提问。
- **导入进度**　支持 PDF、DOCX、PPTX、XLSX、CSV、TXT、Markdown 和常见源码。读取时显示文件名、当前份数和总进度。建索引和归纳时显示用时。重复文件、空文件等会单独说明。扫描件请先识别文字。
- **核对原文**　勾选「仅依据资料回答」后，听答直接摘取相关原文，找不到依据时会说明。需要下次继续使用，可另存为 `.tingda` 项目，用同一 Windows 账户打开。

<details>
<summary>查看导入进度和原文检索示例</summary>

![导入第 2 份文件，底部有当前行数、总进度和停止按钮](docs/assets/import.png)
![在压测记录里找到响应时间变化的原文](docs/assets/sources.png)

</details>

## 本地处理与外部接口

语音由 SenseVoiceSmall 在本机转写，Silero VAD 检测说话和停顿。回答模型为 Qwen3-4B-Instruct-2507（Q4_K_M），安装后可离线使用。点击「本地模型」可查看版本、文件大小和校验结果。

听答接收电脑播放的声音，不主动打开麦克风，不保存录音。退出后不保留会话。需要留档时，请在关闭前导出记录。

启用外部接口后，提问、选中的资料片段和必要的前一轮问答会发往配置的服务。使用「用 API 归纳」前会再次确认。接口密钥只在本次运行中使用。请先去掉资料中的敏感信息。

使用前请确认面试、答辩或会议允许使用此类工具，并征得参与者同意。转写和回答可能出错，涉及个人经历、数据和结论时请核对原文。

## 许可与反馈

**源码公开，仅限非商业使用。** 允许个人学习、非商业教学和科研等用途。商业使用及未经书面许可的再分发受限，具体见[听答非商业使用许可协议](LICENSE.txt)。欢迎分享本页或[发布页](https://github.com/TTtangtangTT/Tingda/releases)的链接。

第三方组件按各自的许可使用。详见[语音组件](assets/speech/NOTICE.txt)、[回答模型与引擎](assets/brain/SOURCES.txt)和[其他依赖](assets/licenses/ThirdParty.txt)。

许可咨询与使用反馈请联系 [yiyeservice@163.com](mailto:yiyeservice@163.com)。反馈问题时请附上软件版本和复现步骤，隐去个人信息及密钥。

版权所有 © 2026 TTtangtangTT。
