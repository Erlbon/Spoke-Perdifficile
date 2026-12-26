// Licensed under the Apache License 2.0.
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using NAPS2.Images;
using NAPS2.Images.Wpf;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;

namespace Perdifficile;

/// <summary>The user's scanner, through NAPS2.Sdk: with its Windows driver (WIA), or over the network without one (ESCL, which most newer ones speak).</summary>
internal sealed class Scanner : IDisposable
{
    private const int Dpi = 300;

    private readonly ScanningContext _context = new(new WpfImageContext());
    private readonly ScanController _controller;

    /// <summary>How much of the page is in, from 0 to 1. Not every scanner tells.</summary>
    public event Action<int, double>? Progress;

    public Scanner()
    {
        _controller = new ScanController(_context);
        _controller.PageProgress += (_, e) => Progress?.Invoke(e.PageNumber, e.Progress);
    }

    public void Dispose() => _context.Dispose();

    /// <summary>The scanners with a Windows driver come at once; those on the network take a few seconds.</summary>
    public async IAsyncEnumerable<ScanDevice> Find([EnumeratorCancellation] CancellationToken stop)
    {
        foreach (Driver driver in new[] { Driver.Wia, Driver.Escl })
            await foreach (ScanDevice device in _controller.GetDevices(driver, stop)) yield return device;
    }

    public async Task<PaperSourceCaps?> Can(ScanDevice device, CancellationToken stop) => (await _controller.GetCaps(device, stop)).PaperSourceCaps;

    /// <summary>Each page as it comes in, as a PDF of its own.</summary>
    public async IAsyncEnumerable<byte[]> Scan(ScanDevice device, PaperSource from, bool colour, [EnumeratorCancellation] CancellationToken stop)
    {
        var options = new ScanOptions { Device = device, Driver = device.Driver, PaperSource = from, Dpi = Dpi, PageSize = PageSize.A4, BitDepth = colour ? BitDepth.Color : BitDepth.Grayscale };
        await foreach (ProcessedImage page in _controller.Scan(options, stop))
        {
            using (page)
                yield return await Task.Run(() =>
                {
                    using IMemoryImage picture = page.Render();
                    using var jpeg = new MemoryStream();
                    picture.Save(jpeg, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = 80 });
                    double dpi = picture.HorizontalResolution > 0 ? picture.HorizontalResolution : Dpi;
                    return Binder.FromPicture(jpeg.ToArray(), new Size(picture.Width * 72 / dpi, picture.Height * 72 / dpi));
                });
        }
    }

    /// <summary>What the user can do about it.</summary>
    public static string Reason(Exception e) => e switch
    {
        DeviceFeederEmptyException => "The feeder is empty. Put the papers in and try again.",
        DevicePaperJamException => "A paper is stuck in the scanner.",
        DeviceCoverOpenException => "The scanner's lid is open.",
        DeviceBusyException or DeviceWarmingUpException => "The scanner is busy. Try again in a moment.",
        NoFeederSupportException => "This scanner has no feeder. Put the paper on the glass.",
        _ => "The scanner did not answer. Is it switched on, and on the same network as this PC?",
    };
}
