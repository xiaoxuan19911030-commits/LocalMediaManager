using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class PlaybackSettingsServiceTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-playback-settings-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "product.db");
    private string LegacyDatabase => Path.Combine(root, "legacy.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0009_PlaybackSettings.sql" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task EmptyProductSettingFallsBackToLegacyPlayerPath()
    {
        string player = Path.Combine(root, "legacy-player.exe");
        await File.WriteAllBytesAsync(player, [1]);
        await using (var connection = new SqliteConnection($"Data Source={LegacyDatabase}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE app_configs(ConfigName TEXT, ConfigValue TEXT); INSERT INTO app_configs VALUES('WindowConfig.Settings',$json)";
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(new { VideoPlayerPath = player }));
            await command.ExecuteNonQueryAsync();
        }

        PlaybackSettingsDto result = await new PlaybackSettingsService(Database, LegacyDatabase).ReadAsync();

        Assert.False(result.UseSystemDefault);
        Assert.Equal(player, result.PlayerPath);
    }

    [Fact]
    public async Task SavedPlayerOverridesLegacyAndPersists()
    {
        string player = Path.Combine(root, "selected-player.exe");
        await File.WriteAllBytesAsync(player, [1]);
        var service = new PlaybackSettingsService(Database, LegacyDatabase);

        await service.SaveAsync(new(player, false, false, false, "fullscreen", 45, 7, false, 120, 80, 1000, 640));
        PlaybackSettingsDto result = await service.ReadAsync();

        Assert.False(result.UseSystemDefault);
        Assert.Equal(Path.GetFullPath(player), result.PlayerPath);
        Assert.False(result.RememberPosition);
        Assert.False(result.RememberSize);
        Assert.Equal("fullscreen", result.DefaultMode);
        Assert.Equal(45, result.SeekForwardSeconds);
        Assert.Equal(7, result.SeekBackwardSeconds);
        Assert.False(result.RememberProgress);
        Assert.Equal(120, result.WindowX);
        Assert.Equal(80, result.WindowY);
        Assert.Equal(1000, result.WindowWidth);
        Assert.Equal(640, result.WindowHeight);
    }

    [Fact]
    public async Task MissingNewSettingsUseDefaultsWithoutWritingThem()
    {
        PlaybackSettingsDto settings = await new PlaybackSettingsService(Database, LegacyDatabase).ReadAsync();
        Assert.True(settings.RememberPosition);
        Assert.True(settings.RememberSize);
        Assert.Equal("floating", settings.DefaultMode);
        Assert.Equal(30, settings.SeekForwardSeconds);
        Assert.Equal(5, settings.SeekBackwardSeconds);
        Assert.True(settings.RememberProgress);
        Assert.Equal(1, settings.PlaybackRate);
        Assert.False(settings.AutoPlayNext);
        Assert.True(settings.RememberVolume);
        Assert.False(settings.DefaultMuted);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AppSettings WHERE Key IN ('playback.rememberPosition','playback.rememberSize','playback.defaultMode','playback.seekForwardSeconds','playback.seekBackwardSeconds','playback.rememberProgress','playback.windowX','playback.windowY','playback.windowWidth','playback.windowHeight')";
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task AutoPlayNextPersistsEnabledValue()
    {
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES('playback.autoPlayNext','true','boolean',$at)";
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();

        var service = new PlaybackSettingsService(Database, LegacyDatabase);
        Assert.True((await service.ReadAsync()).AutoPlayNext);
        Assert.True((await service.SavePreferencesAsync(new("", true, AutoPlayNext: true))).AutoPlayNext);
        Assert.False((await service.SavePreferencesAsync(new("", true, AutoPlayNext: false))).AutoPlayNext);
    }

    [Fact]
    public async Task SavingWindowPreferencesDoesNotRewriteOrValidateDesktopPlayerPath()
    {
        var service = new PlaybackSettingsService(Database, LegacyDatabase);
        PlaybackSettingsDto settings = await service.SavePreferencesAsync(new("C:\\Player\\player.exe", false, true, true, "floating", 30, 5, true, 80, 40, 900, 560));
        PlaybackSettingsDto read = await service.ReadAsync();
        Assert.True(settings.UseSystemDefault);
        Assert.Equal("", read.PlayerPath);
        Assert.Equal(80, read.WindowX);
        Assert.Equal(900, read.WindowWidth);
    }

    [Fact]
    public async Task InvalidExecutablePathIsRejectedWithoutPersisting()
    {
        var service = new PlaybackSettingsService(Database, LegacyDatabase);

        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(new(Path.Combine(root, "missing.exe"), false)));

        Assert.True((await service.ReadAsync()).UseSystemDefault);
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, true); } catch (IOException) { }
        return Task.CompletedTask;
    }
}
