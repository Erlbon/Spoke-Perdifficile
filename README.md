# Spoke-Perdifficile

Spoke-Perdifficile reads your PDFs, sorts their pages, fills them in, signs them, and scans papers. It is made for
[Roda](https://github.com/Erlbon/Roda), a desktop for Windows, but it also works alone.

*Perdifficile* is Latin for "very difficult". That is what PDF used to be. The letters P, D and F are in it, in that order.

Get it from [the releases](https://github.com/Erlbon/Spoke-Perdifficile/releases). This is an early version; scanning is not tested with a real
scanner yet.

## What it does

- **Read:** all the pages on the left, the one you read in the middle. Find words, copy them, make the page larger, print.
- **Pages:** drag them into the order you want. Turn them, take some out, save some alone, or put in another PDF or a picture.
- **Fill in:** type in the boxes of a form. On a paper without boxes you can put text, ticks and crosses anywhere.
- **Sign:** draw your signature once, or take it from a photo. Then put it on the page, with today's date if you like.
- **Scan** from the glass or the feeder, into a new PDF or into the one you have open.

## Your original

Perdifficile never changes the PDF you open. The first time you change something, it makes a copy beside it, called for example
**Cabin rental - edited** or **Cabin rental - signed**. The copy is saved after every change, and Undo works all the way back.

The tick **Put the original in the Recycle Bin** is off each time you start Perdifficile.

## Your signature

It is a picture of your name, as on paper. It is no digital proof of who signed. It is kept only on your PC, locked to your Windows
account, and **Forget my signature** deletes it.

If a PDF already has a digital signature, Perdifficile says so, and asks before you change your copy: a change breaks that signature.
It does not check whether a digital signature is valid.

## What it cannot do yet

- Make the words in a scan searchable, make a PDF smaller, or put a password on it
- Show forms made only for Adobe's own programs (XFA)
- Do the sums some forms do by themselves
- Follow links in a PDF
- Use a scanner that has only a TWAIN driver

## What you need

- 64-bit Windows 10 or 11
- Nothing more for the large zip: .NET is in it. The small one (`-net10`) needs the
  [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- To scan: a scanner that Windows knows, or one on your network that speaks eSCL (also called AirScan)

Perdifficile never goes online. It only talks to scanners on your own network, and only when you choose **Scan**.

[For developers](docs/DEVELOPING.md) · [Parts made by others](THIRD-PARTY-NOTICES.md)
