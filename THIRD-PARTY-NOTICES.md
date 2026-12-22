# Third-party notices

The code of Actions is under the MIT License in `LICENSE`. `ActionsSetup.exe` also installs these components, each under its own terms. Paths are relative to the installation folder.

| Component | Licence | Text |
| --- | --- | --- |
| .NET 10 Runtime and Windows Desktop Runtime, Microsoft and contributors | MIT, with further notices | `licenses\microsoft.*.txt` |
| Python 3.14.7, Python Software Foundation | PSF License 2.0, with further notices | `python\LICENSE.txt` |
| NumPy 2.5.3, NumPy Developers | BSD 3-Clause, with further notices | `ml\lib\numpy-2.5.3.dist-info\licenses` |
| ONNX Runtime 1.32.0, Microsoft | MIT, with further notices | `ml\lib\onnxruntime\LICENSE`, `ThirdPartyNotices.txt` |
| Microsoft Visual C++ runtime libraries (`msvcp140*.dll`, `vcruntime140*.dll`), unmodified | Microsoft Software License Terms, distributable code | `python\LICENSE-msvc.txt` |
| Language model in `.model\intent` | Apache License 2.0 | `licenses\Apache-2.0.txt` |

## Voice input

Only `ActionsSetup-Voice.exe` installs these. Their texts are in `licenses\voice`.

| Component | Licence | Text |
| --- | --- | --- |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) build b5907 with ggml, the ggml authors | MIT | `whisper.cpp.txt` |
| Whisper speech models by OpenAI, converted to ggml and quantized by the whisper.cpp authors | MIT | `openai-whisper.txt` |
| cpp-httplib, yhirose, inside `whisper-server.exe` | MIT | `cpp-httplib.txt` |
| JSON for Modern C++, Niels Lohmann, inside `whisper-server.exe` | MIT | `nlohmann-json.txt` |
| miniaudio, David Reid, inside `whisper-server.exe` | Public domain or MIT-0 | `miniaudio.txt` |
| Microsoft Visual C++ runtime libraries, unmodified, also `vcomp140.dll` | Microsoft Software License Terms, distributable code | `voice\LICENSE-msvc.txt` |

## Language model

The model is derived from [paraphrase-multilingual-MiniLM-L12-v2](https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2) by the Sentence-Transformers authors, under the Apache License 2.0. For Actions it was fine-tuned on commands, its vocabulary was reduced to English and Russian, and it was exported to ONNX with 8-bit weights. The changed model is available under the same licence.

Nils Reimers and Iryna Gurevych, [Sentence-BERT: Sentence Embeddings using Siamese BERT-Networks](https://arxiv.org/abs/1908.10084), EMNLP 2019.
