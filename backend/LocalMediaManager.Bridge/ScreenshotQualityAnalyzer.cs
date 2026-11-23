using SkiaSharp;

namespace LocalMediaManager.Bridge;

public sealed record ScreenshotQuality(
    double Brightness,
    double BlackRatio,
    double Sharpness,
    ulong PerceptualHash,
    ulong VerticalHash = 0,
    double OverexposedRatio = 0,
    double Contrast = 0,
    double Saturation = 0,
    double CenterBrightness = 0,
    double[]? ColorHistogram = null,
    double[]? StructureVector = null);

public static class ScreenshotQualityAnalyzer
{
    private const int HistogramBins = 48;
    private const int StructureGrid = 16;

    public static ScreenshotQuality Analyze(string path)
    {
        using SKBitmap? source = DecodeScaled(path, 256);
        if (source is null) throw new InvalidDataException("候选截图无法解码。");

        int detailMax = Math.Max(source.Width, source.Height);
        int detailW = detailMax > 256 ? Math.Max(32, (int)Math.Round(source.Width * 256d / detailMax)) : source.Width;
        int detailH = detailMax > 256 ? Math.Max(32, (int)Math.Round(source.Height * 256d / detailMax)) : source.Height;
        using SKBitmap detail = source.Resize(new SKImageInfo(detailW, detailH, SKColorType.Bgra8888, SKAlphaType.Opaque), SKSamplingOptions.Default)
            ?? throw new InvalidDataException("候选截图无法分析。");
        using SKBitmap bitmap = source.Resize(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Opaque), SKSamplingOptions.Default)
            ?? throw new InvalidDataException("候选截图无法分析。");

        var detailLum = new double[detailH, detailW];
        var histogram = new double[HistogramBins];
        double dSum = 0, dSumSq = 0, dSatSum = 0, cSum = 0;
        int dBlack = 0, dOver = 0, cCount = 0;
        int cx0 = (int)(detailW * 0.2), cx1 = (int)(detailW * 0.8);
        int cy0 = (int)(detailH * 0.2), cy1 = (int)(detailH * 0.8);

