using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

/// <summary>Copies only LMM-managed resources when the MediaStorage root changes.</summary>
internal sealed class MediaStorageMigrationService
{
    private sealed record PathRow(string Table, string KeyColumn, string Column, long Id, string Path);

    public async Task MigrateAsync(SqliteConnection connection, SqliteTransaction transaction, string oldRoot, string newRoot, CancellationToken token)
    {
        oldRoot = NormalizeRoot(oldRoot);
        newRoot = NormalizeRoot(newRoot);
        if (string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase)) return;
        List<PathRow> rows = await ReadRowsAsync(connection, transaction, oldRoot, token);
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (PathRow row in rows)
                await CopyVerifiedAsync(row.Path, Destination(oldRoot, newRoot, row.Path), created, token);
            foreach (PathRow row in rows)
                await UpdateAsync(connection, transaction, row, Destination(oldRoot, newRoot, row.Path), token);
        }
        catch
        {
            foreach (string path in created.OrderByDescending(value => value.Length))
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
            throw;
        }
    }

    private static async Task<List<PathRow>> ReadRowsAsync(SqliteConnection connection, SqliteTransaction transaction, string root, CancellationToken token)
    {
        var rows = new List<PathRow>();
        await ReadTableAsync("Movies", "Id", "NfoPath");
        await ReadTableAsync("Images", "Id", "FilePath");
        await ReadTableAsync("NfoDocuments", "Id", "FilePath");
        await ReadTableAsync("ImageCacheEntries", "Id", "CachePath");
        await ReadTableAsync("ImageCacheEntries", "Id", "SourceImagePath");
        await ReadTableAsync("GeneratedCoverInfo", "MovieId", "GeneratedCoverPath");
        return rows;

        async Task ReadTableAsync(string table, string keyColumn, string column)
        {
            if (!await TableExistsAsync(table)) return;
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {keyColumn}, {column} FROM {table} WHERE trim(COALESCE({column},''))<>''";
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                if (reader.IsDBNull(1)) continue;
                string path = reader.GetString(1);
                if (IsUnderRoot(path, root)) rows.Add(new(table, keyColumn, column, reader.GetInt64(0), path));
            }
        }

        async Task<bool> TableExistsAsync(string table)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
            command.Parameters.AddWithValue("$name", table);
            return Convert.ToInt64(await command.ExecuteScalarAsync(token) ?? 0) > 0;
        }
    }

    private static async Task UpdateAsync(SqliteConnection connection, SqliteTransaction transaction, PathRow row, string destination, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"UPDATE {row.Table} SET {row.Column}=$path WHERE {row.KeyColumn}=$id AND {row.Column}=$old";
        command.Parameters.AddWithValue("$path", destination);
        command.Parameters.AddWithValue("$old", row.Path);
        command.Parameters.AddWithValue("$id", row.Id);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task CopyVerifiedAsync(string source, string destination, ISet<string> created, CancellationToken token)
    {
        if (!File.Exists(source)) throw new FileNotFoundException($"媒体资源迁移源文件不存在：{source}", source);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination))
        {
            if (!FilesEqual(source, destination)) throw new IOException($"媒体资源迁移目标已存在且内容不同：{destination}");
            return;
        }
        await using (FileStream input = File.OpenRead(source))
        await using (FileStream output = File.Create(destination))
            await input.CopyToAsync(output, token);
        if (!FilesEqual(source, destination)) throw new IOException($"媒体资源迁移校验失败：{source}");
        created.Add(destination);
    }

    private static bool FilesEqual(string left, string right)
    {
        FileInfo leftInfo = new(left);
        FileInfo rightInfo = new(right);
        if (leftInfo.Length != rightInfo.Length) return false;
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(File.ReadAllBytes(left)), SHA256.HashData(File.ReadAllBytes(right)));
    }

    private static string Destination(string oldRoot, string newRoot, string path) => Path.Combine(newRoot, Path.GetRelativePath(oldRoot, Path.GetFullPath(path)));

    private static bool IsUnderRoot(string path, string root)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string NormalizeRoot(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
