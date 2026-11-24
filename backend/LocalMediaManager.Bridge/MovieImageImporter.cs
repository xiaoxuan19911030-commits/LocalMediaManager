using System.Net.Http.Headers;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MovieImageImportResult(PreparedFiles PreparedFiles, int MovieImagesDownloaded,
    int ActorImagesDownloaded, IReadOnlyList<string> Warnings);
public sealed record ActorImageImportTarget(long ActorId, string Name, string ImageUrl, IReadOnlyList<string>? FallbackUrls = null);

public sealed class MovieImageImporter(
    string databasePath,
    string imageRoot,
    IHttpClientFactory clients)
{
    internal string ImageRoot => imageRoot;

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
                if (await ImportActorImageAsync(actor.ActorId, actor.Name, actor.ImageUrl, provider, timeoutSeconds, overwrite, cancellationToken, bearerToken, restrictedOrigin, cookie, network, actor.FallbackUrls))
                    actorImages++;
            } catch (Exception error) when (error is not OperationCanceledException) {
                warnings.Add($"ActorAvatar {actor.Name}: {ImageDownloadService.SafeFailureReason(error)}");
            }
        }
        return new(new([], null, []), 0, actorImages, warnings);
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
        string? cookie = null, ProviderNetworkSettingsDto? network = null, IReadOnlyList<string>? fallbackUrls = null)
    {
        if (await HasProtectedActorAvatarAsync(actorId, cancellationToken)) return false;
        if (!overwrite && await HasActiveActorImageAsync(actorId, cancellationToken)) return false;

        using HttpClient client = network is null || network.ProxyMode.Equals("System", StringComparison.OrdinalIgnoreCase)
            ? clients.CreateClient("MetadataImages")
            : ExternalImageHttpClient.CreateClient(network);
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 10, 180));
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LocalMediaManager", ProductVersion.Current));
        Uri? restrictedUri = Uri.TryCreate(restrictedOrigin, UriKind.Absolute, out Uri? parsedRestrictedUri) ? parsedRestrictedUri : null;
        bool isAmane = provider.Equals("Amane", StringComparison.OrdinalIgnoreCase);

        var sourceUrls = new List<string>();
        if (!string.IsNullOrWhiteSpace(imageUrl)) sourceUrls.Add(imageUrl.Trim());
        if (fallbackUrls is not null) {
            foreach (string extra in fallbackUrls)
                if (!string.IsNullOrWhiteSpace(extra) && !sourceUrls.Contains(extra.Trim(), StringComparer.OrdinalIgnoreCase))
                    sourceUrls.Add(extra.Trim());
        }
        if (sourceUrls.Count == 0) throw new InvalidDataException("演员头像地址为空。");

        string directory = Path.Combine(imageRoot, "Actresses");
        Directory.CreateDirectory(directory);
        Exception? lastError = null;
        foreach (string rawUrl in sourceUrls) {
            Uri? actorUri = Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? parsedActorUri) ? parsedActorUri : null;
            ImageDownloadOptions options = isAmane
                ? new(RestrictedHost: restrictedUri?.Host, BearerToken: restrictedUri is null ? null : bearerToken,
                    UseKnownSourceReferer: true, AmaneCacheBaseUrl: restrictedOrigin)
                : new(Cookie: restrictedUri is null ? null : cookie,
                    Referer: (restrictedUri ?? actorUri)?.GetLeftPart(UriPartial.Authority) + "/",
                    CookieRestrictedHost: restrictedUri?.Host);
            string[] candidates = isAmane
                ? ImageDownloadService.AmaneImageCandidates(new("ActorAvatar", rawUrl, "Amane"), options)
                : [rawUrl];

            foreach (string candidateUrl in candidates) {
                for (int attempt = 0; attempt < 2; attempt++) {
                    string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.part");
                    try {
                        using HttpResponseMessage response = await ImageDownloadService.SendWithRedirectsAsync(client, candidateUrl, options, cancellationToken);
                        response.EnsureSuccessStatusCode();
                        string? declaredType = response.Content.Headers.ContentType?.MediaType;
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
                        await RegisterActorImageAsync(actorId, path, ImageDownloadService.SourceUrlForStorage(rawUrl), provider, validation, overwrite, cancellationToken);
                        return true;
                    } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                        try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                        throw;
                    } catch (Exception error) {
                        try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                        lastError = error;
                        bool transient = error is TaskCanceledException || (error is HttpRequestException h && h.StatusCode is null);
                        if (transient && attempt == 0) {
                            await Task.Delay(250, cancellationToken);
                            continue;
                        }
                        break;
                    }
                }
            }
        }
        throw lastError ?? new HttpRequestException("演员头像下载失败。");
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

    private async Task<bool> HasProtectedActorAvatarAsync(long actorId, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        return await MovieManualEditLocks.HasProtectedActorAvatarAsync(connection, null, actorId, cancellationToken);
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
        ImageValidationResult validation, bool overwrite, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken);
        if (await MovieManualEditLocks.HasProtectedActorAvatarAsync(connection, null, actorId, cancellationToken))
            return;
        string at = DateTimeOffset.UtcNow.ToString("O");
        if (overwrite) {
            await using SqliteCommand demote = connection.CreateCommand();
            demote.CommandText = "UPDATE Images SET IsPrimary=0, UpdatedAt=$at WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar' AND IsLocked=0 AND COALESCE(Ownership,'')<>'User' AND lower(FilePath)<>lower($path)";
            demote.Parameters.AddWithValue("$actor", actorId);
            demote.Parameters.AddWithValue("$path", path);
            demote.Parameters.AddWithValue("$at", at);
            await demote.ExecuteNonQueryAsync(cancellationToken);
        }
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Images(MovieId,ActorId,ImageType,FilePath,SourceUrl,Width,Height,FileSize,FileHash,
                IsPrimary,SourceProvider,DownloadedAt,CreatedAt,UpdatedAt,Ownership,IsLocked,IsDerived,ContentType,ValidationStatus,ValidatedAt)
            SELECT NULL,$actor,'ActorAvatar',$path,$url,$width,$height,$size,$hash,
                CASE WHEN EXISTS(SELECT 1 FROM Images WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar' AND IsPrimary=1 AND (IsLocked=1 OR Ownership='User')) THEN 0 ELSE 1 END,
                $provider,$at,$at,$at,
                'Provider',0,0,$content,'Valid',$at
            WHERE NOT EXISTS (
                SELECT 1 FROM Images
                 WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar'
                   AND lower(FilePath)=lower($path));
            UPDATE Images
               SET SourceUrl=$url,Width=$width,Height=$height,FileSize=$size,FileHash=$hash,
                   IsPrimary=CASE WHEN EXISTS(SELECT 1 FROM Images WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar' AND IsPrimary=1 AND (IsLocked=1 OR Ownership='User')) THEN 0 ELSE 1 END,
                   SourceProvider=$provider,DownloadedAt=$at,UpdatedAt=$at,
                   ContentType=$content,ValidationStatus='Valid',ValidatedAt=$at
             WHERE MovieId IS NULL AND ActorId=$actor AND ImageType='ActorAvatar'
               AND IsLocked=0 AND COALESCE(Ownership,'')<>'User'
               AND lower(FilePath)=lower($path);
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

    private Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken cancellationToken) =>
        SqlitePriority.OpenAsync(databasePath, mode, cancellationToken);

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
