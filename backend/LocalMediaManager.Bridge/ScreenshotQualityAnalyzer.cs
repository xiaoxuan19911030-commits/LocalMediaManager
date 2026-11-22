using SkiaSharp;

namespace LocalMediaManager.Bridge;

public sealed record ScreenshotQuality(double Brightness, double BlackRatio, double Sharpness, ulong PerceptualHash);

public static class ScreenshotQualityAnalyzer
{
    public static ScreenshotQuality Analyze(string path)
    {
        using SKBitmap? source = DecodeScaled(path, 256);
        if (source is null) throw new InvalidDataException("候选截图无法解码。");
        using SKBitmap bitmap = source.Resize(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Opaque), SKSamplingOptions.Default)
            ?? throw new InvalidDataException("候选截图无法分析。");
        double sum = 0;
        int black = 0;
        double laplacian = 0;
        var gray = new double[64, 64];
        ReadOnlySpan<byte> pixels = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        for (int y = 0; y < 64; y++)
        {
            int rowStart = y * rowBytes;
            for (int x = 0; x < 64; x++)
            {
                int src = rowStart + (x * 4);
                byte b = pixels[src];
                byte g = pixels[src + 1];
                byte r = pixels[src + 2];
                double value = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255d;
                gray[y, x] = value;
                sum += value;
                if (value < 0.05) black++;
            }
        }
        for (int y = 1; y < 63; y++)
        for (int x = 1; x < 63; x++)
            laplacian += Math.Abs((4 * gray[y, x]) - gray[y - 1, x] - gray[y + 1, x] - gray[y, x - 1] - gray[y, x + 1]);
        // Standard 9x8 block-averaged dHash across the full 64x64 frame.
        var grid = new double[8, 9];
        for (int by = 0; by < 8; by++)
        {
            int y0 = by * 8, y1 = y0 + 8;
            for (int bx = 0; bx < 9; bx++)
            {
                int x0 = (bx * 64) / 9;
                int x1 = Math.Max(x0 + 1, ((bx + 1) * 64) / 9);
                double blockSum = 0;
                int blockCount = 0;
                for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) { blockSum += gray[y, x]; blockCount++; }
                grid[by, bx] = blockSum / blockCount;
            }
        }
        ulong hash = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            hash <<= 1;
            if (grid[y, x] > grid[y, x + 1]) hash |= 1;
        }
        return new(sum / 4096, black / 4096d, laplacian / (62 * 62), hash);
    }

    private static SKBitmap? DecodeScaled(string path, int targetMaxSide)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using SKCodec? codec = SKCodec.Create(stream);
            if (codec is not null && codec.Info.Width > 0 && codec.Info.Height > 0)
            {
                int maxSide = Math.Max(codec.Info.Width, codec.Info.Height);
                if (maxSide > targetMaxSide)
                {
                    float desiredScale = Math.Clamp((float)targetMaxSide / maxSide, 0.125f, 1.0f);
                    SKSizeI scaled = codec.GetScaledDimensions(desiredScale);
                    if (scaled.Width > 0 && scaled.Height > 0 && (scaled.Width < codec.Info.Width || scaled.Height < codec.Info.Height))
                    {
                        var targetInfo = new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                        var scaledBitmap = new SKBitmap(targetInfo);
                        SKCodecResult result = codec.GetPixels(targetInfo, scaledBitmap.GetPixels());
                        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                            return scaledBitmap;
                        scaledBitmap.Dispose();
                    }
                }
            }
        }
        catch { /* fall through to standard decode */ }
        return SKBitmap.Decode(path);
    }

    public static int HashDistance(ulong left, ulong right) => System.Numerics.BitOperations.PopCount(left ^ right);
}
