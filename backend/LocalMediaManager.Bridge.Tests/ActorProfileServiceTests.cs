using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ActorProfileServiceTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-actor-profile-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0014_ActorProfileFields.sql", "0043_ActorProfileExtendedFields.sql" }) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,Alias,BirthDate,Description,LegacySource,CreatedAt,UpdatedAt) VALUES(7,'Test Actor','TEST ACTOR','Existing','1990-01-01',NULL,'Test',$at,$at)", ("$at", DateTimeOffset.UtcNow.ToString("O")));
    }

    [Fact]
    public async Task MigrationAddsNullableFieldsWithoutRebuildingOrChangingActorIds()
    {
        await using var connection = await Open();
        Assert.Equal(7, await Scalar(connection, "SELECT Id FROM Actors"));
        Assert.Equal(5, await Scalar(connection, "SELECT COUNT(*) FROM pragma_table_info('Actors') WHERE name IN ('HeightCm','Cup','BirthPlace','ActivityPeriod','ProfileFieldSourcesJson')"));
        Assert.Equal(0, await Scalar(connection, "SELECT COUNT(*) FROM Actors WHERE Id=0"));
        Assert.Equal("{}", await Text(connection, "SELECT ProfileFieldSourcesJson FROM Actors WHERE Id=7"));
    }

    [Fact]
    public async Task MergeFillsEmptyFieldsPreservesExistingAndTracksConflicts()
    {
        var candidate = new ActorProfileCandidate("Minnano", "Test Actor", "https://example.test/actor", 0.98,
            new("1991-02-03", 165, "C", null, null, null, ["Existing", "別名"]));
        ActorProfileMergeResult result = await new ActorProfileService(Database).MergeAsync(7, candidate, CancellationToken.None);
        await using var connection = await Open();
        Assert.Equal("1990-01-01", await Text(connection, "SELECT BirthDate FROM Actors WHERE Id=7"));
        Assert.Equal(165, await Scalar(connection, "SELECT HeightCm FROM Actors WHERE Id=7"));
        Assert.Equal("C", await Text(connection, "SELECT Cup FROM Actors WHERE Id=7"));
        Assert.Contains("BirthDate:Minna" + "no", result.Conflicts);
        Assert.Equal("Existing, 別名", await Text(connection, "SELECT Alias FROM Actors WHERE Id=7"));
        using JsonDocument sources = JsonDocument.Parse(result.SourcesJson);
        Assert.Equal("Minnano", sources.RootElement.GetProperty("HeightCm").GetProperty("source").GetString());
    }

    [Fact]
    public async Task UserEditedFieldAndActorZeroAreProtected()
    {
        await using (var connection = await Open()) {
            string sources = ActorProfileService.MarkUserEdited("{}", ["HeightCm"], DateTimeOffset.UtcNow.ToString("O"));
            await Execute(connection, "UPDATE Actors SET HeightCm=170,ProfileFieldSourcesJson=$sources WHERE Id=7", ("$sources", sources));
        }
        ActorProfileMergeResult result = await new ActorProfileService(Database).MergeAsync(7,
            new("Minnano", "Test Actor", "https://example.test", 0.99, new(HeightCm: 160)), CancellationToken.None);
        Assert.Contains("HeightCm:userEdited", result.Conflicts);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new ActorProfileService(Database).MergeAsync(0,
            new("Minnano", "Test Actor", "https://example.test", 0.99, new(HeightCm: 160)), CancellationToken.None));
    }

    [Fact]
    public async Task MergeFillsUnknownGenderAndPreservesUserEditedGenderAndAliases()
    {
        ActorProfileService service = new(Database);
        ActorProfileMergeResult filled = await service.MergeAsync(7,
            new("Amane", "Test Actor", "amane://actor", 0.97, new(Gender: 2, Aliases: ["別名"])), CancellationToken.None);
        Assert.Contains("Gender", filled.UpdatedFields);
        await using (var connection = await Open()) {
            string sources = ActorProfileService.MarkUserEdited(await Text(connection, "SELECT ProfileFieldSourcesJson FROM Actors WHERE Id=7"),
                ["Gender", "Alias"], DateTimeOffset.UtcNow.ToString("O"));
            await Execute(connection, "UPDATE Actors SET Alias='手动别名',ProfileFieldSourcesJson=$sources WHERE Id=7", ("$sources", sources));
        }
        ActorProfileMergeResult protectedResult = await service.MergeAsync(7,
            new("Amane", "Test Actor", "amane://actor", 0.97, new(Gender: 1, Aliases: ["AmaneAlias"])), CancellationToken.None);
        Assert.Contains("Gender:userEdited", protectedResult.Conflicts);
        Assert.Contains("Alias:userEdited", protectedResult.Conflicts);
        await using var verify = await Open();
        Assert.Equal(2, await Scalar(verify, "SELECT Gender FROM Actors WHERE Id=7"));
        Assert.Equal("手动别名", await Text(verify, "SELECT Alias FROM Actors WHERE Id=7"));
    }

    [Fact]
    public async Task ActorProfileCompletionCanSelectAllMissingActorsBeyondDefaultBatch()
    {
        await using (var connection = await Open()) {
            for (int id = 8; id <= 37; id++)
                await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES($id,$name,$name,'Test',$at,$at)",
                    ("$id", id), ("$name", $"Actor {id:D2}"), ("$at", DateTimeOffset.UtcNow.ToString("O")));
        }
        var service = new ActorProfileProviderService(Database, null!, null!, null!, new ActorProfileService(Database));

        ActorProfileCompleteResult batch = await service.CompleteMissingAsync(new(), CancellationToken.None);
        ActorProfileCompleteResult all = await service.CompleteMissingAsync(new(AllActors: true), CancellationToken.None);

        Assert.Equal(24, batch.Checked);
        Assert.Equal(31, all.Checked);
    }

    [Fact]
    public async Task MergeNormalizesAndPersistsExtendedProfileFields()
    {
        var candidate = new ActorProfileCandidate("Minnano", "Test Actor", "https://www.minnano-av.com/actress123.html", 0.98,
            new(Measurements: "Ｂ８５(F)／Ｗ５６／Ｈ８６", BloodType: "O型", DebutDate: "2021年6月10日", SourceUrl: "https://www.minnano-av.com/actress123.html"));

        ActorProfileMergeResult result = await new ActorProfileService(Database).MergeAsync(7, candidate, CancellationToken.None);

        Assert.Contains("Measurements", result.UpdatedFields);
        Assert.Contains("BloodType", result.UpdatedFields);
        Assert.Contains("DebutDate", result.UpdatedFields);
        Assert.Contains("SourceUrl", result.UpdatedFields);

        ActorDetailDto? loaded = await ProductReader.ReadActorAsync(Database, 7);
        Assert.NotNull(loaded);
        Assert.Equal("B85 / W56 / H86", loaded!.Measurements);
        Assert.Equal("O", loaded.BloodType);
        Assert.Equal("2021-06-10", loaded.DebutDate);
        Assert.Equal("https://www.minnano-av.com/actress123.html", loaded.SourceUrl);

        // Non-HTTP source URLs like amane:// or javascript: are rejected cleanly.
        Assert.Null(ActorProfileService.NormalizeSourceUrl("amane://actor"));
        Assert.Null(ActorProfileService.NormalizeSourceUrl("javascript:alert(1)"));
    }

    [Fact]
    public async Task MergeAutoHealsStaleUserEditedLockOnEmptyFields()
    {
        await using (var connection = await Open()) {
            string lockedAll = ActorProfileService.MarkUserEdited("{}",
                ["Gender", "BirthDate", "Description", "HeightCm", "Cup", "Measurements", "BloodType", "DebutDate", "BirthPlace", "ActivityPeriod"],
                DateTimeOffset.UtcNow.ToString("O"));
            await Execute(connection,
                "INSERT INTO Actors(Id,Name,NormalizedName,Alias,Gender,BirthDate,Description,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(99,'Empty Locked','EMPTY LOCKED',NULL,NULL,NULL,NULL,'Test',$sources,$at,$at)",
                ("$sources", lockedAll), ("$at", DateTimeOffset.UtcNow.ToString("O")));
        }

        ActorProfileMergeResult result = await new ActorProfileService(Database).MergeAsync(99,
            new("Wikipedia JP", "Empty Locked", "https://ja.wikipedia.org/wiki/test", 0.97,
                new("1992-05-09", 160, "C", "日本・東京都", "2012-至今", "Bio text", ["OldName"], null, 2, null, "85-58-86", "A型", "2012年5月")),
            CancellationToken.None);

        Assert.Empty(result.Conflicts);
        Assert.Contains("Measurements", result.UpdatedFields);
        Assert.Contains("HeightCm", result.UpdatedFields);
        Assert.Contains("BirthDate", result.UpdatedFields);

        ActorDetailDto? actor = await ProductReader.ReadActorAsync(Database, 99);
        Assert.NotNull(actor);
        Assert.Equal("B85 / W58 / H86", actor!.Measurements);
        Assert.Equal("A", actor.BloodType);
        Assert.Equal("2012-05", actor.DebutDate);
        Assert.Equal(160, actor.HeightCm);
    }

    [Fact]
    public async Task ProductWriterUpdateActorSelectivelyLocksOnlyEditedNonEmptyFields()
    {
        await using (var connection = await Open()) {
            await Execute(connection,
                "INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(100,'Morisawa','MORISAWA','User',$at,$at)",
                ("$at", DateTimeOffset.UtcNow.ToString("O")));
        }

        var writer = new ProductWriter(Database);
        // Save with only Name changed: empty fields must NOT be locked!
        await writer.UpdateActorAsync(100, new ActorCommand("Morisawa Kana", Alias: "", Gender: null, BirthDate: "", Description: ""));

        ActorDetailDto afterNameOnly = (await ProductReader.ReadActorAsync(Database, 100))!;
        Assert.Empty(afterNameOnly.FieldSources ?? new Dictionary<string, ActorProfileFieldSource>());

        // Edit Measurements: only Measurements gets locked; clearing it unlocks it.
        await writer.UpdateActorAsync(100, new ActorCommand("Morisawa Kana", Alias: null, Gender: null, BirthDate: null, Description: null,
            Measurements: "85-58-86", BloodType: "A型", DebutDate: "2012-05"));
        ActorDetailDto afterMeas = (await ProductReader.ReadActorAsync(Database, 100))!;
        Assert.Equal("B85 / W58 / H86", afterMeas.Measurements);
        Assert.True(afterMeas.FieldSources!["Measurements"].UserEdited);
        Assert.True(afterMeas.FieldSources!["BloodType"].UserEdited);
        Assert.False(afterMeas.FieldSources!.ContainsKey("HeightCm"));

        // Clear Measurements & explicitly unlock BloodType:
        await writer.UpdateActorAsync(100, new ActorCommand("Morisawa Kana", Alias: null, Gender: null, BirthDate: null, Description: null,
            Measurements: "", UnlockedFields: ["BloodType"]));
        ActorDetailDto afterClearAndUnlock = (await ProductReader.ReadActorAsync(Database, 100))!;
        Assert.Null(afterClearAndUnlock.Measurements);
        Assert.False(afterClearAndUnlock.FieldSources!.ContainsKey("Measurements"));
        Assert.False(afterClearAndUnlock.FieldSources!.ContainsKey("BloodType"));
    }

    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); return Task.CompletedTask; }
    private async Task<SqliteConnection> Open() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static async Task Execute(SqliteConnection connection, string sql, params (string, object)[] args) { await using var command=connection.CreateCommand();command.CommandText=sql;foreach(var (name,value) in args)command.Parameters.AddWithValue(name,value);await command.ExecuteNonQueryAsync(); }
    private static async Task<long> Scalar(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;return Convert.ToInt64(await command.ExecuteScalarAsync()); }
    private static async Task<string> Text(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;return Convert.ToString(await command.ExecuteScalarAsync())!; }
}
