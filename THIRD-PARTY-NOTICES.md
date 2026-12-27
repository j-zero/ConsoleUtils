# Third-party notices

ConsoleUtils is under the [MIT license](LICENSE). The parts below come from others and keep their own licenses.
The license texts are in [`licenses/`](licenses) and are part of every release.

## Included source code

| Files | Origin | License |
|---|---|---|
| `ConsoleUtils/cross.core/ConsoleExtensions.cs` | [Pastel](https://github.com/silkfire/Pastel), Copyright (c) 2018 Gabriel Bider | MIT |
| `ConsoleUtils/SevenZipExtractor/` | [SevenZipExtractor](https://github.com/adoconnection/SevenZipExtractor), Copyright (c) 2017 Alexander Selishchev | MIT |
| `ConsoleUtils/kb/HTMLHelper.cs` | Copyright (c) 2014 Arthur Teplitzki | MIT |
| `ConsoleUtils/cross.core/Crc32.cs`, `Crc32Slice8.cs`, `Crc32Slice16.cs`, `Crc64.cs`, `Elf32.cs` | Copyright (c) Damien Guard, [damieng.com](http://damieng.com) | [Apache 2.0](licenses/Apache-2.0.txt) |
| `ConsoleUtils/windows.core/NtfsDataStreams.cs` | Copyright 2020 Emzi0767 | [Apache 2.0](licenses/Apache-2.0.txt) |

The files may have been changed for ConsoleUtils.

## Included binaries

`ConsoleUtils/SevenZipExtractor/x64/7z.dll` and `x86/7z.dll` are [7-Zip](https://www.7-zip.org) 21.07, Copyright (c) 1999-2021 Igor Pavlov.
They are under the [GNU LGPL 2.1](licenses/LGPL-2.1.txt) or later, parts of them with the unRAR license restriction or under the BSD 3-clause license,
see [licenses/7-Zip.txt](licenses/7-Zip.txt). The source code is available at https://github.com/ip7z/7zip/tree/21.07.

## NuGet packages

| Package | Copyright | License |
|---|---|---|
| [Mime](https://github.com/hey-red/Mime) | Copyright (c) 2018 red | MIT |
| [MimeTypesMap](https://github.com/hey-red/MimeTypesMap) | Copyright (c) 2018 red | MIT |
| [TimeZoneNames](https://github.com/mattjohnsonpint/TimeZoneNames) | Matt Johnson-Pint | MIT |
| `System.*` | Microsoft Corporation | MIT |

`Mime` contains libmagic from [file](https://github.com/file/file), see [licenses/libmagic.txt](licenses/libmagic.txt).

## Short code snippets

These parts follow published examples. They are not covered by the MIT license of ConsoleUtils.

Answers on Stack Overflow (CC BY-SA):

| File | Source |
|---|---|
| `bits/bits.cs` (`Rot13`) | https://stackoverflow.com/a/18739120 |
| `chaos/EnumerableExtensions.cs` | https://stackoverflow.com/a/108836 |
| `cross.core/ConvertHelper.cs` | https://stackoverflow.com/a/321404 |
| `cross.core/EncodingHelper.cs` | https://stackoverflow.com/a/19283954 |
| `cross.core/UnitHelper.cs`, `free/Program.cs`, `windows.core/FilesystemEntryInfo.cs` | https://stackoverflow.com/a/14488941 |
| `hekate/CredentialManager.cs` | https://stackoverflow.com/a/22435672 |
| `hexe/hexe.cs` | https://stackoverflow.com/a/38625726, https://stackoverflow.com/q/16252518 |
| `kb/Program.cs` (`ExtractBetweenTwoStrings`) | https://stackoverflow.com/a/68299877 |
| `tulpn/TCPTable.cs` | https://stackoverflow.com/a/577660 |
| `windows.core/ParentProcessHelper.cs` | https://stackoverflow.com/a/3346055 |

Others, without a stated license:

| File | Source |
|---|---|
| `cross.core/ConsoleHelper.cs` (`VarDump`) | https://ruuddottech.blogspot.com/2009/07/php-vardump-method-for-c.html |
| `SevenZipExtractor/SevenZipExtractor.targets` | https://www.dxsdata.com/2019/02/visual-studio-adding-unmanaged-dll-or-any-file-to-projects-nuget-package-output/ |

## Text of the MIT license

It applies to the parts marked with MIT above, together with their copyright lines.

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
