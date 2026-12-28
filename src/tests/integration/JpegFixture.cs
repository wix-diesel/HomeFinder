using SkiaSharp;

namespace IntegrationTests;

internal static class JpegFixture
{
    internal static MemoryStream CreateOrientedJpeg(SKEncodedOrigin origin)
    {
        using var bitmap = new SKBitmap(80, 40);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint())
        {
            for (var i = 0; i < 4; i++)
            {
                paint.Color = CornerColor("RGBY"[i]);
                canvas.DrawRect(i % 2 * 40, i / 2 * 20, 40, 20, paint);
            }
        }
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = encoded.ToArray();
        var stream = new MemoryStream();
        stream.Write(jpeg.AsSpan(0, 2));
        // JPEG APP1: Exif ヘッダー、リトルエンディアン TIFF、向きと架空の日時タグ。
        stream.Write([
            0xFF, 0xE1, 0x00, 0x42, 0x45, 0x78, 0x69, 0x66, 0x00, 0x00,
            0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x02, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,
            (byte)origin, 0x00, 0x00, 0x00,
            // DateTime (ASCII 20 バイト) は TIFF 先頭から 38 バイト目に格納する。
            0x32, 0x01, 0x02, 0x00, 0x14, 0x00, 0x00, 0x00,
            0x26, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ]);
        stream.Write("2025:04:03 12:34:56\0"u8);
        stream.Write(jpeg.AsSpan(2));
        stream.Position = 0;
        return stream;
    }

    internal static SKColor CornerColor(char corner) => corner switch
    {
        'R' => SKColors.Red,
        'G' => SKColors.Lime,
        'B' => SKColors.Blue,
        'Y' => SKColors.Yellow,
        _ => throw new ArgumentOutOfRangeException(nameof(corner)),
    };
}