        ReadOnlySpan<byte> dPixels = detail.GetPixelSpan();
        int dRowBytes = detail.RowBytes;
        for (int y = 0; y < detailH; y++)
        {
            int rowStart = y * dRowBytes;
            bool inCy = y >= cy0 && y <= cy1;
            for (int x = 0; x < detailW; x++)
            {
                int src = rowStart + (x * 4);
                double b = dPixels[src] / 255d;
                double g = dPixels[src + 1] / 255d;
                double r = dPixels[src + 2] / 255d;
                double lum = (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
                detailLum[y, x] = lum;
                dSum += lum;
                dSumSq += lum * lum;
                if (lum < 0.05) dBlack++;
                if (lum > 0.94) dOver++;
                if (inCy && x >= cx0 && x <= cx1) { cSum += lum; cCount++; }

                double maxC = Math.Max(r, Math.Max(g, b));
                double minC = Math.Min(r, Math.Min(g, b));
                double delta = maxC - minC;
                double sat = maxC > 0.01 ? delta / maxC : 0d;
                dSatSum += sat;

                int bin;
                if (sat < 0.12 || maxC < 0.08)
                {
                    // Bins 36..47 represent achromatic brightness bands.
                    bin = 36 + Math.Clamp((int)(lum * 12), 0, 11);
                }
                else
                {
                    double hue;
                    if (Math.Abs(maxC - r) < 1e-9) hue = ((g - b) / delta) % 6d;
                    else if (Math.Abs(maxC - g) < 1e-9) hue = ((b - r) / delta) + 2d;
                    else hue = ((r - g) / delta) + 4d;
                    if (hue < 0) hue += 6d;
                    int hBin = Math.Clamp((int)(hue * 2d), 0, 11);
                    int vBand = maxC < 0.38 ? 0 : (maxC < 0.72 ? 1 : 2);
                    bin = (hBin * 3) + vBand;
                }
                histogram[bin] += 1d;
            }
        }

        int dTotal = Math.Max(1, detailW * detailH);
        double brightness = dSum / dTotal;
        double contrast = Math.Sqrt(Math.Max(0d, (dSumSq / dTotal) - (brightness * brightness)));
        double overexposedRatio = dOver / (double)dTotal;
        double saturation = dSatSum / dTotal;
        double centerBrightness = cCount > 0 ? cSum / cCount : brightness;
        for (int i = 0; i < HistogramBins; i++) histogram[i] /= dTotal;

        // Center-weighted Laplacian sharpness on the <=256px detail bitmap.
        double detailLap = 0d, detailWeight = 0d;
        if (detailW >= 4 && detailH >= 4)
        {
            int sx0 = (int)(detailW * 0.15), sx1 = (int)(detailW * 0.85);
            int sy0 = (int)(detailH * 0.15), sy1 = (int)(detailH * 0.85);
            for (int y = 1; y < detailH - 1; y++)
            {
                bool inCenterY = y >= sy0 && y <= sy1;
                for (int x = 1; x < detailW - 1; x++)
                {
                    double w = (inCenterY && x >= sx0 && x <= sx1) ? 1.6 : 0.7;
                    double resp = Math.Abs((4 * detailLum[y, x]) - detailLum[y - 1, x] - detailLum[y + 1, x] - detailLum[y, x - 1] - detailLum[y, x + 1]);
                    detailLap += resp * w;
                    detailWeight += w;
                }
            }
        }

        double laplacian64 = 0d;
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
                gray[y, x] = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255d;
            }
        }
        double lap64Weight = 0d;
        for (int y = 1; y < 63; y++)
        {
            bool cy = y >= 10 && y <= 54;
            for (int x = 1; x < 63; x++)
            {
                double w = (cy && x >= 10 && x <= 54) ? 1.5 : 0.75;
                laplacian64 += Math.Abs((4 * gray[y, x]) - gray[y - 1, x] - gray[y + 1, x] - gray[y, x - 1] - gray[y, x + 1]) * w;
                lap64Weight += w;
            }
        }
        double sharp64 = laplacian64 / Math.Max(1d, lap64Weight);
        double sharpDetail = (detailLap / Math.Max(1d, detailWeight)) * 2.1;
        double sharpness = (sharp64 * 0.5) + (sharpDetail * 0.5);

        // Horizontal 9x8 block-averaged dHash + Vertical 8x9 block-averaged dHash.
        var hGrid = BlockAverage(gray, 8, 9);
        ulong hHash = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            hHash <<= 1;
            if (hGrid[y, x] > hGrid[y, x + 1]) hHash |= 1;
        }

        var vGrid = BlockAverage(gray, 9, 8);
        ulong vHash = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            vHash <<= 1;
            if (vGrid[y, x] > vGrid[y + 1, x]) vHash |= 1;
        }

        // 16x16 mean-centered normalized luminance structure vector (256 dims).
        var structGrid = BlockAverage(gray, StructureGrid, StructureGrid);
        var structure = new double[StructureGrid * StructureGrid];
        double sMean = 0;
        for (int y = 0; y < StructureGrid; y++)
        for (int x = 0; x < StructureGrid; x++)
        {
            double val = structGrid[y, x];
            structure[(y * StructureGrid) + x] = val;
            sMean += val;
        }
        sMean /= structure.Length;
        double normSq = 0;
        for (int i = 0; i < structure.Length; i++)
        {
            structure[i] -= sMean;
            normSq += structure[i] * structure[i];
        }
        double norm = Math.Sqrt(normSq);
        if (norm > 1e-6)
        {
            for (int i = 0; i < structure.Length; i++) structure[i] /= norm;
        }

        return new(
            brightness,
            dBlack / (double)dTotal,
            sharpness,
            hHash,
            vHash,
            overexposedRatio,
            contrast,
            saturation,
            centerBrightness,
            histogram,
            structure);
    }

    private static double[,] BlockAverage(double[,] gray, int rows, int cols)
    {
        var grid = new double[rows, cols];
        for (int by = 0; by < rows; by++)
        {
            int y0 = (by * 64) / rows;
            int y1 = Math.Max(y0 + 1, ((by + 1) * 64) / rows);
            for (int bx = 0; bx < cols; bx++)
            {
                int x0 = (bx * 64) / cols;
                int x1 = Math.Max(x0 + 1, ((bx + 1) * 64) / cols);
                double blockSum = 0;
                int blockCount = 0;
                for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) { blockSum += gray[y, x]; blockCount++; }
                grid[by, bx] = blockSum / Math.Max(1, blockCount);
            }
        }
        return grid;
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

    public static double ColorSimilarity(ScreenshotQuality left, ScreenshotQuality right)
    {
        if (left.ColorHistogram is not { Length: HistogramBins } a || right.ColorHistogram is not { Length: HistogramBins } b)
            return 1d - (HashDistance(left.PerceptualHash, right.PerceptualHash) / 64d);
        double sim = 0;
        for (int i = 0; i < HistogramBins; i++) sim += Math.Sqrt(Math.Max(0, a[i] * b[i]));
        return Math.Clamp(sim, 0, 1);
    }

    public static double StructureSimilarity(ScreenshotQuality left, ScreenshotQuality right)
    {
        if (left.StructureVector is not { } a || right.StructureVector is not { } b || a.Length == 0 || a.Length != b.Length)
            return 1d - (HashDistance(left.PerceptualHash, right.PerceptualHash) / 64d);
        double dot = 0;
        for (int i = 0; i < a.Length; i++) dot += a[i] * b[i];
        return Math.Clamp(dot, 0, 1);
    }

    public static double VisualSimilarity(ScreenshotQuality left, ScreenshotQuality right)
    {
        double hSim = 1d - (HashDistance(left.PerceptualHash, right.PerceptualHash) / 64d);
        double vSim = (left.VerticalHash != 0 || right.VerticalHash != 0)
            ? 1d - (HashDistance(left.VerticalHash, right.VerticalHash) / 64d)
            : hSim;
        double dHashSim = (hSim + vSim) * 0.5;
        if (left.ColorHistogram is null || right.ColorHistogram is null || left.StructureVector is null || right.StructureVector is null)
            return dHashSim;
        return Math.Clamp((0.40 * dHashSim) + (0.35 * StructureSimilarity(left, right)) + (0.25 * ColorSimilarity(left, right)), 0, 1);
    }

    public static bool IsNearDuplicate(ScreenshotQuality left, ScreenshotQuality right)
    {
        int hDist = HashDistance(left.PerceptualHash, right.PerceptualHash);
        if (hDist <= 5) return true;
        if ((left.VerticalHash != 0 || right.VerticalHash != 0) && hDist <= 9 && HashDistance(left.VerticalHash, right.VerticalHash) <= 9)
            return true;
        if (left.ColorHistogram is null || right.ColorHistogram is null || left.StructureVector is null || right.StructureVector is null)
            return false;
        double sSim = StructureSimilarity(left, right);
        double cSim = ColorSimilarity(left, right);
        double visual = VisualSimilarity(left, right);
        return visual >= 0.90 || (visual >= 0.86 && sSim >= 0.82 && cSim >= 0.80);
    }
}
