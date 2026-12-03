using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WoollyDesk.Application.Desktop;
using WoollyDesk.Application.Matching;
using WoollyDesk.Domain.Abstractions;
using WoollyDesk.Domain.Ai;
using WoollyDesk.Domain.Categories;
using WoollyDesk.Domain.Folders;
using WoollyDesk.Infrastructure.Ai;
using WoollyDesk.Infrastructure.Persistence;
using WoollyDesk.Infrastructure.Storage;
using WoollyDesk.Testing;
using Xunit;

namespace WoollyDesk.Application.Tests;

public sealed class AiTests
{
    private static DesktopFolderState Folder(
        string id,
        string name,
        CategoryId? category = null,
        CategoryAssignmentSource? source = null) =>
        new(id, name, @"C:\Users\Test\Desktop\" + name, null, FolderAccessState.Accessible, null,
            null, false, category, source, null, false);

    [Fact]
    public void LocalRules_ClassifyChineseAndEnglishNames()
    {
        var engine = new LocalCategoryRuleEngine();
        var folders = new[]
        {
            Folder("1", "高数课程"),
            Folder("2", "Steam 游戏存档"),
            Folder("3", "项目 Alpha"),
            Folder("4", "party planning"),
            Folder("5", "zzz-2026"),
        };

        var results = engine.Suggest(folders, new Dictionary<string, CategoryId>());

        Assert.Equal(CategoryId.Study, results[0].Category);
        Assert.Equal(CategoryId.Games, results[1].Category);
        Assert.Equal(CategoryId.Project, results[2].Category);
        Assert.Null(results[3].Category); // 不应把 party 误判为 art
        Assert.Null(results[4].Category);
        Assert.True(results[4].NeedsAi);
    }

    [Fact]
    public void LocalRules_UseConfirmedNameMapping()
    {
        var engine = new LocalCategoryRuleEngine();
        var results = engine.Suggest(
            [Folder("1", "我的资料")],
            new Dictionary<string, CategoryId> { ["我的资料"] = CategoryId.Documents });

        var result = Assert.Single(results);
        Assert.Equal(CategoryId.Documents, result.Category);
        Assert.Equal(0.97, result.Confidence);
        Assert.True(result.FromHistory);
    }

    [Fact]
    public async Task Matching_UsesAiOnlyForUnresolvedFolders()
    {
        var client = new FakeAiClient(input =>
            new AiClassificationItem(input.FolderId, "temporary", 0.8, "unknown name"));
        var service = CreateService(client, enabled: true, hasKey: true);

        var result = await service.AnalyzeAsync(
        [
            Folder("1", "高数课程"),
            Folder("2", "zzz-2026"),
        ]);

        Assert.Equal(CategoryId.Study, result.Suggestions.Single(s => s.FolderId == "1").Category);
        Assert.Equal(CategoryId.Temporary, result.Suggestions.Single(s => s.FolderId == "2").Category);
        Assert.Equal(SuggestionSource.Ai, result.Suggestions.Single(s => s.FolderId == "2").Source);

        var batch = Assert.Single(client.Batches);
        Assert.Equal("2", Assert.Single(batch).FolderId);
        Assert.Equal("zzz-2026", Assert.Single(batch).FolderName);
    }

    [Fact]
    public async Task Matching_DoesNotCallAiWhenDisabledOrMissingKey()
    {
        var client = new FakeAiClient(_ => null);
        var disabled = CreateService(client, enabled: false, hasKey: true);
        var missingKey = CreateService(client, enabled: true, hasKey: false);

        var disabledResult = await disabled.AnalyzeAsync([Folder("1", "zzz-2026")]);
        var missingKeyResult = await missingKey.AnalyzeAsync([Folder("1", "zzz-2026")]);

        Assert.False(disabledResult.AiAttempted);
        Assert.Contains("未启用", disabledResult.AiMessage);
        Assert.False(missingKeyResult.AiAttempted);
        Assert.Contains("API Key", missingKeyResult.AiMessage);
        Assert.Empty(client.Batches);
    }

