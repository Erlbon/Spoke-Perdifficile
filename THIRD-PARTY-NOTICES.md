# Third-party notices

Perdifficile is licensed under the Apache License 2.0 (`LICENSE`). It comes with these parts, each under its own licence.

## PDFium

It reads, draws and writes the PDFs. `pdfium.dll` is PDFium (https://pdfium.googlesource.com/pdfium/, Copyright The PDFium Authors,
BSD 3-Clause and Apache License 2.0), as built by Benoît Blanchon (https://github.com/bblanchon/pdfium-binaries, chromium/8230,
MIT License). PDFium contains parts by others, among them FreeType, libjpeg-turbo, OpenJPEG, Little CMS, zlib and Anti-Grain Geometry.
All the licences are in `licences/PDFium.txt`.

## NAPS2.Sdk

It speaks to the scanner. NAPS2.Sdk, NAPS2.Images, NAPS2.Images.Wpf, NAPS2.Internals and NAPS2.Escl 1.6.1
(https://www.naps2.com/sdk, Copyright 2009-2026 NAPS2 Contributors) are under the GNU Lesser General Public License 2.1 or later. The full
text is in `licences/NAPS2-LGPL-2.1.txt`. They are not changed, and they are files of their own beside the program, so you can put in
your own version. The source is at https://github.com/cyanfish/naps2.

These come with it. The full texts of their licences are in `licences/Other-parts.txt`.

| Part | Copyright | Licence |
|---|---|---|
| NAPS2.PdfSharp 1.0.2 (`PdfSharpCore.dll`) | 2005-2007 empira Software GmbH, 2016 David Dunscombe | MIT |
| NAPS2.Mdns 1.0.1 (`Makaretu.Dns.Multicast.New.dll`), Makaretu.Dns 2.0.1 | 2018-2019 Richard Schneider | MIT |
| NAPS2.NTwain 1.0.1 (`NTwain.dll`) | 2012 Yin-Chun Wang | MIT |
| NAPS2.Wia 2.0.3 | 2018-2023 Ben Olden-Cooligan | MIT |
| SharpZipLib 1.4.2 | 2000-2022 SharpZipLib Contributors | MIT |
| StandardSocketsHttpHandler 2.2.0 | Tal Aloni, .NET Foundation and Contributors | MIT |
| Microsoft.Bcl.AsyncInterfaces, Microsoft.Extensions.*.Abstractions 10.0.10 | Microsoft Corporation | MIT |
| GrpcDotNetNamedPipes 3.1.0 | 2020 Google LLC | Apache 2.0 |
| Grpc.Core.Api 2.67.0 | 2019 The gRPC Authors | Apache 2.0 |
| SimpleBase 1.3.1 | 2014-2017 Sedat Kapanoglu | Apache 2.0 |
| SixLabors.Fonts 1.0.1 | Six Labors | Apache 2.0 |
| ZXing.Net 0.16.11 | Michael Jahn and the ZXing authors | Apache 2.0 |
| Google.Protobuf 3.29.3 | 2015 Google Inc. | BSD 3-Clause |

## Jost, Atkinson Hyperlegible Next, Atkinson Hyperlegible Mono (SIL Open Font License 1.1)

Roda's typefaces, in `Roda-Look/Fonts` (the submodule Roda-Look) and built into the program. Their licences' full texts are the
`*-OFL.txt` files there and in the `Fonts` folder beside the program. The fonts are not changed and are not sold on their own.

- Jost: https://github.com/indestructible-type/Jost, version 3.710 (Light, Regular, Medium, SemiBold, Bold, Italic). Copyright 2020
  The Jost Project Authors.
- Atkinson Hyperlegible Next: https://github.com/googlefonts/atkinson-hyperlegible-next, version 2.001 (Regular, Medium, SemiBold,
  Bold, Italic), made by the Braille Institute of America. Copyright 2020-2024 The Atkinson Hyperlegible Next Project Authors.
- Atkinson Hyperlegible Mono: https://github.com/googlefonts/atkinson-hyperlegible-next-mono (Regular, Bold, Italic, Bold Italic),
  made by the Braille Institute of America. Copyright 2020-2024 The Atkinson Hyperlegible Mono Project Authors.

Text you write on a page is saved in the PDF with the letters of Atkinson Hyperlegible Next it uses.
