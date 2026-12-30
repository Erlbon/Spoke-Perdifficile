# Spoke-Perdifficile for developers

Back to the [README](../README.md).

## Build

You need 64-bit Windows 10 or 11 and the .NET 10 SDK.

```powershell
git submodule update --init   # Roda-Look, the box Roda and its Spokes share
dotnet build src/Perdifficile/Perdifficile.csproj
dotnet test tests/Perdifficile.Tests/Perdifficile.Tests.csproj
```

`pack.ps1` makes the files of a release in `release`: one zip with .NET in it, a small one that uses the .NET in
`..\DotNet` (Roda's) or the one in Windows, and their checksums. A push to `main`
with a new version in `Directory.Build.props` publishes them (`.github/workflows/release.yml`).

The tests draw letters and signatures with WPF, which draws nothing while Windows is locked.

## How it works

- **A document** is a list of pages (`Engine/Sheets.cs`). Each page knows which PDF it comes from, how the user turned it, and the marks
  on it. A change makes a new list, so Undo is the list before.
- **The copy** (`Engine/Binder.cs`) is made anew from the PDFs after every change, in the background. The first PDF is the one the others
  go into, so its form and its bookmarks stay. A form in a PDF that was added becomes part of the page.
- **Saving** (`Engine/Work.cs`): the copy is whole in a file of its own before it takes the old copy's place.
- **PDFium** (`Engine/Pdfium.cs`, `Engine/Pdf.cs`) can only do one thing at a time. All calls go through one lock.
- **Places on a page** are in points from the top left corner, as the PDF shows the page. What the user has turned is not in them.
- **Text on a page** (`Engine/Letters.cs`) uses the same font and the same widths on the screen and in the PDF.
- **The desk** (`Desk.cs`) only has the pages near the part that is seen, so a PDF of 1500 pages costs little more than a short one.
- **Scanning** (`Engine/Scanner.cs`) asks Windows (WIA) first, then the network (eSCL).
- **The look** is Roda's: Metal Light for its light themes, Dark for the others.

## What was checked, and what was not

Checked on 26 Dec 2026:

- Every tool with the mouse and the keys, in the real window on a desktop that is not shown.
- Eleven PDFs that came with other programs: in the copy, every word and every picture of a page is the same, except for the mark put on it.
- A PDF of 1518 pages: it opened in 0.1 seconds and was saved in 0.6.
- PDFs that are damaged, locked with a password, locked against changes, or have a digital signature.
- A copy that another program holds.
- Scanning with a stand-in for an eSCL scanner: glass, feeder, stop, and an empty feeder.

Not checked: a scan with a real scanner, printing on a real printer, a real form from a bank or a tax office, pen and touch.
