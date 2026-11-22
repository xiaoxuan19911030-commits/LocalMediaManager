using System.Net.Http.Headers;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MovieImageImportResult(PreparedFiles PreparedFiles, int MovieImagesDownloaded,
    int ActorImagesDownloaded, IReadOnlyList<string> Warnings);
public sealed record ActorImageImportTarget(long ActorId, string Name, string ImageUrl);

public sealed class MovieImageImporter(
    string databasePath,
    string imageRoot,
    MediaStoragePathResolver pathResolver,
    ImageDownloadService downloader,
    IHttpClientFactory clients)
{
    public async Task<MovieImageImportResult> PrepareAsync(SyncMovie movie, MovieMetadata metadata,
        int timeoutSeconds, bool overwrite, CancellationToken cancellationToken, ProviderNetworkSettingsDto? network = null)
    {
        var savedImages = new List<SavedImage>();
        var createdPaths = new List<string>();
        var warnings = new List<string>();
        IReadOnlyList<MetadataImage> images = MovieImages(metadata);
        if (images.Count > 0) {
            try {
                IReadOnlyList<SavedImage> saved = await downloader.DownloadAsync(pathResolver,
                    new(movie.Id, movie.Code, movie.Title), images, timeoutSeconds, overwrite, cancellationToken,
                    network: network);
                savedImages.AddRange(saved);
                createdPaths.AddRange(saved.Where(value => value.Created).Select(value => value.Path));
            } catch (Exception error) when (error is not OperationCanceledException) {
                warnings.Add($"MovieImages: {ImageDownloadService.SafeFailureReason(error)}");
            }
        }

        return new(new(savedImages, null, createdPaths), savedImages.Count(value => value.Created), 0, warnings);
    }

    public async Task<MovieImageImportResult> ImportActorImagesAsync(MovieMetadata metadata,
        int timeoutSeconds, bool overwrite, CancellationToken cancellationToken, ProviderNetworkSettingsDto? network = null)
    {
        return await ImportActorImagesAsync(metadata.ActorImages, metadata.Provider, timeoutSeconds, overwrite, cancellationToken, network: network);
    }

    public async Task<MovieImageImportResult> ImportActorImagesAsync(IReadOnlyList<ActorImageMetadata>? actors, string provider,
        int timeoutSeconds, bool overwrite, CancellationToken cancellationToken, string? bearerToken = null,
        string? restrictedOrigin = null, string? cookie = null, ProviderNetworkSettingsDto? network = null)
    {
        int actorImages = 0;
        var warnings = new List<string>();
        foreach (ActorImageMetadata actor in actors ?? []) {
            try {
                if (await ImportActorImageAsync(actor, provider, timeoutSeconds, overwrite, cancellationToken, bearerToken, restrictedOrigin, cookie, network))
                    actorImages++;
            } catch (Exception error) when (error is not OperationCanceledException) {
                warnings.Add($"ActorAvatar {actor.Name}: {ImageDownloadService.SafeFailureReason(error)}");
            }
        }
        return new(new([], null, []), 0, actorImages, warnings);
    }

    public async Task<MovieImageImportResult> ImportActorImagesAsync(IReadOnlyList<ActorImageImportTarget>? actors, string provider,
        int timeoutSeconds, bool overwrite, CancellationToken cancellationToken, string? bearerToken = null,
        string? restrictedOrigin = null, string? cookie = null, ProviderNetworkSettingsDto? network = null)
    {
        int actorImages = 0;
        var warnings = new List<string>();
        foreach (ActorImageImportTarget actor in actors ?? []) {
            try {
                if (actor.ActorId <= 0) throw new InvalidOperationException("演员 ID 无效，未写入头像。");
                if (await ImportActorImageAsync(actor.ActorId, actor.Name, actor.ImageUrl, provider, timeoutSeconds, overwrite, cancellationToken, bearerToken, restrictedOrigin, cookie, network))
                    actorImages++;
            } catch (Exception error) when (error is not OperationCanceledException) {
                warnings.Add($"ActorAvatar {actor.Name}: {ImageDownloadService.SafeFailureReason(error)}");
            }
        }
        return new(new([], null, []), 0, actorImages, warnings);
    }

    private static IReadOnlyList<MetadataImage> MovieImages(MovieMetadata metadata)
    {
        var result = new List<MetadataImage>();
        string? poster = First(metadata.Poster, metadata.Thumb);
        if (!string.IsNullOrWhiteSpace(poster)) result.Add(new("Poster", poster));
        if (!string.IsNullOrWhiteSpace(metadata.Fanart)) result.Add(new("Fanart", metadata.Fanart));
        foreach (string image in metadata.ExtraFanart)
            if (!string.IsNullOrWhiteSpace(image))
                result.Add(new("Preview", image));
        return result;
    }

    private async Task<bool> ImportActorImageAsync(ActorImageMetadata actor, string provider, int timeoutSeconds,
        bool overwrite, CancellationToken cancellationToken, string? bearerToken = null, string? restrictedOrigin = null,
        string? cookie = null, ProviderNetworkSettingsDto? network = null)
    {
        long actorId = await FindActorIdAsync(actor.Name, cancellationToken);
        if (actorId <= 0) throw new InvalidOperationException($"演员头像未匹配到数据库演员：{actor.Name}");
        return await ImportActorImageAsync(actorId, actor.Name, actor.ImageUrl, provider, timeoutSeconds, overwrite, cancellationToken, bearerToken, restrictedOrigin, cookie, network);
    }

    private async Task<bool> ImportActorImageAsync(long actorId, string actorName, string imageUrl, string provider, int timeoutSeconds,
        bool overwrite, CancellationToken cancellationToken, string? bearerToken = null, string? restrictedOrigin = null,
        string? cookie = null, ProviderNetworkSettingsDto? network = null)
    {
        if (!overwrite && await HasActiveActorImageAsync(actorId, cancellationToken)) return false;

        using HttpClient client = network is null || network.ProxyMode.Equals("System", StringComparison.OrdinalIgnoreCase)
            ? clients.CreateClient("MetadataImages")
            : ExternalImageHttpClient.CreateClient(network);
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 10, 180));
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LocalMediaManager", ProductVersion.Current));
        Uri? actorUri = Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? parsedActorUri) ? parsedActorUri : null;
        Uri? restrictedUri = Uri.TryCreate(restrictedOrigin, UriKind.Absolute, out Uri? parsedRestrictedUri) ? parsedRestrictedUri : null;
        ImageDownloadOptions options = provider.Equals("Amane", StringComparison.OrdinalIgnoreCase)
            ? new(RestrictedHost: restrictedUri?.Host, BearerToken: restrictedUri is null ? null : bearerToken,
                UseKnownSourceReferer: true)
            : new(Cookie: restrictedUri is null ? null : cookie,
                Referer: (restrictedUri ?? actorUri)?.GetLeftPart(UriPartial.Authority) + "/",
                CookieRestrictedHost: restrictedUri?.Host);
        using HttpResponseMessage response = await ImageDownloadService.SendWithRedirectsAsync(client, imageUrl, options, cancellationToken);
        response.EnsureSuccessStatusCode();
        string? declaredType = response.Content.Headers.ContentType?.MediaType;

        string directory = Path.Combine(imageRoot, "Actresses");
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.part");
        try {
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (FileStream target = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(target, cancellationToken);
            ImageValidationResult validation = await ImageFileValidator.ValidateAsync(temporary, declaredType, cancellationToken);
            if (!validation.Valid) throw new InvalidDataException(validation.Error ?? "Actor image validation failed.");
            string path = Path.Combine(directory, $"{actorId}_{SafeFileName(actorName)}{Extension(validation.ContentType)}");
            using var deletePermit = await MediaMutationGuard.EnterAsync(databasePath, null, [path], cancellationToken);
            if (File.Exists(path) && overwrite) File.Delete(path);
            if (!File.Exists(path)) File.Move(temporary, path, false);
            else File.Delete(temporary);
            await RegisterActorImageAsync(actorId, path, ImageDownloadService.SourceUrlForStorage(imageUrl), provider, validation, cancellationToken);
            return true;
        } catch {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            throw;
        }
    }

    private async Task<long> FindActorIdAsync(string name, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        string wanted = Normalize(name);
        // Fast indexed path: exact NormalizedName lookup before falling back to alias scan.
        await using (SqliteCommand fast = connection.CreateCommand()) {
            fast.CommandText = "SELECT Id FROM Actors WHERE Id>0 AND NormalizedName=$wanted LIMIT 2";
            fast.Parameters.AddWithValue("$wanted", wanted);
            var fastIds = new List<long>(2);
            await using SqliteDataReader fastReader = await fast.ExecuteReaderAsync(cancellationToken);
            while (await fastReader.ReadAsync(cancellationToken)) fastIds.Add(fastReader.GetInt64(0));
            if (fastIds.Count == 1) return fastIds[0];
            if (fastIds.Count > 1) throw new InvalidOperationException("规范化姓名对应多个演员，未写入头像。");
        }
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Id,Name,Alias FROM Actors WHERE Id>0 AND trim(COALESCE(Alias,''))<>''";
        var ids = new List<long>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) {
            string actorName = reader.GetString(1);
            string alias = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            IEnumerable<string> candidates = new[] { actorName }
                .Concat(alias.Split([',', '，', '/', '／', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            if (candidates.Any(value => Normalize(value) == wanted)) ids.Add(reader.GetInt64(0));
            if (ids.Count > 1) break;
        }
        if (ids.Count > 1) throw new InvalidOperationException("规范化姓名对应多个演员，未写入头像。");
        return ids.Count == 1 ? ids[0] : 0;
    }

    private async Task<bool> HasActiveActorImageAsync(long actorId, CancellationToken cancellationToken)
    {
        var candidates = new List<(string Path, string? ValidationStatus, long FileSize)>();
        await using (SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken)) {
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT FilePath,COALESCE(ValidationStatus,''),COALESCE(FileSize,0) FROM Images WHERE ActorId=$actor AND ImageType='ActorAvatar' AND trim(COALESCE(FilePath,''))<>'' ORDER BY IsPrimary DESC,Id";
            command.Parameters.AddWithValue("$actor", actorId);
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                candidates.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }
        foreach ((string path, string? validationStatus, long fileSize) in candidates) {
            string? resolvedPath = MediaStoragePathCompatibility.ResolveExistingPath(path, imageRoot);
            if (resolvedPath is null) continue;
            // Fast path: avoid re-decoding and re-hashing already-validated actor avatars on every movie.
            if (string.Equals(validationStatus, "Valid", StringComparison.OrdinalIgnoreCase) && fileSize > 0) {
                try {
                    var info = new FileInfo(resolvedPath);
                    if (info.Exists && info.Length == fileSize) return true;
                } catch { }
            }
            ImageValidationResult validation = await ImageFileValidator.ValidateAsync(resolvedPath, null, cancellationToken);
            if (validation.Valid) return true;
        }
        return false;
    }

    private async Task RegisterActorImageAsync(long actorId, string path, string sourceUrl, string provider,
        ImageValidationResult validation, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Images(MovieId,ActorId,ImageType,FilePath,SourceUrl,Width,Height,FileSize,FileHash,
                IsPrimary,SourceProvider,DownloadedAt,CreatedAt,UpdatedAt,Ownership,IsLocked,IsDerived,ContentType,ValidationStatus,ValidatedAt)
            SELECT NULL,$actor,'ActorAvatar',$path,$url,$width,$height,$size,$hash,1,$provider,$at,$at,$at,
                'Provider',0,0,$content,'Valid',$at
            WHERE NOT EXISTS (
                SELECT 1 FROM Images
                 WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar'
                   AND lower(FilePath)=lower($path))
            """;
        command.Parameters.AddWithValue("$actor", actorId);
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$url", sourceUrl);
        command.Parameters.AddWithValue("$width", validation.Width);
        command.Parameters.AddWithValue("$height", validation.Height);
        command.Parameters.AddWithValue("$size", validation.FileSize);
        command.Parameters.AddWithValue("$hash", validation.Sha256 ?? "");
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$at", at);
        command.Parameters.AddWithValue("$content", validation.ContentType ?? "application/octet-stream");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = mode, Cache = SqliteCacheMode.Private }.ToString());
        await connection.OpenAsync(cancellationToken);
        await SqlitePriority.ConfigureConnectionAsync(connection, mode, cancellationToken);
        return connection;
    }

    private static string? First(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    private static string Normalize(string value) => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    private static string SafeFileName(string value)
    {
        string clean = string.Concat((value ?? "").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "actor" : clean;
    }
    private static string Extension(string? contentType) => contentType switch {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => ".jpg",
    };
}
