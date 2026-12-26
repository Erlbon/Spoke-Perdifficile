New in 0.1.0.2: the small file can use the .NET that Roda's Spokes share. Nothing else is changed.

Perdifficile reads your PDFs, sorts their pages, fills them in, signs them, and scans papers. It never changes the PDF you open: what you do goes in a copy beside it, saved after every change.

## Install

1. Download `Spoke-Perdifficile-0.1.0.2-win-x64.zip`, and unpack it. You need 64-bit Windows 10 or 11.
2. Double-click `Perdifficile.exe`.

The small file, `-net10`, is for Roda, and for PCs that have the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

## Things to know

- This is an early version. **Scanning is not tested with a real scanner yet**, only with a stand-in for one.
- Also not tested: a real printer, a form from a bank or a tax office, and writing with a pen or a finger.
- Your signature is a picture, as on paper. It is no digital proof of who signed.
- It cannot make the words in a scan searchable, make a PDF smaller, or put a password on it.
- The files are not signed, so Windows can show a warning the first time. `SHA256SUMS` holds the checksums.
