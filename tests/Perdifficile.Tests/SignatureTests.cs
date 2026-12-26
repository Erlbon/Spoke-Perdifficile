using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile.Tests;

public class SignatureTests
{
    private const int W = 800, H = 500;

    /// <summary>Paper with a shadow across it, from bright to rather dark, and maybe a thick line of ink.</summary>
    private static BitmapSource Photo(bool ink)
    {
        var grey = new byte[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                grey[y * W + x] = ink && x is >= 200 and < 600 && y is >= 240 and < 252 ? (byte)30 : (byte)(235 - 100 * x / W);
        return BitmapSource.Create(W, H, 96, 96, PixelFormats.Gray8, null, grey, W);
    }

    [Fact]
    public void Only_the_ink_is_taken_from_a_photo_with_a_shadow()
    {
        BitmapSource? found = Signature.FromPicture(Photo(true));

        Assert.NotNull(found);
        Assert.InRange(found.PixelWidth, 396, 404);
        Assert.InRange(found.PixelHeight, 10, 14);
        var middle = new byte[4];
        found.CopyPixels(new(200, 6, 1, 1), middle, 4, 0);
        Assert.Equal(255, middle[3]);
        Assert.Null(Signature.FromPicture(Photo(false)));
    }
}