    [Fact]
    public async Task Matching_NeverSendsPathsToAi()
    {
        var client = new FakeAiClient(_ => null);
        var service = CreateService(client, enabled: true, hasKey: true);

        await service.AnalyzeAsync([Folder("1", "zzz-2026")]);

        var input = Assert.Single(Assert.Single(client.Batches));
        Assert.DoesNotContain(@"C:\", input.FolderName, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"Desktop\", input.FolderName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("zzz-2026", input.FolderName);
    }

    [Fact]
    public void JsonParser_ValidatesFieldsAndClampsConfidence()
    {
        const string json = """
            ```json
            {"results":[
              {"folder_id":"1","category_id":"study","confidence":1.7,"reason":"课程"},
              {"folder_id":"2","category_id":"not-a-category","confidence":0.5,"reason":"x"},
              {"folder_id":"999","category_id":"games","confidence":0.5,"reason":"x"},
              {"folder_id":"1","category_id":"music","confidence":0.5,"reason":"dup"},
              {"folder_id":"3","category_id":"documents","confidence":"0.42","reason":"资料"}
            ]}
            ```
            """;

        var ok = AiJsonParser.TryParse(
            json,
            new HashSet<string> { "1", "2", "3" },
            out var items,
            out var error);

        Assert.True(ok, error);
        Assert.Equal(2, items.Count);
        Assert.Equal("study", items[0].CategoryKey);
        Assert.Equal(1.0, items[0].Confidence);
        Assert.Equal("documents", items[1].CategoryKey);
        Assert.Equal(0.42, items[1].Confidence, 3);
    }

    [Fact]
    public void JsonParser_RejectsNonJson()
    {
        Assert.False(AiJsonParser.TryParse("sorry, I cannot do that", new HashSet<string> { "1" }, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public async Task ProviderClient_SendsOnlyNamesAndParsesResponse()
    {
        var handler = new CaptureHandler
        {
            ResponseJson = """
                {"choices":[{"message":{"content":"{\"results\":[{\"folder_id\":\"1\",\"category_id\":\"study\",\"confidence\":0.9,\"reason\":\"课程\"}]}"}}]}
                """,
        };
        var client = new AiProviderClient(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan },
            NullLogger<AiProviderClient>.Instance);
        var config = AiProviderCatalog.DefaultFor(AiProviderCatalog.DeepSeekId) with
        {
            Enabled = true,
            BaseUrl = "https://api.deepseek.com",
            Model = "deepseek-chat",
        };

        var result = await client.ClassifyAsync(
            config,
            "sk-test-key",
            [new AiFolderInput("1", "高数课程")]);

        Assert.True(result.Success, result.Error);
        Assert.Equal("study", Assert.Single(result.Items).CategoryKey);
        Assert.NotNull(handler.RequestBody);
        Assert.Contains("高数课程", handler.RequestBody);
        Assert.DoesNotContain(@"C:\\", handler.RequestBody);
        Assert.DoesNotContain("Desktop", handler.RequestBody);
        Assert.Equal("Bearer sk-test-key", handler.Authorization);
    }

    [Fact]
    public async Task ProviderClient_MapsUnauthorizedToNonTransientError()
    {
        var handler = new CaptureHandler { Status = HttpStatusCode.Unauthorized };
        var client = new AiProviderClient(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan },
            NullLogger<AiProviderClient>.Instance);

        var result = await client.ClassifyAsync(
            AiProviderCatalog.DefaultFor(AiProviderCatalog.OpenAiId) with { Enabled = true },
            "bad-key",
            [new AiFolderInput("1", "课程")]);

        Assert.False(result.Success);
        Assert.False(result.IsTransient);
        Assert.Contains("认证", result.Error);
    }

    [Fact]
    public void DpapiStore_EncryptsSecretAtRest()
    {
        using var workspace = new TestWorkspace("ai-dpapi");
        var store = new DpapiCredentialStore(workspace.Paths, NullLogger<DpapiCredentialStore>.Instance);

        store.SetSecret("deepseek", "sk-very-secret-value");
        Assert.True(store.HasSecret("deepseek"));
        Assert.Equal("sk-very-secret-value", store.GetSecret("deepseek"));

        var file = Path.Combine(workspace.Paths.Root, "Secrets", "deepseek.bin");
        Assert.True(File.Exists(file));
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
        Assert.DoesNotContain("sk-very-secret-value", text);

        store.SetSecret("deepseek", null);
        Assert.False(store.HasSecret("deepseek"));
        Assert.Null(store.GetSecret("deepseek"));
    }

    [Fact]
    public async Task ConfigRepository_PersistsAndMergesDefaults()
    {
        using var workspace = new TestWorkspace("ai-config");
        var database = new SqliteWoollyDatabase(workspace.Paths, NullLogger<SqliteWoollyDatabase>.Instance);
        var repository = new SqliteAiProviderConfigRepository(
            database, NullLogger<SqliteAiProviderConfigRepository>.Instance);

        var all = await repository.GetAllAsync();
        Assert.Equal(4, all.Count);

        var updated = AiProviderCatalog.DefaultFor(AiProviderCatalog.DeepSeekId) with
        {
            Enabled = true,
            Model = "deepseek-reasoner",
            TimeoutSeconds = 60,
        };
        await repository.SaveAsync(updated);

        var reloaded = await repository.GetAsync(AiProviderCatalog.DeepSeekId);
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.Enabled);
        Assert.Equal("deepseek-reasoner", reloaded.Model);
        Assert.Equal(60, reloaded.TimeoutSeconds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnalyzeAsync_OnlySendsApprovedFolderNames(bool approveOne)
    {
        var client = new FakeAiClient(input => new AiClassificationItem(input.FolderId, "study", 0.9, "测试"));
        var service = CreateService(client, enabled: true, hasKey: true);
        var result = await service.AnalyzeAsync(
            [Folder("1", "zzz-2026"), Folder("2", "qqq-2026"), Folder("3", "学习")],
            selectAiFolders: (provider, folders) =>
            {
                Assert.Contains("https://api.deepseek.com", provider);
                Assert.Equal(new[] { "1", "2" }, folders.Select(static folder => folder.FolderId));
                IReadOnlySet<string> approved = approveOne ? new HashSet<string> { "1" } : new HashSet<string>();
                return Task.FromResult(approved);
            });

        Assert.Equal(approveOne, result.AiAttempted);
        Assert.Null(result.Suggestions.Single(suggestion => suggestion.FolderId == "2").Category);
        Assert.NotNull(result.Suggestions.Single(suggestion => suggestion.FolderId == "3").Category);
        if (approveOne)
        {
            Assert.Equal("zzz-2026", Assert.Single(Assert.Single(client.Batches)).FolderName);
        }
        else
        {
            Assert.Empty(client.Batches);
        }
    }

    private static AiMatchingService CreateService(FakeAiClient client, bool enabled, bool hasKey)
    {
        var config = AiProviderCatalog.DefaultFor(AiProviderCatalog.DeepSeekId) with
        {
            Enabled = enabled,
            BaseUrl = "https://api.deepseek.com",
            Model = "deepseek-chat",
        };

        return new AiMatchingService(
            new LocalCategoryRuleEngine(),
            client,
            new FakeConfigRepository(config),
            new FakeSettings(),
            new FakeCredentialStore(hasKey ? "sk-test" : null),
            NullLogger<AiMatchingService>.Instance);
    }

    private sealed class FakeAiClient(Func<AiFolderInput, AiClassificationItem?> factory) : IAiProviderClient
    {
        public List<IReadOnlyList<AiFolderInput>> Batches { get; } = [];

        public Task<AiClassificationResult> ClassifyAsync(
            AiProviderConfig config,
            string? apiKey,
            IReadOnlyList<AiFolderInput> folders,
            CancellationToken cancellationToken = default)
        {
            Batches.Add(folders);
            var items = folders
                .Select(factory)
                .Where(static item => item is not null)
                .Select(static item => item!)
                .ToList();
            return Task.FromResult(new AiClassificationResult(true, items, null, false));
        }

        public Task<AiConnectionTestResult> TestConnectionAsync(
            AiProviderConfig config,
            string? apiKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiConnectionTestResult(true, "ok"));
    }

    private sealed class FakeConfigRepository(AiProviderConfig config) : IAiProviderConfigRepository
    {
        public Task<IReadOnlyList<AiProviderConfig>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AiProviderConfig>>([config]);

        public Task<AiProviderConfig?> GetAsync(string providerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AiProviderConfig?>(config);

        public Task SaveAsync(AiProviderConfig value, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeSettings : IAppSettingsRepository
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(AiProviderCatalog.DeepSeekId);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeCredentialStore(string? secret) : ICredentialStore
    {
        public bool HasSecret(string key) => !string.IsNullOrEmpty(secret);

        public string? GetSecret(string key) => secret;

        public void SetSecret(string key, string? value)
        {
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        public string? Authorization { get; private set; }

        public string ResponseJson { get; set; } = "{}";

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            RequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(ResponseJson, Encoding.UTF8, "application/json"),
            };
        }
    }
}