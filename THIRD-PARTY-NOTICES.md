# Third-party notices

The application and installer are implemented in C# using Microsoft .NET / WPF.

Self-contained distributions include Microsoft .NET runtime components. Their license and third-party notices are distributed as `DOTNET-LICENSE.TXT` and `DOTNET-THIRD-PARTY-NOTICES.TXT`. The .NET project is licensed primarily under the MIT license; see https://github.com/dotnet/runtime and https://github.com/dotnet/wpf.

BLF is a proprietary Vector Informatik logging format. The independently implemented reader uses the published object layouts documented by these open-source projects as interoperability references:

- Vector BLF: https://github.com/Technica-Engineering/vector_blf (GPL-3.0).
- python-can BLF/ASC format implementations: https://github.com/hardbyte/python-can (LGPL-3.0).

Development-only regression fixtures are generated with python-can and cantools (MIT, https://github.com/cantools/cantools). These tools are not bundled into, imported by, or required by the shipped application or installer. The implementation uses no third-party charting package.

MessageReader is an independent viewer and is not affiliated with or endorsed by Vector Informatik or Microsoft. Third-party names identify interoperable formats or runtime components.
