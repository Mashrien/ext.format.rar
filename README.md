# MNXArchiver RAR extension

`ext.format.rar.mnxp` adds RAR browsing, extraction, and preview reads to
[MNXArchiver](https://github.com/Mashrien/MNXArchiver). Version 2.0.0 implements
native plugin ABI 1 and accepts host versions 2.0.0 through 3.0.999.

The extension reads RAR 1.5 through 4 and RAR5 archives, including solid archives
and multipart sets. Open the first `.rar` or `.part01.rar` volume and keep all
volumes together. Passwords require support in the host. Creating or modifying
RAR archives is unsupported.

## Install

Version 2.0.0 requires an **x86-64-v3 CPU and OS support for AVX2** with
its default Linux x64 and Windows x64 NativeAOT builds. AVX-512 is not enabled
or required by this target. Use **MNXArchiver 3.0** to load plugin 2.0 releases;
earlier stock hosts only accept plugin 1.0 releases. Native ABI 1 is unchanged.

Download the library for your operating system from this repository's Releases.
Copy `ext.format.rar.mnxp` into the folder shown by MNXArchiver under
**Help > Open Plugins Dir**, then restart the application. The file contains the
.NET runtime and SharpCompress; no separate .NET installation is needed to use it.
Linux builds are native shared libraries, and Windows builds are ordinary DLLs.

The optional Windows executable/library experiment lives separately in
[ext.format.rar-exlib](https://github.com/Mashrien/ext.format.rar-exlib).

## Build

The `x86-64-v3` target applies only to `linux-x64` and `win-x64` NativeAOT
builds and respects an explicit `IlcInstructionSet` override. For a baseline
x64 build use `dotnet publish -c Release -r linux-x64 -p:IlcInstructionSet=x86-64`
(or `win-x64` on Windows). Other architectures retain their compiler defaults.

Install the .NET 10 SDK. Linux NativeAOT also requires Clang and the system linker
and development libraries; Windows requires Visual Studio C++ build tools and a
Windows SDK. Run the Windows command in an x64 Visual Studio Developer PowerShell.

```sh
./build.sh
# Optional runtime and output directory:
./build.sh linux-x64 /absolute/path/to/output
```

```powershell
./build.ps1
./build.ps1 -OutputDirectory C:\build\rar
```

Default outputs are `../MNX_Builds/ext.format.rar/linux-x64` and
`../MNX_Builds/ext.format.rar/win-x64`, relative to this checkout. Both contain
`ext.format.rar.mnxp`. The project pins SharpCompress 1.0.0 and uses NativeAOT
compiler pack 10.0.14 or newer when the SDK's bundled pack is older.

## Source map

| File | Responsibility |
| --- | --- |
| `NativeExports.cs` | C ABI entry points, response ownership, request dispatch and cancellation |
| `PluginProtocol.cs` | ABI 1 messages, version negotiation, JSON metadata and limits |
| `RarSession.cs` | Listing, solid/non-solid decoding, extraction and preview reads |
| `RarVolumes.cs` | Multipart naming, sequence ordering and missing-volume checks |
| `RarPaths.cs` | Entry normalization, destination checks, link and device rejection |
| `NativeExtension.targets` | Rename the published shared library to `.mnxp` |
| `tests/verify_rar.py` | Native ABI integration checks against independent `unar` output |

## Verify

The existing integration harness needs Python 3, `unar`, and upstream
SharpCompress test archives. Use the commit recorded by the SharpCompress 1.0.0
NuGet package, and keep this fixture checkout outside the plugin repository:

```sh
git clone https://github.com/adamhathcock/sharpcompress.git /tmp/rar-fixtures
git -C /tmp/rar-fixtures checkout b6cc95af73950c914e0c6ce7ea3511528ede1121
python3 tests/verify_rar.py \
  ../MNX_Builds/ext.format.rar/linux-x64/ext.format.rar.mnxp \
  /tmp/rar-fixtures/tests/TestArchives/Archives
```

The harness checks eight archive families, file lists and extracted SHA-256
hashes, preview bytes, ABI/version negotiation, cancellation, overwrite refusal,
and unsafe entry rejection. Fixture archives belong to upstream and are not
bundled here.

## License

Plugin code is licensed under [GPL-3.0-only](LICENSE). The bundled
[SharpCompress 1.0.0](https://www.nuget.org/packages/SharpCompress/1.0.0) dependency
is MIT licensed; preserve [its license notice](SharpCompress-LICENSE.txt) when
redistributing the compiled plugin. SharpCompress's source is available from
[its upstream repository](https://github.com/adamhathcock/sharpcompress).

## Host compatibility and build numbering

This revision targets MNXArchiver **3.1** and `mnx` **1.4** (host contract 3.1). `mnxi` does not load archive modules. Release 2.1.0 uses an automatically incremented fourth version component from `BuildNumber.txt`; the native descriptor reports that exact assembly version. A normal project build or publish reserves a new counter. Set `PluginBuildNumber` explicitly only when reproducing an already reserved release across platforms.
