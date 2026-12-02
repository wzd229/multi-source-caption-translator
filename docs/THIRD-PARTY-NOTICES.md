# 第三方组件与许可

本项目的源代码使用 Apache-2.0，保留 SakiRinn 和原项目贡献者的版权。二进制运行库、模型及资源按各自许可证分发。

| 组件 | 用途 | 许可来源 |
|---|---|---|
| LiveCaptions-Translator | 原版 Windows 实时字幕、翻译与界面基础 | 本仓库 `LICENSE`、`NOTICE` 和 `upstream/LICENSE` |
| NAudio 2.2.1 | Windows 音频接口 | MIT，随二进制附带对应许可证 |
| .NET / Windows Desktop Runtime | WPF 主程序 | 随自包含前端附带的 .NET 许可证和第三方声明 |
| CPython | 本机 Python 服务 | 运行时附带的 Python 许可证 |
| faster-whisper / CTranslate2 | 本地语音识别 | 安装发行包的许可证；运行时包附完整许可目录 |
| PyAV / FFmpeg | 本地音视频解码 | PyAV 与其实际构建所附的 FFmpeg 许可文本 |
| aiohttp、NumPy、ONNX Runtime、tokenizers 等 | 网络、本机推理与预处理 | 按运行时包的许可清单及对应文件 |
| Whisper 转换模型 | 语音识别权重 | 模型由用户另行选择或下载，遵循该模型发布者的许可 |

运行时许可目录从实际包含的发行包收集。CUDA / cuDNN、PyTorch 和模型缓存不从开发者其他软件目录复制进公开包；需要 GPU 的用户按对应发布者的说明自行配置。
