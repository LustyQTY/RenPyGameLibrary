# 攻略导入依赖

GuideBuild.ps1 在编译时读取 PdfReader.zip，将它嵌入程序的 Guide.PdfReader.zip 资源。程序仅从这个资源加载 PDF 组件。导入文档不会访问网络或解压 DLL 到硬盘。TXT、Markdown、HTML 与 DOCX 使用 .NET 自带功能。

## 重新获取

下表是各依赖在 NuGet 官方源的固定包和 SHA-256。解压包后取下列框架目录的 DLL，按原文件名置于 ZIP 根目录。PdfPig 仅需 Core、主库、Fonts、Tokenization 和 Tokens 五个 DLL，不包含 Package 与 DocumentLayoutAnalysis。保留包内两份许可和本说明。

| 包 | 目录 | SHA-256 |
| --- | --- | --- |
| [Microsoft.Bcl.HashCode 6.0.0](https://api.nuget.org/v3-flatcontainer/microsoft.bcl.hashcode/6.0.0/microsoft.bcl.hashcode.6.0.0.nupkg) | lib/net462 | f3b9b2bab0bf8cc717d5fdf6d7aee3ec54e36d9e85bd41347acae161319cbd6b |
| [PdfPig 0.1.16](https://api.nuget.org/v3-flatcontainer/pdfpig/0.1.16/pdfpig.0.1.16.nupkg) | lib/net471 | d67171846ea8c28f50359137065fec4514266d7a32b23eae6c5f2ebed8ffcfc4 |
| [System.Buffers 4.6.0](https://api.nuget.org/v3-flatcontainer/system.buffers/4.6.0/system.buffers.4.6.0.nupkg) | lib/net462 | 736425805075e8895f066b3960bb1308543f41e2a84baa61d5af6675192afc97 |
| [System.Memory 4.6.0](https://api.nuget.org/v3-flatcontainer/system.memory/4.6.0/system.memory.4.6.0.nupkg) | lib/net462 | 3a10042b350ce9e11a1fdf4370668ccf6a452c6feafcde0a556aaa881614385a |
| [System.Numerics.Vectors 4.6.0](https://api.nuget.org/v3-flatcontainer/system.numerics.vectors/4.6.0/system.numerics.vectors.4.6.0.nupkg) | lib/net462 | 7ca4b7b964361e647af6f3610c7a8f2d834eb77aa98e25903976431ef444d475 |
| [System.Runtime.CompilerServices.Unsafe 6.1.0](https://api.nuget.org/v3-flatcontainer/system.runtime.compilerservices.unsafe/6.1.0/system.runtime.compilerservices.unsafe.6.1.0.nupkg) | lib/net462 | 372aaaa51707ba6cd2c69b2044382e0f9486c1d50d1c16e8d0e39dccb4c8cc25 |

[PdfPig 原版许可](https://github.com/UglyToad/PdfPig/blob/a7bb35662bbbf405efddad50aedc9bcdcf515afc/LICENSE) 包括 Apache 2.0 及所用第三方声明。Microsoft 的五个包采用 MIT 许可。发布包中的二进制文件均为上游原件，未修改。
