using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Latchkey;

/// <summary>
/// One picture of the game window at the size it was captured, as plain
/// R,G,B bytes. It does no analysis itself.
/// </summary>
public sealed class Frame
{
    public int W { get; }
    public int H { get; }

    /// <summary>When the picture was taken, on the same clock the rest of the program uses.</summary>
    public long TakenMs { get; }

    /// <summary>R,G,B bytes, row by row from the top, no padding. Length is W * H * 3.</summary>
    public byte[] Rgb { get; }

    public Frame(int w, int h, byte[] rgb, long takenMs)
    {
        if (rgb.Length != w * h * 3) throw new ArgumentException("rgb must hold w * h * 3 bytes");
        W = w;
        H = h;
        Rgb = rgb;
        TakenMs = takenMs;
    }

    public static Frame FromBitmap(Bitmap source, long takenMs)
    {
        int w = source.Width, h = source.Height;
        var rgb = new byte[w * h * 3];
        BitmapData data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[data.Stride];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                int d = y * w * 3;
                for (int x = 0, s = 0; x < w; x++, s += 3, d += 3)
                {
                    rgb[d] = row[s + 2];     // bitmap memory order is B,G,R
                    rgb[d + 1] = row[s + 1];
                    rgb[d + 2] = row[s];
                }
            }
        }
        finally
        {
            source.UnlockBits(data);
        }
        return new Frame(w, h, rgb, takenMs);
    }

    public Bitmap ToBitmap()
    {
        var picture = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        BitmapData data = picture.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[data.Stride];
            for (int y = 0; y < H; y++)
            {
                int s = y * W * 3;
                for (int x = 0, d = 0; x < W; x++, s += 3, d += 3)
                {
                    row[d] = Rgb[s + 2];
                    row[d + 1] = Rgb[s + 1];
                    row[d + 2] = Rgb[s];
                }
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally
        {
            picture.UnlockBits(data);
        }
        return picture;
    }
}
