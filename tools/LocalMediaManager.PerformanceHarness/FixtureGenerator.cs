using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.PerformanceHarness;

public sealed class FixtureGenerator
{
    private static readonly byte[] OnePixelJpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////2wBDAf//////////////////////////////////////////////////////////////////////////////////////wAARCAABAAEDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAX/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIQAxAAAAH/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAEFAqf/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oACAEDAQE/AYf/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oACAECAQE/AYf/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAY/Aaf/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAE/IV//2gAMAwEAAgADAAAAEP/EABQRAQAAAAAAAAAAAAAAAAAAACD/2gAIAQMBAT8QH//EABQRAQAAAAAAAAAAAAAAAAAAACD/2gAIAQIBAT8QH//EABQQAQAAAAAAAAAAAAAAAAAAACD/2gAIAQEAAT8QH//Z");

    public async Task<FixtureManifest> GenerateAsync(HarnessPaths roots, string runId, int movieCount, int taskCount, int syncMovieCount, CancellationToken cancellationToken)
    {
        if (movieCount is not (10 or 33 or 100 or 200)) throw new ArgumentOutOfRangeException(nameof(movieCount), "Supported movie fixtures: 10, 33, 100, 200.");
        if (taskCount is not (100 or 500 or 1000 or 5000)) throw new ArgumentOutOfRangeException(nameof(taskCount), "Supported task fixtures: 100, 500, 1000, 5000.");
        if (syncMovieCount is not (10 or 100)) throw new ArgumentOutOfRangeException(nameof(syncMovieCount), "Supported sync fixtures: 10, 100.");

        string work = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(roots.WorkRoot, runId), "fixture work directory");
        string database = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "fixture.db"), "databasePath");
        string media = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "media"), "mediaPath");
        string images = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "images"), "imagePath");
        string cache = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "cache"), "cachePath");
        HarnessSafety.ValidateFixturePaths(roots, database, media, images, cache);
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(media);
        Directory.CreateDirectory(images);
        Directory.CreateDirectory(cache);

        IReadOnlyList<ImageFixture> imageFixtures = await GenerateImagesAsync(images, cancellationToken).ConfigureAwait(false);
        await CreateDatabaseAsync(database, movieCount, taskCount, syncMovieCount, imageFixtures, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(work, "fixture-manifest.json"), System.Text.Json.JsonSerializer.Serialize(imageFixtures), cancellationToken).ConfigureAwait(false);
        return new(movieCount, taskCount, syncMovieCount, database, media, images, cache, imageFixtures);
    }

    private static async Task<IReadOnlyList<ImageFixture>> GenerateImagesAsync(string root, CancellationToken cancellationToken)
    {
        List<ImageFixture> result = [];
        foreach ((string name, string format, string sizeClass, int width, int height, int padding) in new[]
        {
            ("small.jpg", "JPEG", "small", 1, 1, 0),
            ("medium.jpg", "JPEG", "medium", 1, 1, 1024),
            ("large.jpg", "JPEG", "large", 1, 1, 8192),
            ("small.png", "PNG", "small", 64, 64, 0),
            ("medium.png", "PNG", "medium", 320, 180, 0),
            ("large.png", "PNG", "large", 1280, 720, 0),
            ("bad.jpg", "JPEG", "bad", 0, 0, 32)
        })
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Path.Combine(root, name);
            byte[] bytes = format == "PNG" ? CreatePng(width, height) : CreateJpeg(padding, name == "bad.jpg");
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
            result.Add(new(name, format, sizeClass, width, height, bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes)), name == "bad.jpg", false));
        }
        result.Add(new("missing.jpg", "JPEG", "missing", 0, 0, 0, string.Empty, false, true));
        return result;
    }

    public Task<IReadOnlyList<ImageFixture>> GenerateImagesOnlyAsync(string root, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        return GenerateImagesAsync(root, cancellationToken);
    }

    private static async Task CreateDatabaseAsync(string path, int movies, int tasks, int syncMovies, IReadOnlyList<ImageFixture> images, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (SqliteCommand schema = connection.CreateCommand())
        {
            schema.CommandText = """
                PRAGMA foreign_keys=ON;
                CREATE TABLE fixture_metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE movies (id TEXT PRIMARY KEY, title TEXT NOT NULL, image_name TEXT NULL, is_sync_fixture INTEGER NOT NULL);
                CREATE TABLE tasks (id TEXT PRIMARY KEY, movie_id TEXT NOT NULL, kind TEXT NOT NULL);
                CREATE TABLE media_files (id TEXT PRIMARY KEY, movie_id TEXT NOT NULL, path TEXT NOT NULL);
                """;
            await schema.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await using SqliteTransaction transaction = connection.BeginTransaction();
        for (int i = 1; i <= movies; i++)
        {
            await using SqliteCommand movie = connection.CreateCommand();
            movie.Transaction = transaction;
            movie.CommandText = "INSERT INTO movies(id,title,image_name,is_sync_fixture) VALUES($id,$title,$image,$sync)";
            movie.Parameters.AddWithValue("$id", MovieId(i));
            movie.Parameters.AddWithValue("$title", $"Synthetic Movie {i:0000}");
            movie.Parameters.AddWithValue("$image", images[(i - 1) % 6].Name);
            movie.Parameters.AddWithValue("$sync", i <= syncMovies ? 1 : 0);
            await movie.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        for (int i = 1; i <= tasks; i++)
        {
            await using SqliteCommand task = connection.CreateCommand();
            task.Transaction = transaction;
            task.CommandText = "INSERT INTO tasks(id,movie_id,kind) VALUES($id,$movie,$kind)";
            task.Parameters.AddWithValue("$id", $"HARNESS-TASK-{i:000000}");
            task.Parameters.AddWithValue("$movie", MovieId((i - 1) % movies + 1));
            task.Parameters.AddWithValue("$kind", "SyntheticMetadataSync");
            await task.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        for (int i = 1; i <= syncMovies; i++)
        {
            await using SqliteCommand file = connection.CreateCommand();
            file.Transaction = transaction;
            file.CommandText = "INSERT INTO media_files(id,movie_id,path) VALUES($id,$movie,$path)";
            file.Parameters.AddWithValue("$id", $"HARNESS-MEDIA-{i:000000}");
            file.Parameters.AddWithValue("$movie", MovieId(i));
            file.Parameters.AddWithValue("$path", $"synthetic://media/{i:0000}.mp4");
            await file.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await using (SqliteCommand meta = connection.CreateCommand())
        {
            meta.Transaction = transaction;
            meta.CommandText = "INSERT INTO fixture_metadata(key,value) VALUES('schemaVersion','harness-1'),('fixtureKind','synthetic-only')";
            await meta.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string MovieId(int number) => $"HARNESS-MOV-{number:000000}";

    private static byte[] CreateJpeg(int padding, bool corrupt)
    {
        if (corrupt) return Encoding.ASCII.GetBytes("synthetic-corrupt-jpeg");
        byte[] bytes = new byte[OnePixelJpeg.Length + padding];
        Buffer.BlockCopy(OnePixelJpeg, 0, bytes, 0, OnePixelJpeg.Length);
        for (int i = OnePixelJpeg.Length; i < bytes.Length; i++) bytes[i] = (byte)(i % 251);
        return bytes;
    }

    private static byte[] CreatePng(int width, int height)
    {
        using MemoryStream output = new();
        output.Write(Convert.FromHexString("89504E470D0A1A0A"));
        WritePngChunk(output, "IHDR", [.. BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(width)), .. BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(height)), 8, 2, 0, 0, 0]);
        byte[] raw = new byte[(width * 3 + 1) * height];
        for (int row = 0; row < height; row++)
        {
            raw[row * (width * 3 + 1)] = 0;
            for (int col = 0; col < width; col++)
            {
                int p = row * (width * 3 + 1) + 1 + col * 3;
                raw[p] = (byte)(col % 251);
                raw[p + 1] = (byte)(row % 251);
                raw[p + 2] = (byte)((row + col) % 251);
            }
        }
        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.NoCompression, leaveOpen: true)) zlib.Write(raw);
        WritePngChunk(output, "IDAT", compressed.ToArray());
        WritePngChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WritePngChunk(Stream output, string type, byte[] data)
    {
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(data.Length)));
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc32(typeBytes, data);
        output.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder((int)crc)));
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint crc = 0xffffffff;
        foreach (byte value in type.Concat(data))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xedb88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
