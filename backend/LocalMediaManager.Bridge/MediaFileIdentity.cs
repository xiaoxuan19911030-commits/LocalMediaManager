using System.Buffers;
using System.Security.Cryptography;

namespace LocalMediaManager.Bridge;

/// <summary>Stable, lightweight identity for a media file. This deliberately samples content instead of hashing the whole file.</summary>
internal static class MediaFileIdentity
{
    public static async Task<string> ComputeStableFingerprintAsync(string path, long length, CancellationToken cancellationToken = default)
    {
        const int sampleSize = 256 * 1024;
        long[] offsets = length <= sampleSize
            ? [0]
            : [0, Math.Max(0, (length - sampleSize) / 2), Math.Max(0, length - sampleSize)];
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(length));
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, sampleSize,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(sampleSize);
        try
        {
            foreach (long offset in offsets.Distinct())
            {
                stream.Seek(offset, SeekOrigin.Begin);
                int read = 0;
                while (read < sampleSize)
                {
                    int count = await stream.ReadAsync(buffer.AsMemory(read, sampleSize - read), cancellationToken);
                    if (count == 0) break;
                    read += count;
                }
                hash.AppendData(BitConverter.GetBytes(offset));
                hash.AppendData(buffer, 0, read);
            }
            return "sample-v1:" + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
