using System.Text;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class UncodedRenameEngineTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-uncoded-rename-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private FileOrganizerService organizer = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        organizer = new FileOrganizerService(Database, new TaskLogService(Database));
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void CleanerHandlesUserRealWorldPatternsAndProtectsWesternTitles()
    {
        var context = new UncodedCleanContext {
            Settings = RenameSettingsDto.Default with {
                InformationSeparator = "+",
                ListSeparator = "+",
                CleanNoiseWords = true,
                StripMeaninglessSymbols = true,
                EnableGibberishNumbering = true,
                GibberishPrefix = "短视频",
                GibberishDigits = 4,
                MaxTitleWidth = 40,
                CustomAliasRules = [new("太子极品探花", "太子探花")]
            },
            CustomActors = [
                new CustomActorMatchInfo(10, "玩偶姐姐", ["HongKongDoll", "Hong Kong Doll"], true)
            ]
        };

        // 【是小桃呢】 -> Is extracted as protagonist prefix; emojis and brackets cleaned (not in CustomActors -> DetectedActorId is null)
        UncodedCleanResult xiaoTao = UncodedTitleCleaner.Clean("【是小桃呢】推特顶级美鲍魅魔 2✨", ".mp4", context);
        Assert.StartsWith("是小桃呢-", xiaoTao.CleanStem);
        Assert.Null(xiaoTao.DetectedActorId);
        Assert.Null(xiaoTao.DetectedActorName);
        Assert.Contains("提取主角(是小桃呢)", xiaoTao.Reason);

        // Historical broken tag-only filename triggers manual attention
        UncodedCleanResult broken = UncodedTitleCleaner.Clean("+五星+短片", ".mp4", context);
        Assert.True(broken.NeedsManualAttention);

        // Matched custom actor alias HongKongDoll -> unified protagonist prefix 玩偶姐姐
        UncodedCleanResult doll = UncodedTitleCleaner.Clean("HongKongDoll 甜美游戏陪玩2", ".mp4", context);
        Assert.Equal("玩偶姐姐-甜美游戏陪玩2", doll.CleanStem);
        Assert.Equal(10, doll.DetectedActorId);
        Assert.Equal("玩偶姐姐", doll.DetectedActorName);

        // Non-protagonist bracket [妻子] should not become actor; meaningless exclamation stripped
        UncodedCleanResult coworker = UncodedTitleCleaner.Clean("淫荡的同事妻子！淫荡骚货私处诱惑！！", ".ts", context);
        Assert.Null(coworker.DetectedActorName);
        Assert.DoesNotContain("！", coworker.CleanStem);
        Assert.False(coworker.NeedsManualAttention);

        // Western dotted filename stays readable with dots intact
        UncodedCleanResult western = UncodedTitleCleaner.Clean("blacked.15.06.05.skye.west.1080p", ".mp4", context);
        Assert.Contains("blacked.15.06.05.skye.west", western.CleanStem, StringComparison.OrdinalIgnoreCase);
        Assert.False(western.IsGibberish);

        // Pure gibberish auto-numbers with 4 digits: 短视频0001
        UncodedCleanResult gib1 = UncodedTitleCleaner.Clean("704309d38a9d22246a0187b9f53d5f78_raw", ".mp4", context);
        UncodedCleanResult gib2 = UncodedTitleCleaner.Clean("video_2026-07-18_21-04-55", ".mp4", context);
        Assert.True(gib1.IsGibberish);
        Assert.True(gib2.IsGibberish);
        Assert.Equal("短视频0001", gib1.CleanStem);
        Assert.Equal("短视频0002", gib2.CleanStem);
    }

    [Fact]
    public void ClampUtf8BytesLimitsTotalByteLengthWithoutSplittingUtf8Characters()
    {
        string longCjk = new('测', 100); // 300 bytes in UTF-8
        string clamped = UncodedTitleCleaner.ClampUtf8Bytes(longCjk, "+五星.mp4", maxTotalBytes: 240);
        int totalBytes = Encoding.UTF8.GetByteCount(clamped);
        Assert.EndsWith("+五星.mp4", clamped);
        Assert.True(totalBytes <= 240, $"Expected <= 240 bytes but got {totalBytes}");
        Assert.DoesNotContain('\uFFFD', clamped);
    }

    [Fact]
    public async Task DryRunSplitsCodedAndUncodedRulesSupportsPlusSeparatorAndSkipUncoded()
    {
        string libRoot = Path.Combine(root, "media");
        string codedFile = Path.Combine(libRoot, "sone454.mp4");
        string uncodedDir = Path.Combine(libRoot, "跳跳羊");
        string uncodedFile = Path.Combine(uncodedDir, "长腿嫩妻！【精品推荐】.mp4");
        string gibDir = Path.Combine(libRoot, "短视频");
        string gibFile = Path.Combine(gibDir, "20260718_210455_ab12cd34.mp4");
        Directory.CreateDirectory(libRoot);
        Directory.CreateDirectory(uncodedDir);
        Directory.CreateDirectory(gibDir);
        await File.WriteAllBytesAsync(codedFile, [1, 2, 3]);
        await File.WriteAllBytesAsync(uncodedFile, [4, 5, 6]);
        await File.WriteAllBytesAsync(gibFile, [7, 8, 9]);

        var settingsService = new RenameSettingsService(Database);
        await settingsService.SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Label}",
            SkipUncodedMovies = false,
            CleanNoiseWords = true,
            StripMeaninglessSymbols = true,
            EnableGibberishNumbering = true,
            GibberishPrefix = "短视频",
            GibberishDigits = 4,
            PrependFolderForFolderLibrary = true,
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'混合库',1,0,$at,$at,'Local',1)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-454','Coded Title','2026-07-01',0,1,'scraped','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','长腿嫩妻！【精品推荐】','',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'','20260718_210455_ab12cd34','',0,0,'pending','Test',$at,$at)",
                ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'sone454.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", codedFile), ("$n", codedFile.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'长腿嫩妻！【精品推荐】.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", uncodedFile), ("$n", uncodedFile.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(3,3,1,$p,$n,'20260718_210455_ab12cd34.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", gibFile), ("$n", gibFile.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn, "INSERT INTO Actors(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(10,'三上悠亚','三上悠亚','Scraper',NULL,$at,$at)", ("$at", at));
            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,10,'Actress',0)");
            await ExecuteAsync(conn,
                "INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(21,'短片','短片','User',(SELECT Id FROM TagCategories WHERE Name='其他'),$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name='五星' LIMIT 1",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(2,21,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 3, Id, $at FROM Tags WHERE Name='五星' LIMIT 1",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2, 3], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Label}", UseRenameSettings: true, SkipUncodedMovies: false));

        Assert.Equal(3, preview.ValidItems);
        Assert.Equal(0, preview.ConflictItems);

        OrganizerItem codedItem = Assert.Single(preview.Items, i => i.MovieId == 1);
        OrganizerItem uncodedItem = Assert.Single(preview.Items, i => i.MovieId == 2);
        OrganizerItem gibItem = Assert.Single(preview.Items, i => i.MovieId == 3);

        Assert.Equal("Coded", codedItem.RuleKind);
        Assert.Equal("SONE-454+五星+三上悠亚.mp4", Path.GetFileName(codedItem.DestinationPath));

        Assert.Equal("Uncoded", uncodedItem.RuleKind);
        Assert.Equal("跳跳羊-长腿嫩妻+短片.mp4", Path.GetFileName(uncodedItem.DestinationPath));
        Assert.Equal("跳跳羊-长腿嫩妻", uncodedItem.SuggestedCleanTitle);

        Assert.Equal("Uncoded", gibItem.RuleKind);
        Assert.Equal("短视频0001+五星.mp4", Path.GetFileName(gibItem.DestinationPath));
        Assert.Contains("4位自动编号", gibItem.Reason);
        Assert.False(gibItem.NeedsManualAttention);

        // Verify SkipUncodedMovies skips movies 2 and 3 while keeping movie 1 valid
        OrganizerPreview skipped = await organizer.DryRunAsync(new([1, 2, 3], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Label}", UseRenameSettings: true, SkipUncodedMovies: true));
        Assert.Equal(1, skipped.ValidItems);
        Assert.All(skipped.Items.Where(i => i.MovieId != 1), i => Assert.Equal("跳过（已设置跳过无番号影片）", i.Conflict));
    }

    [Fact]
    public async Task ExecuteWithCustomFileNameSyncsCleanTitleLinksDetectedActorAndLearnsRules()
    {
        string libRoot = Path.Combine(root, "media");
        string file1 = Path.Combine(libRoot, "play.mp4");
        string file2 = Path.Combine(libRoot, "other.mp4");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(file1, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(file2, [5, 6, 7, 8]);

        var catalog = new ActorCatalogService(Database);
        var (actorId, _, _, _) = await catalog.CreateCustomActorAsync(new("玩偶姐姐", "HongKongDoll"));

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'国产库',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','HongKongDoll 甜美陪玩','',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','另一部无番号','',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'play.mp4','.mp4',4,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file1), ("$n", file1.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'other.mp4','.mp4',4,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file2), ("$n", file2.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name='五星' LIMIT 1",
                ("$at", at));
        }

        // Batch collision check when two files receive identical custom target names
        OrganizerPreview collision = await organizer.DryRunAsync(new([1, 2], "{VID}", null,
            UncodedTemplate: "{Title}",
            UseRenameSettings: true,
            CustomFileNames: new Dictionary<long, string> {
                [1] = "同目标名称.mp4",
                [2] = "同目标名称.mp4"
            }));
        Assert.Equal(2, collision.ConflictItems);
        Assert.All(collision.Items, i => Assert.Contains("重复目标路径", i.Conflict));

        // Clean preview + custom override for movie 1
        OrganizerPreview preview = await organizer.DryRunAsync(new([1], "{VID}", null,
            InformationSeparator: "+", ListSeparator: "+", UncodedTemplate: "{Title}+{Label}",
            UseRenameSettings: true,
            CustomFileNames: new Dictionary<long, string> { [1] = "玩偶姐姐-甜美陪玩手工版+五星.mp4" }));
        Assert.Equal(1, preview.ValidItems);
        Assert.Equal("玩偶姐姐-甜美陪玩手工版+五星.mp4", Path.GetFileName(preview.Items[0].DestinationPath));
        Assert.Equal(actorId, preview.Items[0].DetectedActorId);

        OrganizerLaunchResult launch = await organizer.ExecuteConfirmedAsync(preview.TaskId, new OrganizerExecuteCommand(
            preview.ConfirmationToken,
            SyncCleanTitles: true,
            LinkDetectedActors: true,
            LearnRules: [new("noise", "甜美陪玩无用尾"), new("alias", "HongKongDoll", "玩偶姐姐")]));

        await organizer.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status != "Completed"; i++) {
            await Task.Delay(50);
            await using var conn = new SqliteConnection($"Data Source={Database};Mode=ReadOnly");
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Status FROM Tasks WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", launch.TaskId);
            status = Convert.ToString(await cmd.ExecuteScalarAsync());
        }
        await organizer.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        Assert.True(File.Exists(preview.Items[0].DestinationPath));

        await using (var verify = new SqliteConnection($"Data Source={Database};Mode=ReadOnly")) {
            await verify.OpenAsync();
            await using var t = verify.CreateCommand();
            t.CommandText = "SELECT Title FROM Movies WHERE Id=1";
            Assert.Equal("玩偶姐姐-甜美陪玩手工版", Convert.ToString(await t.ExecuteScalarAsync()));

            await using var ma = verify.CreateCommand();
            ma.CommandText = "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1 AND ActorId=$actor";
            ma.Parameters.AddWithValue("$actor", actorId);
            Assert.Equal(1L, Convert.ToInt64(await ma.ExecuteScalarAsync()));
        }

        RenameSettingsDto settingsAfter = await new RenameSettingsService(Database).ReadAsync();
        Assert.Contains("甜美陪玩无用尾", settingsAfter.CustomNoiseWords!);
        Assert.Contains(settingsAfter.CustomAliasRules!, a => a.From == "HongKongDoll" && a.To == "玩偶姐姐");
    }

    [Fact]
    public void FolderCreatorAndBracketExtractionHandleRealWorldNoiseAndPriority()
    {
        string libRoot = Path.Combine(root, "media");

        Assert.Equal("玩偶姐姐", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "国产网红", "玩偶姐姐", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("跳跳羊", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "跳跳羊", "v", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("冉冉学姐", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "冉冉学姐3", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("桶主任", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "桶主任的日常", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("桶主任", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "桶主任日常", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("萌白酱", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "福利姬 萌白酱", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("萌白酱", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "萌白酱复出", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("MickLiter", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "MickLiter 2", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("可可幂", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "可可幂全集", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("樱花妹", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "超可爱樱花妹", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("小雨", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "模特小雨", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("小陈头", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "小陈头星选", "01.mp4"), libRoot, "Folder"));
        Assert.Equal("91猫先生", UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, "91猫先生", "01.mp4"), libRoot, "Folder"));

        foreach (string noiseFolder in new[] { "日常视频", "V3", "CJP9.5", "后入极品细腰翘臀", "强身健体之民间武术B区", "世界优秀巨型建筑纪录片", "2024" }) {
            Assert.Null(UncodedTitleCleaner.ExtractFolderCreator(Path.Combine(libRoot, noiseFolder, "01.mp4"), libRoot, "Folder"));
        }

        Assert.Null(UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("【极品主播】神仙颜值人气小仙女"));
        Assert.Equal("白虎萝莉酱", UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("【极品名器】见识真正的极品名器美穴『白虎萝莉酱』内射蝴蝶逼")?.Candidate);
        Assert.Equal("露西宝宝", UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("【极品网红】抖音超火『露西宝宝』首次大尺度")?.Candidate);
        Assert.Equal("桥本香菜", UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("糖心Vlog【桥本香菜】被鸽的周年庆")?.Candidate);
        Assert.Null(UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("性爱大战 美腿身材 硬邦邦美女【水印】"));
        Assert.Equal("Diana Rider", UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("[Diana Rider] p站- 「求求你别说！」继兄答应了")?.Candidate);
        Assert.Null(UncodedTitleCleaner.ExtractBracketedProtagonistCandidate("【泄密】吉林少妇沈某家中"));
    }

    [Fact]
    public async Task ExecuteRespectsMovieManualEditsOnTitleAndActors()
    {
        string libRoot = Path.Combine(root, "media");
        string file1 = Path.Combine(libRoot, "play.mp4");
        string file2 = Path.Combine(libRoot, "play2.mp4");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(file1, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(file2, [5, 6, 7, 8]);
        var (actorId, _, _, _) = await new ActorCatalogService(Database).CreateCustomActorAsync(new("玩偶姐姐", "HongKongDoll"));
        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'国产库',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','用户人工标题','用户人工标题','',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','HongKongDoll 甜美陪玩 1080p','HongKongDoll 甜美陪玩 1080p','',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'play.mp4','.mp4',4,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file1), ("$n", file1.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'play2.mp4','.mp4',4,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file2), ("$n", file2.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Title',$at),(1,'Actors',$at)",
                ("$at", at));
        }

        var organizer = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}", null,
            InformationSeparator: "+", ListSeparator: "+", UncodedTemplate: "{Title}",
            UseRenameSettings: true,
            CustomFileNames: new Dictionary<long, string> { [1] = "HongKongDoll 甜美陪玩.mp4", [2] = "HongKongDoll 甜美陪玩2.mp4" }));
        Assert.Equal(2, preview.ValidItems);
        OrganizerItem lockedItem = preview.Items.Single(item => item.MovieId == 1);
        OrganizerItem unlockedItem = preview.Items.Single(item => item.MovieId == 2);
        Assert.Equal(actorId, lockedItem.DetectedActorId);
        Assert.Equal(actorId, unlockedItem.DetectedActorId);
        Assert.NotNull(unlockedItem.SuggestedCleanTitle);
        Assert.NotEqual("HongKongDoll 甜美陪玩 1080p", unlockedItem.SuggestedCleanTitle);

        OrganizerLaunchResult launch = await organizer.ExecuteConfirmedAsync(preview.TaskId, new OrganizerExecuteCommand(
            preview.ConfirmationToken,
            SyncCleanTitles: true,
            LinkDetectedActors: true));
        await organizer.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status != "Completed"; i++) {
            await Task.Delay(50);
            await using var conn = new SqliteConnection($"Data Source={Database};Mode=ReadOnly");
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Status FROM Tasks WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", launch.TaskId);
            status = Convert.ToString(await cmd.ExecuteScalarAsync());
        }
        await organizer.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        await using var verify = new SqliteConnection($"Data Source={Database};Mode=ReadOnly");
        await verify.OpenAsync();
        await using (var t = verify.CreateCommand()) {
            t.CommandText = "SELECT Title FROM Movies WHERE Id=1";
            Assert.Equal("用户人工标题", Convert.ToString(await t.ExecuteScalarAsync()));
        }
        await using (var ma = verify.CreateCommand()) {
            ma.CommandText = "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1 AND ActorId=$actor";
            ma.Parameters.AddWithValue("$actor", actorId);
            Assert.Equal(0L, Convert.ToInt64(await ma.ExecuteScalarAsync()));
        }
        await using (var unlockedTitle = verify.CreateCommand()) {
            unlockedTitle.CommandText = "SELECT Title FROM Movies WHERE Id=2";
            Assert.Equal(unlockedItem.SuggestedCleanTitle, Convert.ToString(await unlockedTitle.ExecuteScalarAsync()));
        }
        await using (var unlockedActor = verify.CreateCommand()) {
            unlockedActor.CommandText = "SELECT COUNT(*) FROM MovieActors WHERE MovieId=2 AND ActorId=$actor";
            unlockedActor.Parameters.AddWithValue("$actor", actorId);
            Assert.Equal(1L, Convert.ToInt64(await unlockedActor.ExecuteScalarAsync()));
        }
        await using (var lockedLocks = verify.CreateCommand()) {
            lockedLocks.CommandText = "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName IN ('Title','Actors')";
            Assert.Equal(2L, Convert.ToInt64(await lockedLocks.ExecuteScalarAsync()));
        }
        await using (var unlockedLocks = verify.CreateCommand()) {
            unlockedLocks.CommandText = "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=2 AND FieldName IN ('Title','Actors')";
            Assert.Equal(0L, Convert.ToInt64(await unlockedLocks.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public void ShortTwoCharCjkActorRequiresBoundariesAndMultiPartGibberishSharesSingleSequenceWithFolderAliasDedup()
    {
        Assert.False(UncodedTitleCleaner.MatchesActorToken("今天买小桃子汁真甜", "小桃"));
        Assert.True(UncodedTitleCleaner.MatchesActorToken("[小桃] 今天甜美陪玩", "小桃"));
        Assert.True(UncodedTitleCleaner.MatchesActorToken("小桃 - 甜美陪玩", "小桃"));
    }

    [Fact]
    public async Task OrganizerSharesGibberishSequenceAcrossMultiPartMovieAndDedupsFolderActorAlias()
    {
        string dirA = Path.Combine(root, "libA", "桃桃子");
        Directory.CreateDirectory(dirA);
        string p1 = Path.Combine(dirA, "a1b2c3d4e5f6a1b2c3d4e5f6.mp4");
        string p2 = Path.Combine(dirA, "f6e5d4c3b2a1f6e5d4c3b2a1.mp4");
        await File.WriteAllBytesAsync(p1, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(p2, [5, 6, 7, 8]);

        string dirB = Path.Combine(root, "libB", "桃桃子");
        Directory.CreateDirectory(dirB);
        string singleFile = Path.Combine(dirB, "甜美日常.mp4");
        await File.WriteAllBytesAsync(singleFile, [1, 2, 3, 4]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'FolderLib','Local',1,1,0,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Alias,Source,CreatedAt,UpdatedAt) VALUES(10,'小桃','小桃','桃桃子','User',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt) VALUES(1,'','a1b2c3d4e5f6a1b2c3d4e5f6',0,0,'pending','Test',$at,$at,$at),(2,'','甜美日常',0,0,'pending','Test',$at,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(2,10,'',0)");
            await ExecuteAsync(conn,
                """
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,PartIndex,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES (1,1,1,$p1,$n1,'a1b2c3d4e5f6a1b2c3d4e5f6.mp4','.mp4',4,'Video','Local',1,1,'Present',0,$at,$at),
                       (2,1,1,$p2,$n2,'f6e5d4c3b2a1f6e5d4c3b2a1.mp4','.mp4',4,'Video','Local',0,2,'Present',0,$at,$at),
                       (3,2,1,$p3,$n3,'甜美日常.mp4','.mp4',4,'Video','Local',1,NULL,'Present',0,$at,$at)
                """,
                ("$p1", p1), ("$n1", p1.ToUpperInvariant()),
                ("$p2", p2), ("$n2", p2.ToUpperInvariant()),
                ("$p3", singleFile), ("$n3", singleFile.ToUpperInvariant()),
                ("$at", at));
        }

        var organizer = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}", null,
            InformationSeparator: "+", ListSeparator: "+", UncodedTemplate: "{Folder}+{Title}",
            UseRenameSettings: true));

        var part1 = Assert.Single(preview.Items, i => i.MediaFileId == 1);
        var part2 = Assert.Single(preview.Items, i => i.MediaFileId == 2);
        string stem1 = Path.GetFileNameWithoutExtension(part1.DestinationPath);
        string stem2 = Path.GetFileNameWithoutExtension(part2.DestinationPath);
        Assert.EndsWith("0001-part1", stem1, StringComparison.Ordinal);
        Assert.EndsWith("0001-part2", stem2, StringComparison.Ordinal);
        Assert.Equal(stem1[..^"-part1".Length], stem2[..^"-part2".Length]);

        var movie2Item = Assert.Single(preview.Items, i => i.MediaFileId == 3);
        string movie2Name = Path.GetFileNameWithoutExtension(movie2Item.DestinationPath);
        Assert.StartsWith("小桃-甜美日常", movie2Name, StringComparison.Ordinal);
        Assert.DoesNotContain("桃桃子+", movie2Name, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyTemplateInsertsSeparatorBetweenAdjacentLegacyPlaceholders()
    {
        var values = new FileOrganizerService.RenameValues(
            Code: "ipzz-354",
            Title: "Sample Title",
            ReleaseDate: "2026-07-23",
            DurationSeconds: 7200,
            Rating: 8.5,
            Actors: "RARA",
            Labels: "高颜值 - 五星 - 有码",
            Directors: "",
            Series: "",
            Categories: "",
            Publishers: "");

        Assert.Equal(
            "IPZZ-354+高颜值+五星+有码+RARA",
            FileOrganizerService.ApplyTemplate("{VID}+{Label}{ActorNames}", values, "+", "+"));
        Assert.Equal(
            "IPZZ-354 - 高颜值 - 五星 - 有码 - RARA",
            FileOrganizerService.ApplyTemplate("{VID}{Label}{ActorNames}", values, " - ", " - "));
        Assert.Equal(
            "IPZZ-354 高颜值 五星 有码 RARA",
            FileOrganizerService.ApplyTemplate("{VID}{Label}{ActorNames}", values, " ", " "));

        var noLabelValues = values with { Labels = "" };
        Assert.Equal(
            "IPZZ-354+RARA",
            FileOrganizerService.ApplyTemplate("{VID}+{Label}{ActorNames}", noLabelValues, "+", "+"));
    }

    [Fact]
    public async Task RatingOutputsStarWordAndLabelOutputsOnlyUserCustomTagsWithoutDuplication()
    {
        string libRoot = Path.Combine(root, "star-label-media");
        string ratedFile = Path.Combine(libRoot, "rated-uncoded.mp4");
        string unratedFile = Path.Combine(libRoot, "unrated-uncoded.mp4");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(ratedFile, [1, 2, 3]);
        await File.WriteAllBytesAsync(unratedFile, [4, 5, 6]);

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'本地库',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$root,1,$at,$at)",
                ("$root", libRoot), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ProviderRating,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','极品日常',8.5,0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,ProviderRating,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','未评分视频',9.2,0,0,'pending','Test',$at,$at)",
                ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$p,'rated-uncoded.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", ratedFile), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$p,'unrated-uncoded.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", unratedFile), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,1,4,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (201,'新加入','新加入','System',$at,$at),
                (202,'已收藏','已收藏','System',$at,$at),
                (203,'刮削分类','刮削分类','Scraper',$at,$at),
                (204,'丝袜','丝袜','User',$at,$at),
                (205,'制服','制服','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT INTO MovieTags(MovieId,TagId,CreatedAt)
                SELECT 1, Id, $at FROM Tags WHERE Name IN ('四星','新加入','已收藏','刮削分类','丝袜','制服');
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 2, Id, $at FROM Tags WHERE Id IN (201,203,204)",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}+{Rating}+{Label}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Rating}+{Label}", UseRenameSettings: true, SkipUncodedMovies: false));

        OrganizerItem ratedItem = Assert.Single(preview.Items, item => item.MovieId == 1);
        OrganizerItem unratedItem = Assert.Single(preview.Items, item => item.MovieId == 2);

        // Position 2 outputs Chinese star rating ("四星"), custom tags exclude "新加入"/"已收藏"/"刮削分类" and do not repeat "四星".
        Assert.Equal("极品日常+四星+丝袜+制服.mp4", Path.GetFileName(ratedItem.DestinationPath));
        // Unrated movie ignores ProviderRating 9.2 and keeps clean separator without "++".
        Assert.Equal("未评分视频+丝袜.mp4", Path.GetFileName(unratedItem.DestinationPath));
    }

    [Fact]
    public void IsValidRenameMovieCodeAcceptsStandardCodesAndRejectsDirtyTags()
    {
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("IPZZ-354"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("FC2-3061625"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("061315_097"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("1PONDO-010123_001"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("MKHH-8U"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("ORG-001"));
        Assert.True(FileOrganizerService.IsValidRenameMovieCode("OLD-NAME"));

        Assert.False(FileOrganizerService.IsValidRenameMovieCode(""));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode(null));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode("+五星+外国+大屌+爆操"));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode("三星+外国+无码"));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode("+0+不露脸+四星+国产"));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode("[原创] 测试"));
        Assert.False(FileOrganizerService.IsValidRenameMovieCode("RBD-871+C-800+制服+四星"));
    }

    [Fact]
    public async Task DirtyTagCodeFallsBackToUncodedRuleAndUsesDiskFileNameInsteadOfDirtyTitle()
    {
        string libRoot = Path.Combine(root, "dirty-code-media");
        string file1 = Path.Combine(libRoot, "完美身材美腿无毛嫩穴被骑操.mp4");
        string file2 = Path.Combine(libRoot, "OnlyFans - nana_taipei.mp4");
        string file3 = Path.Combine(libRoot, "+五星+换脸AI+高颜值.mp4");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(file1, [1, 2, 3]);
        await File.WriteAllBytesAsync(file2, [4, 5, 6]);
        await File.WriteAllBytesAsync(file3, [7, 8, 9]);

        var settingsService = new RenameSettingsService(Database);
        await settingsService.SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Rating}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Rating}+{Label}+{ActorNames}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'非常规影片',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'+五星+好身材大长腿+捅主任+白虎','+五星+好身材大长腿+捅主任+白虎','+五星+好身材大长腿+捅主任+白虎',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'+不露脸+四星+国产','+不露脸+四星+国产','+不露脸+四星+国产',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'+五星+换脸AI+高颜值','+五星+换脸AI+高颜值','+五星+换脸AI+高颜值',0,0,'pending','Test',$at,$at)",
                ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'完美身材美腿无毛嫩穴被骑操.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file1), ("$n", file1.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'OnlyFans - nana_taipei.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file2), ("$n", file2.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(3,3,1,$p,$n,'+五星+换脸AI+高颜值.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file3), ("$n", file3.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,5,1,$at),(2,0,4,1,$at),(3,0,5,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(10,'捅主任','捅主任','User',NULL,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,10,'',0)");

            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (301,'好身材大长腿','好身材大长腿','User',$at,$at),
                (302,'捅主任','捅主任','User',$at,$at),
                (303,'白虎','白虎','User',$at,$at),
                (304,'不露脸','不露脸','User',$at,$at),
                (305,'国产','国产','User',$at,$at),
                (306,'换脸AI','换脸AI','User',$at,$at),
                (307,'高颜值','高颜值','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('五星','好身材大长腿','捅主任','白虎')",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 2, Id, $at FROM Tags WHERE Name IN ('不露脸','四星','国产')",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 3, Id, $at FROM Tags WHERE Name IN ('五星','换脸AI','高颜值')",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2, 3], "{VID}+{Rating}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Rating}+{Label}+{ActorNames}", UseRenameSettings: true, SkipUncodedMovies: false));

        Assert.All(preview.Items, item => Assert.Equal("Uncoded", item.RuleKind));

        OrganizerItem item1 = Assert.Single(preview.Items, item => item.MovieId == 1);
        OrganizerItem item2 = Assert.Single(preview.Items, item => item.MovieId == 2);
        OrganizerItem item3 = Assert.Single(preview.Items, item => item.MovieId == 3);

        Assert.Equal("捅主任-完美身材美腿无毛嫩穴被骑操+五星+好身材大长腿+白虎.mp4", Path.GetFileName(item1.DestinationPath));
        Assert.Equal("OnlyFans - nana_taipei+四星+不露脸+国产.mp4", Path.GetFileName(item2.DestinationPath));
        Assert.Equal("五星+换脸AI+高颜值.mp4", Path.GetFileName(item3.DestinationPath));
        Assert.True(item3.NeedsManualAttention);

        OrganizerLaunchResult launch = await organizer.ExecuteConfirmedAsync(
            preview.TaskId,
            new OrganizerExecuteCommand(preview.ConfirmationToken, SyncCleanTitles: true));
        await organizer.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using var check = new SqliteConnection($"Data Source={Database}");
            await check.OpenAsync();
            await using var cmd = check.CreateCommand();
            cmd.CommandText = $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}";
            status = (await cmd.ExecuteScalarAsync())?.ToString();
        }
        await organizer.StopAsync(CancellationToken.None);
        Assert.Equal("Completed", status);

        await using (var verify = new SqliteConnection($"Data Source={Database}")) {
            await verify.OpenAsync();
            await using var cmd = verify.CreateCommand();
            cmd.CommandText = "SELECT Id, COALESCE(Code,''), COALESCE(Title,'') FROM Movies WHERE Id IN (1,2,3) ORDER BY Id";
            await using var reader = await cmd.ExecuteReaderAsync();
            var rows = new List<(long Id, string Code, string Title)>();
            while (await reader.ReadAsync()) rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            Assert.Equal(3, rows.Count);
            Assert.Equal("", rows[0].Code);
            Assert.Equal("捅主任-完美身材美腿无毛嫩穴被骑操", rows[0].Title);
            Assert.Equal("", rows[1].Code);
            Assert.Equal("OnlyFans - nana_taipei", rows[1].Title);
            Assert.Equal("", rows[2].Code);
        }
    }

    [Fact]
    public async Task AlreadyRenamedBrokenTagFileRecoversOriginalTitleFromOriginalFileNameAndJournal()
    {
        string libRoot = Path.Combine(root, "recovery-media");
        string fileA = Path.Combine(libRoot, "五星+外国+大屌+无码+五星.mp4");
        string fileB = Path.Combine(libRoot, "五星+大屌+娇小可爱清纯+捅主任+白虎+五星+捅主任.mp4");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(fileA, [1, 2, 3]);
        await File.WriteAllBytesAsync(fileB, [4, 5, 6]);

        var settingsService = new RenameSettingsService(Database);
        await settingsService.SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Rating}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Rating}+{Label}+{ActorNames}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'非常规影片',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'+五星+外国+大屌+无码','+五星+外国+大屌+无码','+五星+外国+大屌+无码',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'+五星+大屌+娇小可爱清纯+捅主任+白虎','+五星+大屌+娇小可爱清纯+捅主任+白虎','+五星+大屌+娇小可爱清纯+捅主任+白虎',0,0,'pending','Test',$at,$at)",
                ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,RenamedByLmm,OriginalFileName,ManagedFileName,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'五星+外国+大屌+无码+五星.mp4','.mp4',3,'Video','Local',1,'Present',1,'OnlyFans - dreddxxx.mp4','五星+外国+大屌+无码+五星.mp4',0,$at,$at)",
                ("$p", fileA), ("$n", fileA.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,RenamedByLmm,OriginalFileName,ManagedFileName,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'五星+大屌+娇小可爱清纯+捅主任+白虎+五星+捅主任.mp4','.mp4',3,'Video','Local',1,'Present',1,'','五星+大屌+娇小可爱清纯+捅主任+白虎+五星+捅主任.mp4',0,$at,$at)",
                ("$p", fileB), ("$n", fileB.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,CreatedAt,UpdatedAt) VALUES(100,'Organizer','Completed','Completed',100,1,1,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO FileOperationJournal(TaskId,MovieId,MediaFileId,SourcePath,DestinationPath,OperationType,Status,SourceFingerprint,CreatedAt,UpdatedAt) VALUES(100,2,2,$old,$new,'Rename','DbUpdated','3:0',$at,$at)",
                ("$old", Path.Combine(libRoot, "糖心VLOG (4).mp4")), ("$new", fileB), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,5,1,$at),(2,0,5,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(10,'捅主任','捅主任','User',NULL,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(2,10,'',0)");

            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (401,'外国','外国','User',$at,$at),
                (402,'大屌','大屌','User',$at,$at),
                (403,'无码','无码','User',$at,$at),
                (404,'娇小可爱清纯','娇小可爱清纯','User',$at,$at),
                (405,'捅主任','捅主任','User',$at,$at),
                (406,'白虎','白虎','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('五星','外国','大屌','无码')",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 2, Id, $at FROM Tags WHERE Name IN ('五星','大屌','娇小可爱清纯','捅主任','白虎')",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}+{Rating}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Rating}+{Label}+{ActorNames}", UseRenameSettings: true, SkipUncodedMovies: false));

        OrganizerItem itemA = Assert.Single(preview.Items, item => item.MovieId == 1);
        OrganizerItem itemB = Assert.Single(preview.Items, item => item.MovieId == 2);

        Assert.Equal("OnlyFans - dreddxxx+五星+外国+大屌+无码.mp4", Path.GetFileName(itemA.DestinationPath));
        Assert.Equal("捅主任-糖心VLOG (4)+五星+大屌+娇小可爱清纯+白虎.mp4", Path.GetFileName(itemB.DestinationPath));
        Assert.Contains("已从原始文件名恢复标题", itemA.Reason);
        Assert.Contains("已从原始文件名恢复标题", itemB.Reason);
        Assert.Contains(preview.Warnings, w => w.Contains("恢复 2 项此前缺失标题"));

        OrganizerLaunchResult launch = await organizer.ExecuteConfirmedAsync(
            preview.TaskId,
            new OrganizerExecuteCommand(preview.ConfirmationToken, SyncCleanTitles: true));
        await organizer.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using var check = new SqliteConnection($"Data Source={Database}");
            await check.OpenAsync();
            await using var cmd = check.CreateCommand();
            cmd.CommandText = $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}";
            status = (await cmd.ExecuteScalarAsync())?.ToString();
        }
        await organizer.StopAsync(CancellationToken.None);
        Assert.Equal("Completed", status);

        await using (var verify = new SqliteConnection($"Data Source={Database}")) {
            await verify.OpenAsync();
            await using var cmd = verify.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(Code,''), COALESCE(Title,'') FROM Movies WHERE Id=1";
            await using var r1 = await cmd.ExecuteReaderAsync();
            Assert.True(await r1.ReadAsync());
            Assert.Equal("", r1.GetString(0));
            Assert.Equal("OnlyFans - dreddxxx", r1.GetString(1));
        }
        await using (var verifyFile = new SqliteConnection($"Data Source={Database}")) {
            await verifyFile.OpenAsync();
            await using var cmd = verifyFile.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(OriginalFileName,'') FROM MediaFiles WHERE Id=1";
            Assert.Equal("OnlyFans - dreddxxx.mp4", (await cmd.ExecuteScalarAsync())?.ToString());
        }
    }

    [Fact]
    public void CleanerStripsTrailingRandomIdAndNumbersPureNumericAndZeroDigitGibberish()
    {
        var context = new UncodedCleanContext {
            Settings = RenameSettingsDto.Default with {
                InformationSeparator = "+",
                ListSeparator = "+",
                CleanNoiseWords = true,
                StripMeaninglessSymbols = true,
                EnableGibberishNumbering = true,
                GibberishPrefix = "短视频",
                GibberishDigits = 4,
            }
        };

        UncodedCleanResult chizuru = UncodedTitleCleaner.Clean("Chizuru-2-FcSGvBDJ", ".mp4", context);
        Assert.False(chizuru.IsGibberish);
        Assert.Equal("Chizuru-2", chizuru.CleanStem);
        Assert.Contains("去末尾随机串", chizuru.Reason);

        UncodedCleanResult tang = UncodedTitleCleaner.Clean("91porn - TangBoHu (2021-04-30, p2djZJuc)", ".mp4", context);
        Assert.False(tang.IsGibberish);
        Assert.Contains("TangBoHu", tang.CleanStem);
        Assert.Contains("2021-04-30", tang.CleanStem);
        Assert.DoesNotContain("p2djZJuc", tang.CleanStem);

        int idx = 1;
        foreach (string numericStem in new[] { "1168385", "1199535", "00014" }) {
            UncodedCleanResult res = UncodedTitleCleaner.Clean(numericStem, ".mp4", context);
            Assert.True(res.IsGibberish, $"Expected pure numeric '{numericStem}' to be auto-numbered");
            Assert.Equal($"短视频{idx:D4}", res.CleanStem);
            idx++;
        }

        foreach (string randStem in new[] {
            "-giGCSpVtl-YoNiJ",
            "OHzLN-KROIlaMFFc",
            "VUpwvCiZ-RShPflg",
            "Zpfti-bpcftN3qi1",
            "aIFzvESgP-BO63f3",
            "_389b9fc33f4bba4c7fd22ed57af5cbe4",
            "_75995bf601a815c465866acf6012527d-1",
            "VID_20220204_192429_990"
        }) {
            UncodedCleanResult res = UncodedTitleCleaner.Clean(randStem, ".mp4", context);
            Assert.True(res.IsGibberish, $"Expected '{randStem}' to be classified as gibberish");
            Assert.Equal($"短视频{idx:D4}", res.CleanStem);
            idx++;
        }

        foreach (string keepStem in new[] {
            "OnlyFans - dreddxxx",
            "OnlyFans - nana_taipei",
            "061315_097",
            "1pondo-052326_001",
            "HongKongDoll",
            "MilaGrace"
        }) {
            UncodedCleanResult res = UncodedTitleCleaner.Clean(keepStem, ".mp4", context);
            Assert.False(res.IsGibberish, $"Expected '{keepStem}' NOT to be classified as gibberish");
        }
    }

    [Fact]
    public async Task AlreadyTaggedNumericMovieConvertsToShortVideoNumberWithoutDuplicatingTags()
    {
        string libRoot = Path.Combine(root, "numeric-tagged-media");
        Directory.CreateDirectory(libRoot);
        await File.WriteAllBytesAsync(Path.Combine(libRoot, "短视频0006+四星.mp4"), [9, 9]);
        string file1 = Path.Combine(libRoot, "1198218+白虎+国产+短片+不露脸+三星.mp4");
        string file2 = Path.Combine(libRoot, "1168385.mp4");
        await File.WriteAllBytesAsync(file1, [1, 2, 3]);
        await File.WriteAllBytesAsync(file2, [4, 5, 6]);

        var settingsService = new RenameSettingsService(Database);
        await settingsService.SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Rating}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Rating}+{Label}+{ActorNames}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'非常规影片',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','1198218+白虎+国产+短片+不露脸+三星','1198218+白虎+国产+短片+不露脸+三星',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','1168385','1168385',0,0,'pending','Test',$at,$at)",
                ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'1198218+白虎+国产+短片+不露脸+三星.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file1), ("$n", file1.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'1168385.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", file2), ("$n", file2.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,3,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (501,'白虎','白虎','User',$at,$at),
                (502,'国产','国产','User',$at,$at),
                (503,'短片','短片','User',$at,$at),
                (504,'不露脸','不露脸','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('白虎','国产','短片','不露脸','三星')",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}+{Rating}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Rating}+{Label}+{ActorNames}", UseRenameSettings: true, SkipUncodedMovies: false));

        OrganizerItem item1 = Assert.Single(preview.Items, i => i.MovieId == 1);
        OrganizerItem item2 = Assert.Single(preview.Items, i => i.MovieId == 2);

        Assert.Equal("短视频0007+三星+白虎+国产+短片+不露脸.mp4", Path.GetFileName(item1.DestinationPath));
        Assert.Equal("短视频0008.mp4", Path.GetFileName(item2.DestinationPath));
        Assert.True(item1.IsAutoNumbered);
        Assert.True(item2.IsAutoNumbered);
    }

    [Fact]
    public void RealWorldAuditFixesProtectDateAgeAndCodedSuffixWhileNumberingPlaceholders()
    {
        var context = new UncodedCleanContext {
            Settings = RenameSettingsDto.Default with {
                InformationSeparator = "+",
                ListSeparator = "+",
                CleanNoiseWords = true,
                StripMeaninglessSymbols = true,
                EnableGibberishNumbering = true,
                GibberishPrefix = "短视频",
                GibberishDigits = 4,
                MaxTitleWidth = 40,
            },
        };

        // 2-digit year/age numbers before CJK quantifiers must never be stripped as track numbers
        UncodedCleanResult ageResult = UncodedTitleCleaner.Clean("【粉色情人】00后瑜伽老师极品身材", ".mp4", context);
        Assert.Equal("粉色情人-00后瑜伽老师极品身材", ageResult.CleanStem);
        UncodedCleanResult yearResult = UncodedTitleCleaner.Clean("【母狗俱乐部】08年小母狗", ".mp4", context);
        Assert.Equal("母狗俱乐部-08年小母狗", yearResult.CleanStem);
        UncodedCleanResult monthResult = UncodedTitleCleaner.Clean("『韦小宝』01月增强版甄选-测试", ".mp4", context);
        Assert.StartsWith("韦小宝-01月增强版甄选", monthResult.CleanStem);
        UncodedCleanResult teenResult = UncodedTitleCleaner.Clean("[评选]18岁深圳学妹", ".mp4", context);
        Assert.Equal("评选18岁深圳学妹", teenResult.CleanStem);

        // Actual 2-digit track number prefix still strips cleanly
        UncodedCleanResult trackResult = UncodedTitleCleaner.Clean("『热带鱼』07徐州极品鲍鱼", ".mp4", context);
        Assert.Equal("热带鱼-徐州极品鲍鱼", trackResult.CleanStem);

        // Non-creator action/quality brackets should not be promoted as protagonist
        UncodedCleanResult speedResult = UncodedTitleCleaner.Clean("【加速】姐夫JFgege（8分钟）", ".mp4", context);
        Assert.DoesNotContain("加速-", speedResult.CleanStem);
        UncodedCleanResult studioAndAd = UncodedTitleCleaner.Clean("【精品国产】【91沈先生】约操小姐姐", ".mp4", context);
        Assert.StartsWith("91沈先生-", studioAndAd.CleanStem);

        // Coded-with-suffix & readable suffix tokens must NOT be misclassified as gibberish
        foreach (string preserveStem in new[] { "SSIS-413_restored", "SSIS-698_restored", "MKBD_S03-MaRieS", "Chizuru-2-FcSGvBDJ" }) {
            UncodedCleanResult preserved = UncodedTitleCleaner.Clean(preserveStem, ".mp4", context);
            Assert.False(preserved.IsGibberish, $"Expected '{preserveStem}' NOT to become gibberish, got '{preserved.CleanStem}'");
        }

        // Xvideos _SD suffix strips even after underscore
        UncodedCleanResult xvSd = UncodedTitleCleaner.Clean("Xvideos_bucetinha_branca_SD", ".mp4", context);
        Assert.Equal("bucetinha_branca", xvSd.CleanStem);

        // Domain-only placeholder, video placeholders, embedded MD5 hash, double-hyphen ID, compact mixed ID, zero-digit camelCase gibberish, post-noise pure numeric
        int idx = 1;
        foreach (string gibStem in new[] {
            "BLACKED.COM (2)",
            "VIDEO_1 (2)",
            "videos (1)",
            "找这个视频22a295684524737f6abc5cf2fc427c61_wm",
            "Bj052eP02",
            "OzjgJytjJeJahTnz",
            "hipat--OSVQoY10E",
            "0000418199 - XNXX.COM",
        }) {
            UncodedCleanResult numbered = UncodedTitleCleaner.Clean(gibStem, ".mp4", context);
            Assert.True(numbered.IsGibberish, $"Expected '{gibStem}' to be auto-numbered");
            Assert.Equal($"短视频{idx:D4}", numbered.CleanStem);
            idx++;
        }
    }

    [Fact]
    public void FormatActorsForTemplateCondensesMoreThanFiveActorsToPlaceholder()
    {
        Assert.Equal("A1+A2+A3+A4+A5", FileOrganizerService.FormatActorsForTemplate("A1 - A2 - A3 - A4 - A5", string.Empty, false, "+"));
        Assert.Equal("多位演员", FileOrganizerService.FormatActorsForTemplate("A1 - A2 - A3 - A4 - A5 - A6", string.Empty, false, "+"));

        var sixActorValues = new FileOrganizerService.RenameValues(
            Code: "OFJE-614",
            Title: "Sample",
            ReleaseDate: "2026-07-01",
            DurationSeconds: 3600,
            Rating: 0,
            Actors: "A1 - A2 - A3 - A4 - A5 - A6",
            Labels: "五星 - 高颜值",
            Directors: "",
            Series: "",
            Categories: "",
            Publishers: "",
            UserRating: 5);
        Assert.Equal(
            "OFJE-614+五星+高颜值+多位演员",
            FileOrganizerService.ApplyTemplate("{VID}+{Label}+{ActorNames}", sixActorValues, "+", "+"));
    }

    [Fact]
    public async Task DryRunSkipsLongAlreadyRenamedUncodedFileWithoutMidTagTruncation()
    {
        string libRoot = Path.Combine(root, "already-numbered-tagged");
        Directory.CreateDirectory(libRoot);
        string fullName = "短视频0002+白虎+国产+好身材+丝袜+不露脸+一只顶美+持续+四星.mp4";
        string fullStem = Path.GetFileNameWithoutExtension(fullName);
        string filePath = Path.Combine(libRoot, fullName);
        await File.WriteAllBytesAsync(filePath, [1, 2, 3, 4]);

        await new RenameSettingsService(Database).SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Label}+{Rating}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'非常规影片',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'',$title,$title,0,0,'pending','Test',$at,$at)",
                ("$title", fullStem), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,$fn,'.mp4',4,'Video','Local',1,'Present',0,$at,$at)",
                ("$p", filePath), ("$n", filePath.ToUpperInvariant()), ("$fn", fullName), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,4,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (601,'白虎','白虎','User',$at,$at),
                (602,'国产','国产','User',$at,$at),
                (603,'好身材','好身材','User',$at,$at),
                (604,'丝袜','丝袜','User',$at,$at),
                (605,'不露脸','不露脸','User',$at,$at),
                (606,'一只顶美','一只顶美','User',$at,$at),
                (607,'持续','持续','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('白虎','国产','好身材','丝袜','不露脸','一只顶美','持续','四星')",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Label}+{Rating}", UseRenameSettings: true, SkipUncodedMovies: false));

        Assert.Equal("NoResult", preview.Status);
        Assert.Empty(preview.Items);
        Assert.Equal(1, preview.AlreadyRenamedCount);
    }

    [Fact]
    public async Task BrokenSingleTagAndMultiTagDbTitlesFallBackToDiskFileNameWhilePreservingActorStems()
    {
        string libRoot = Path.Combine(root, "dirty-single-multi-tag");
        Directory.CreateDirectory(libRoot);
        string fileHuge = Path.Combine(libRoot, "It's Huge #7 (2007).avi");
        string fileSuper = Path.Combine(libRoot, "Supergirl：Therapy.mp4");
        string fileActor = Path.Combine(libRoot, "raw-actor-video.mp4");
        await File.WriteAllBytesAsync(fileHuge, [1, 2]);
        await File.WriteAllBytesAsync(fileSuper, [3, 4]);
        await File.WriteAllBytesAsync(fileActor, [5, 6]);

        await new RenameSettingsService(Database).SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Rating}+{Label}+{ActorNames}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'已命名电影',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

            await ExecuteAsync(conn,
                """
                INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES
                (1,'','大屌','大屌',0,0,'pending','Test',$at,$at),
                (2,'','制服+剧情+四星+外国','制服+剧情+四星+外国',0,0,'pending','Test',$at,$at),
                (3,'','HongKongDoll','HongKongDoll',0,0,'pending','Test',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES
                (1,1,1,$p1,$n1,'It''s Huge #7 (2007).avi','.avi',2,'Video','Local',1,'Present',0,$at,$at),
                (2,2,1,$p2,$n2,'Supergirl：Therapy.mp4','.mp4',2,'Video','Local',1,'Present',0,$at,$at),
                (3,3,1,$p3,$n3,'raw-actor-video.mp4','.mp4',2,'Video','Local',1,'Present',0,$at,$at);
                """, ("$p1", fileHuge), ("$n1", fileHuge.ToUpperInvariant()),
                ("$p2", fileSuper), ("$n2", fileSuper.ToUpperInvariant()),
                ("$p3", fileActor), ("$n3", fileActor.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,4,1,$at),(2,0,4,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (701,'大屌','大屌','User',$at,$at),
                (702,'制服','制服','User',$at,$at),
                (703,'剧情','剧情','User',$at,$at),
                (704,'外国','外国','Scraper',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('大屌','四星')", ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 2, Id, $at FROM Tags WHERE Name IN ('制服','剧情','外国','四星')", ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(70,'HongKongDoll','hongkongdoll','User',$at,$at)", ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2, 3], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Rating}+{Label}+{ActorNames}", UseRenameSettings: true, SkipUncodedMovies: false));

        OrganizerItem hugeItem = Assert.Single(preview.Items, i => i.MovieId == 1);
        OrganizerItem superItem = Assert.Single(preview.Items, i => i.MovieId == 2);
        OrganizerItem actorItem = Assert.Single(preview.Items, i => i.MovieId == 3);

        Assert.Equal("Its Huge #7 (2007)+四星+大屌.avi", Path.GetFileName(hugeItem.DestinationPath));
        Assert.Equal("Supergirl Therapy+四星+制服+剧情.mp4", Path.GetFileName(superItem.DestinationPath));
        Assert.StartsWith("HongKongDoll", Path.GetFileNameWithoutExtension(actorItem.DestinationPath));
    }

    [Fact]
    public async Task RecoveredOriginalTitlePreservesUnmatchedKnownTagsFromBrokenFilename()
    {
        string libRoot = Path.Combine(root, "recovered-preserve-tags");
        Directory.CreateDirectory(libRoot);
        string currentFile = Path.Combine(libRoot, "丝袜+制服+四星+国产+无码+四星.mp4");
        await File.WriteAllBytesAsync(currentFile, [1, 2, 3]);

        await new RenameSettingsService(Database).SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Label}+{Rating}",
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'非常规影片',1,0,$at,$at,'Local',0)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'+丝袜+制服+四星+国产','丝袜+制服+四星+国产+无码','丝袜+制服+四星+国产+无码',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,RenamedByLmm,OriginalFileName,ManagedFileName,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'丝袜+制服+四星+国产+无码+四星.mp4','.mp4',3,'Video','Local',1,'Present',1,'糖心VLOG (3).mp4','丝袜+制服+四星+国产+无码+四星.mp4',0,$at,$at)",
                ("$p", currentFile), ("$n", currentFile.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,0,4,1,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                """
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES
                (801,'无码','无码','User',$at,$at);
                """, ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) SELECT 1, Id, $at FROM Tags WHERE Name IN ('无码','四星')",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Label}+{Rating}", UseRenameSettings: true, SkipUncodedMovies: false));

        OrganizerItem item = Assert.Single(preview.Items);
        Assert.Equal("糖心VLOG (3)+无码+丝袜+制服+国产+四星.mp4", Path.GetFileName(item.DestinationPath));
        Assert.Contains("已从原始文件名恢复标题", item.Reason);
        Assert.Contains("保留旧名标签：丝袜、制服、国产", item.Reason);
    }

    [Fact]
    public async Task PreservesExistingAutoNumberAcrossRepeatRenameEvenWhenDbTitleIsGibberishOrNoise()
    {
        string libRoot = Path.Combine(root, "idempotent-autonum");
        Directory.CreateDirectory(libRoot);
        string f1 = Path.Combine(libRoot, "短视频0013+三星+白虎+国产+短片+不露脸.mp4");
        string f2 = Path.Combine(libRoot, "短视频0013+五星.mp4");
        await File.WriteAllBytesAsync(f1, [1, 2, 3]);
        await File.WriteAllBytesAsync(f2, [1, 2, 3]);

        await new RenameSettingsService(Database).SaveAsync(RenameSettingsDto.Default with {
            InformationSeparator = "+",
            ListSeparator = "+",
            Template = "{VID}+{Label}+{ActorNames}",
            UncodedTemplate = "{Title}+{Label}",
            SkipUncodedMovies = false,
            CleanNoiseWords = true,
            StripMeaninglessSymbols = true,
            EnableGibberishNumbering = true,
            GibberishPrefix = "短视频",
            GibberishDigits = 4,
            PrependFolderForFolderLibrary = true,
        });

        await using (var conn = new SqliteConnection($"Data Source={Database}")) {
            await conn.OpenAsync();
            string at = DateTimeOffset.UtcNow.ToString("O");
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'混合库',1,0,$at,$at,'Local',1)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
                ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','123456',0,0,'pending','Test',$at,$at),(2,'','【国产】987654',0,0,'pending','Test',$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p1,$n1,'短视频0013+三星+白虎+国产+短片+不露脸.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at),(2,2,1,$p2,$n2,'短视频0013+五星.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at)",
                ("$p1", f1), ("$n1", f1.ToUpperInvariant()), ("$p2", f2), ("$n2", f2.ToUpperInvariant()), ("$at", at));
            await ExecuteAsync(conn,
                "INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(501,'国产','国产','User',NULL,$at,$at)",
                ("$at", at));
            await ExecuteAsync(conn,
                "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,501,$at)",
                ("$at", at));
        }

        OrganizerPreview preview = await organizer.DryRunAsync(new([1, 2], "{VID}+{Label}+{ActorNames}", null,
            InformationSeparator: "+", ListSeparator: "+", TrimTitle: true,
            UncodedTemplate: "{Title}+{Label}", UseRenameSettings: true, SkipUncodedMovies: false));

        var i1 = Assert.Single(preview.Items, i => i.MovieId == 1);
        var i2 = Assert.Single(preview.Items, i => i.MovieId == 2);
        Assert.StartsWith("短视频0013", Path.GetFileNameWithoutExtension(i1.DestinationPath));
        Assert.StartsWith("短视频0013", Path.GetFileNameWithoutExtension(i2.DestinationPath));
        Assert.DoesNotContain("短视频0014", Path.GetFileNameWithoutExtension(i1.DestinationPath));
        Assert.DoesNotContain("短视频0014", Path.GetFileNameWithoutExtension(i2.DestinationPath));
    }

    private static async Task ExecuteAsync(SqliteConnection conn, string sql, params (string, object?)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}
