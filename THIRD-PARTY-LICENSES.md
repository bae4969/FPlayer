# Third-Party Licenses

FPlayer itself is licensed under the MIT License (see `LICENSE`).
FPlayer distributes or dynamically loads the following third-party components, all of which permit free personal and corporate internal use:

## 1. libmpv (`libmpv-2.dll`, LGPL build)
- **Project**: mpv media player & FFmpeg (built with LGPL-only configuration via `zhongfly/mpv-winbuild`)
- **Upstream Websites**:
  - https://mpv.io/
  - https://ffmpeg.org/
  - https://github.com/zhongfly/mpv-winbuild
- **License**: GNU LGPL v2.1+ / GNU LGPL v3.0 (depending on enabled LGPLv3 codecs)
- **Compliance Note**:
  - FPlayer does **not** statically link `libmpv`. At runtime, FPlayer extracts `libmpv-2.dll` into `%LocalAppData%\FPlayer\engine\libmpv-2.dll` as a separate, dynamically loaded shared library (`NativeLibrary.Load`).
  - Users may replace `%LocalAppData%\FPlayer\engine\libmpv-2.dll` (or specify a custom `EnginePath` in `FPlayer.json`) with any ABI-compatible LGPL `libmpv-2.dll` build at any time. FPlayer records a managed hash marker (`.managed-sha256`) and will never overwrite a user-replaced DLL.
  - Corresponding source code and build scripts are publicly available at the upstream repositories listed above.

## 2. .NET Runtime, WPF & System.Text.Encoding.CodePages
- **Author**: Microsoft Corporation & .NET Foundation
- **License**: MIT License
- **Website**: https://github.com/dotnet/runtime
