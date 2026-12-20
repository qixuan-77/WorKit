# WorKit 第三方组件与模型

本项目代码和自绘图标按仓库 [MIT 许可](LICENSE) 提供。随附的第三方软件及模型分别适用其原始许可。以下许可文件的相对路径以 ZIP 解压目录为准。

| 组件 | 来源与权利人 | 随包声明 |
| --- | --- | --- |
| .NET 10 和 Windows Desktop Runtime，win-x64 | [.NET Foundation 与贡献者](https://github.com/dotnet/runtime)，[Windows Forms](https://github.com/dotnet/winforms) | MIT，见 licenses/dotnet-license.txt、desktop-license.txt、dotnet-notices.txt |
| ONNX Runtime CPU 及 C# 绑定 1.20.1 | Microsoft Corporation，[原生与托管包](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.20.1)、[源码](https://github.com/microsoft/onnxruntime/tree/v1.20.1) | MIT，见 licenses/onnx-license.txt、onnx-managed-license.txt 及两份 notices。另附 onnx-privacy.txt，应用在推理前关闭运行时遥测 |
| PP-OCRv4 中文检测与中英文识别模型 | 百度 PaddlePaddle / PaddleOCR 贡献者，[原模型和权重说明](https://github.com/PaddlePaddle/PaddleOCR/blob/release/2.7/doc/doc_ch/models_list.md)、[识别模型卡](https://huggingface.co/PaddlePaddle/PP-OCRv4_mobile_rec) | Apache License 2.0，见 [licenses/Apache-2.0.txt](licenses/Apache-2.0.txt) |
| ONNX 转换版本 | [RapidAI / RapidOCR](https://github.com/RapidAI/RapidOCR#%EF%B8%8F-license) 将百度模型转为 ONNX，并在识别模型中包含字符表。WorKit 使用其 [1.4.4 wheel](https://pypi.org/project/rapidocr-onnxruntime/1.4.4/#files) 内的两个模型 | 保留上游模型的 Apache-2.0 许可。只重命名文件，未修改模型内容，不包含 Python 包或其代码 |

## 可选本地 AI

基础包的 `inference` 目录使用 [ggml-org/llama.cpp b13494](https://github.com/ggml-org/llama.cpp/releases/tag/b13494) 官方 Windows CPU x64 发行版。原包 `llama-b13494-bin-win-cpu-x64.zip` 共 27,699,250 字节，SHA-256 为 `60d3182c9ef369847771545e47a28904823e3309ca5c36044f1ab503c00acf9f`。仅随附服务器、CPU 后端、视觉与必要的公共库及声明，保留上游二进制。ggml 贡献者的 MIT 许可见 [llama.cpp.txt](licenses/llama.cpp.txt)。OpenMP 许可见 `inference/LICENSE-LLVM-OpenMP`，上游 JSON、cpp-httplib、Wuffs 和哈希工具的声明见 `licenses/llama-*.txt`。

[Qwen3-VL-4B-Instruct-GGUF](https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/tree/1cd86afb9a95c410a6038ab3b40d8b578c892266) 由 Qwen 团队以 [Apache 2.0](licenses/Apache-2.0.txt) 提供。权重由用户在设置中主动从固定版本下载，未随基础包分发，内容不做修改。

| 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| Qwen3VL-4B-Instruct-Q4_K_M.gguf | 2,497,281,664 | 66358cb18bb6b3b1b6675aa412c7a88ef01d228f481184d13668e5201c730a0a |
| mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf | 453,974,304 | 30ba2c7dd3127a4561b6cba9d13d0f711c91bdb38742e2f56d73c8cb596bd06d |

## OCR 模型复核

从 rapidocr_onnxruntime-1.4.4-py3-none-any.whl 的 rapidocr_onnxruntime/models 目录提取。SHA-256 如下。

| 文件 | SHA-256 |
| --- | --- |
| wheel | 971d7d5f223a7a808662229df1ef69893809d8457d834e6373d3854bc1782cbf |
| ch_PP-OCRv4_det_infer.onnx → models/det.onnx | d2a7720d45a54257208b1e13e36a8479894cb74155a5efe29462512d42f49da9 |
| ch_PP-OCRv4_rec_infer.onnx → models/rec.onnx | 48fc40f24f6d2a207a2b1091d3437eb3cc3eb6b676dc3ef9c37384005483683b |

Windows 提供系统 API、微软雅黑 UI、输入法和剪贴板。ONNX Runtime 的 Windows CPU 版本使用 [Microsoft Visual C++ 运行库](https://onnxruntime.ai/docs/install/#requirements)。本机已具备该系统组件。因未核实 Visual Studio 再分发授权，未从 Windows 目录提取 DLL，详见[微软的分发说明](https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files)。
