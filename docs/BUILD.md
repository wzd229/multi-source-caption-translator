# 从源码构建

## 目录

- `standalone/`：多源字幕时间轴助手主程序、Python 服务、网页收音扩展及合成测试样本。
- `upstream/`：原 LiveCaptions-Translator 的固定上游快照，版权、原说明及许可证保留。
- `docs/`：使用、功能边界、隐私与许可说明。
- `tools/build-source.ps1`：通用源码构建脚本。

## Windows 主程序

准备 Windows 11 x64、.NET 8 SDK 和 Python 3.11 x64。安装 Microsoft Visual C++ x64 运行库，以满足 CTranslate2 等本机依赖。

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\build-source.ps1 -OutputDirectory .\artifacts\app
```

脚本使用 `dotnet publish` 构建自包含 Windows x64 前端，复制服务、扩展和合成样本，并在输出目录创建 Python 环境、安装 `standalone/service/requirements.txt`。此过程需要下载 NuGet / PyPI 依赖，不下载语音模型，也不复制用户历史或密钥。

源代码构建得到的 Python venv 用于本机开发，不应直接冒充可移植运行时。发布版使用经过独立装配和检查的运行时；重新分发时要包含它的许可证。首次运行按设置界面选择 Python、模型、CPU / GPU 设备及可选库目录。

也可分别运行：

```powershell
dotnet build .\standalone\WzdCaptions.csproj -c Release
py -3.11 -m venv .\artifacts\python-env
.\artifacts\python-env\Scripts\python.exe -m pip install -r .\standalone\service\requirements.txt
```

模型应是可供 faster-whisper / CTranslate2 使用的本地目录，例如包含 `model.bin` 与对应配置、分词器文件的转换模型。不要把任意原始权重文件夹当作已转换模型。

## GPU 识别

发布包不包含从其他软件目录复制来的 PyTorch / NVIDIA DLL。GPU 模式需要用户提供与 CTranslate2 版本兼容的 CUDA / cuDNN 运行库目录。当前公开环境以 CTranslate2 4.9.1 为基础，具体兼容要求按 [CTranslate2 官方安装说明](https://opennmt.net/CTranslate2/installation.html) 和 [faster-whisper](https://github.com/SYSTRAN/faster-whisper#requirements) 核对。

CPU 模式用于无需 GPU 库的配置与测试，大模型在 CPU 上可能需要较长时间。模型、并发数和硬件共同决定吞吐，不把空闲显存当作实时性能保证。

## 原项目兼容版

```powershell
dotnet build .\upstream\LiveCaptionsTranslator.csproj -c Release
```

原项目需要的 Windows 实时字幕语言包和首次配置按 `upstream/README_zh-CN.md` 完成。兼容模式是独立入口，保留原版配置与功能语义。

## 回归检查

主程序支持 `--styles-regression`、`--history-regression`、`--history-performance-regression`、`--performance-regression`、`--group-window-regression`、`--compact-panel-regression` 等开发检查入口。它们使用隐藏 WPF 控件和合成测试数据；不是实际网页捕获验收。

网页扩展源码没有远程脚本依赖，加载 `standalone/browser-extension` 即可；Node 模拟检查不能代替用户在真实浏览器授予每个标签的收音访问。
