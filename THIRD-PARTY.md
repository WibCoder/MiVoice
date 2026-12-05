# Third-party dependencies

- Microsoft ONNX Runtime and supporting .NET libraries are fetched from the official NuGet feed. The setup script extracts package license and third-party notices into `deps/licenses/`.
- SenseVoice ONNX weights and tokens are separately fetched from the [k2-fsa maintainer's pinned distribution](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/tree/2365baeacb507f821a0c8120fcee3d484dba7a07). Its license reference is downloaded alongside the model. Check upstream terms before redistributing any model files. No model files are part of this source snapshot.
- Windows Framework/WinRT components are supplied by the local Windows installation, not bundled.
