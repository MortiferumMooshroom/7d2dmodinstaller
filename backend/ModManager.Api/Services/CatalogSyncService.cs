using System.Collections.Concurrent;
using System.Text.Json;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class CatalogSyncService
{
    private const int SyncPageLimit = 24;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly ConcurrentDictionary<string, CatalogSyncJobStatus> _jobs = new();
    private readonly SevenDaysModsApiClient _apiClient;
    private readonly ILogger<CatalogSyncService> _logger;
    private readonly string _catalogRoot;

    public CatalogSyncService(SevenDaysModsApiClient apiClient, ILogger<CatalogSyncService> logger)
    {
        _apiClient = apiClient;
        _logger = logger;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _catalogRoot = Path.Combine(appData, "7d2d-mod-manager", "catalog");
        Directory.CreateDirectory(_catalogRoot);
    }

    public CatalogSyncJobStatus? GetJob(string jobId) =>
        _jobs.TryGetValue(jobId, out var job) ? job : null;

    public CatalogSyncInfo? GetSyncInfo(string? gameVersion)
    {
        var versionKey = NormalizeVersionKey(gameVersion);
        var metaPath = GetMetaPath(versionKey);
        if (!File.Exists(metaPath))
            return null;

        try
        {
            var meta = JsonSerializer.Deserialize<CatalogSyncMeta>(File.ReadAllText(metaPath), JsonOptions);
            if (meta is null)
                return null;

            return new CatalogSyncInfo(
                meta.GameVersion,
                meta.TotalPages,
                meta.TotalMods,
                meta.Limit,
                meta.SyncedAt,
                false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read catalog sync meta for {Version}", versionKey);
            return null;
        }
    }

    public string? TryGetLocalPageJson(string? gameVersion, int page, int limit)
    {
        if (page < 1 || limit < 1)
            return null;

        var versionKey = NormalizeVersionKey(gameVersion);
        var meta = ReadMeta(versionKey);
        if (meta is null || page > meta.TotalPages || meta.Limit != limit)
            return null;

        var pagePath = GetPagePath(versionKey, page);
        if (!File.Exists(pagePath))
            return null;

        try
        {
            return File.ReadAllText(pagePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read local catalog page {Page} for {Version}", page, versionKey);
            return null;
        }
    }

    public string StartSync(string? gameVersion)
    {
        var versionKey = NormalizeVersionKey(gameVersion);
        var jobId = Guid.NewGuid().ToString("N");

        _jobs[jobId] = new CatalogSyncJobStatus(
            jobId,
            "queued",
            0,
            "Ожидание синхронизации...",
            null,
            versionKey,
            0,
            0,
            0,
            null);

        _ = Task.Run(() => RunSyncAsync(jobId, versionKey, gameVersion));
        return jobId;
    }

    private async Task RunSyncAsync(string jobId, string versionKey, string? gameVersion)
    {
        var versionDir = GetVersionDir(versionKey);
        var pagesDir = Path.Combine(versionDir, "pages");
        var tempDir = Path.Combine(versionDir, ".sync-tmp");

        try
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);

            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "pages"));

            Update(jobId, "running", 2, "Загрузка первой страницы...", 0, 0, 0);

            var apiVersion = string.IsNullOrWhiteSpace(gameVersion) ? null : gameVersion;
            var firstPageJson = await _apiClient.GetModsRawJsonAsync(null, apiVersion, 1, SyncPageLimit);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "pages", "1.json"), firstPageJson);

            using var firstDoc = JsonDocument.Parse(firstPageJson);
            var root = firstDoc.RootElement;
            var total = root.TryGetProperty("total", out var totalProp) ? totalProp.GetInt32() : 0;
            var totalPages = total > 0
                ? (int)Math.Ceiling(total / (double)SyncPageLimit)
                : 1;

            Update(jobId, "running", 5, $"Синхронизация: 1 / {totalPages} страниц", 1, totalPages, total);

            for (var page = 2; page <= totalPages; page++)
            {
                var progress = 5 + (int)((page - 1) * 90.0 / totalPages);
                Update(jobId, "running", progress, $"Синхронизация: {page} / {totalPages} страниц", page, totalPages, total);

                var json = await _apiClient.GetModsRawJsonAsync(null, apiVersion, page, SyncPageLimit);
                await File.WriteAllTextAsync(Path.Combine(tempDir, "pages", $"{page}.json"), json);

                await Task.Delay(250);
            }

            var meta = new CatalogSyncMeta(
                versionKey,
                apiVersion,
                total,
                totalPages,
                SyncPageLimit,
                DateTime.UtcNow);

            await File.WriteAllTextAsync(
                Path.Combine(tempDir, "meta.json"),
                JsonSerializer.Serialize(meta, JsonOptions));

            if (Directory.Exists(versionDir))
                Directory.Delete(versionDir, true);

            Directory.Move(tempDir, versionDir);

            Update(
                jobId,
                "completed",
                100,
                $"Готово: {totalPages} стр., {total} модов",
                totalPages,
                totalPages,
                total,
                DateTime.UtcNow);

            _logger.LogInformation(
                "Catalog sync completed for {Version}: {Pages} pages, {Total} mods",
                versionKey,
                totalPages,
                total);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Catalog sync job {JobId} failed", jobId);
            Update(jobId, "failed", 0, "Синхронизация не удалась", 0, 0, 0, null, ex.Message);

            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
            catch
            {
                // ignore cleanup errors
            }
        }
    }

    private void Update(
        string jobId,
        string state,
        int progress,
        string message,
        int currentPage,
        int totalPages,
        int totalMods,
        DateTime? completedAt = null,
        string? error = null)
    {
        var versionKey = _jobs.TryGetValue(jobId, out var existing) ? existing.GameVersion : "v3";
        _jobs[jobId] = new CatalogSyncJobStatus(
            jobId,
            state,
            progress,
            message,
            error,
            versionKey,
            currentPage,
            totalPages,
            totalMods,
            completedAt);
    }

    private CatalogSyncMeta? ReadMeta(string versionKey)
    {
        var metaPath = GetMetaPath(versionKey);
        if (!File.Exists(metaPath))
            return null;

        try
        {
            return JsonSerializer.Deserialize<CatalogSyncMeta>(File.ReadAllText(metaPath), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeVersionKey(string? gameVersion) =>
        string.IsNullOrWhiteSpace(gameVersion) ? "all" : gameVersion.Trim().ToLowerInvariant();

    private string GetVersionDir(string versionKey) =>
        Path.Combine(_catalogRoot, versionKey);

    private string GetMetaPath(string versionKey) =>
        Path.Combine(GetVersionDir(versionKey), "meta.json");

    private string GetPagePath(string versionKey, int page) =>
        Path.Combine(GetVersionDir(versionKey), "pages", $"{page}.json");

    private sealed record CatalogSyncMeta(
        string VersionKey,
        string? GameVersion,
        int TotalMods,
        int TotalPages,
        int Limit,
        DateTime SyncedAt);
}
