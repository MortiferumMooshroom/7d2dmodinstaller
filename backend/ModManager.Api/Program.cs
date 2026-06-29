using System.Net;
using ModManager.Api.Models;
using ModManager.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://127.0.0.1:17891");

static SocketsHttpHandler CreateHandler() => new()
{
    UseProxy = false,
    ConnectTimeout = TimeSpan.FromSeconds(15),
    AutomaticDecompression = DecompressionMethods.All
};

builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<GamePathService>();
builder.Services.AddSingleton<ModRegistryService>();
builder.Services.AddSingleton<FavoritesService>();
builder.Services.AddSingleton<InstalledModsService>();
builder.Services.AddSingleton<DownloadJobService>();
builder.Services.AddSingleton<ModCacheService>();
builder.Services.AddSingleton<CatalogSyncService>();
static void ConfigureModsApiClient(HttpClient client, TimeSpan timeout)
{
    client.BaseAddress = new Uri("https://api.7daystodiemods.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("7D2D-ModManager/1.0");
    client.Timeout = timeout;
}

builder.Services.AddHttpClient<SevenDaysModsApiClient>(client =>
    ConfigureModsApiClient(client, TimeSpan.FromSeconds(120)))
    .ConfigurePrimaryHttpMessageHandler(CreateHandler);
builder.Services.AddHttpClient("7dmods-install", client =>
    ConfigureModsApiClient(client, TimeSpan.FromMinutes(5)))
    .ConfigurePrimaryHttpMessageHandler(CreateHandler);
builder.Services.AddHttpClient("downloads", client =>
{
    client.Timeout = TimeSpan.FromMinutes(30);
}).ConfigurePrimaryHttpMessageHandler(CreateHandler);
builder.Services.AddHttpClient("upstream", client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
}).ConfigurePrimaryHttpMessageHandler(CreateHandler);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/settings", (SettingsService settings) => settings.Get());

app.MapPut("/api/settings", (AppSettings request, SettingsService settings) =>
{
    if (!string.IsNullOrWhiteSpace(request.GamePath) && !Directory.Exists(request.GamePath.Trim()))
    {
        return Results.BadRequest(new { error = "Папка не существует. Проверьте путь или выберите другую." });
    }

    var updated = settings.Update(request);
    string? warning = null;

    if (!string.IsNullOrWhiteSpace(updated.GamePath) && !GamePathService.IsValidGamePath(updated.GamePath))
    {
        warning = "Папка сохранена, но 7DaysToDie.exe не найден — проверьте путь.";
    }

    return Results.Ok(updated with { PathWarning = warning });
});

app.MapGet("/api/game-path/detect", (GamePathService gamePath) => gamePath.Detect());

app.MapGet("/api/metadata", async (SevenDaysModsApiClient api, CancellationToken ct) =>
    Results.Ok(await api.GetMetadataAsync(ct)));

app.MapGet("/api/mods-direct", async (IHttpClientFactory httpFactory, CancellationToken ct) =>
{
    var client = httpFactory.CreateClient("upstream");
    var json = await client.GetStringAsync(
        "https://api.7daystodiemods.com/v1/mods?page=1&limit=24&game_version=v3",
        ct);
    return Results.Content(json, "application/json; charset=utf-8");
});

app.MapGet("/api/mods", async (
    string? q,
    string? gameVersion,
    int? page,
    int? limit,
    SevenDaysModsApiClient api,
    ModCacheService cache,
    CatalogSyncService catalogSync,
    SettingsService settings,
    CancellationToken ct) =>
{
    var version = string.IsNullOrWhiteSpace(gameVersion) ? settings.Get().GameVersionFilter : gameVersion;
    var pageNum = page ?? 1;
    var limitNum = Math.Clamp(limit ?? 24, 1, 48);

    if (string.IsNullOrWhiteSpace(q))
    {
        var localJson = catalogSync.TryGetLocalPageJson(version, pageNum, limitNum);
        if (localJson is not null)
            return Results.Content(localJson, "application/json; charset=utf-8");
    }

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(90));

    var cacheKey = $"{q}|{version}|{pageNum}|{limitNum}";

    var json = await cache.GetOrFetchJsonAsync(
        cacheKey,
        () => api.GetModsRawJsonAsync(q, version, pageNum, limitNum, timeout.Token),
        timeout.Token);

    return Results.Content(json, "application/json; charset=utf-8");
});

app.MapGet("/api/catalog/sync/info", (string? gameVersion, CatalogSyncService catalogSync, SettingsService settings) =>
{
    var version = string.IsNullOrWhiteSpace(gameVersion) ? settings.Get().GameVersionFilter : gameVersion;
    var info = catalogSync.GetSyncInfo(version);
    return info is null ? Results.Ok(new { synced = false }) : Results.Ok(info with { InProgress = false });
});

app.MapPost("/api/catalog/sync", (StartCatalogSyncRequest? request, CatalogSyncService catalogSync, SettingsService settings) =>
{
    var version = request?.GameVersion ?? settings.Get().GameVersionFilter;
    var jobId = catalogSync.StartSync(version);
    return Results.Ok(new { jobId, gameVersion = version });
});

app.MapGet("/api/catalog/sync/{jobId}", (string jobId, CatalogSyncService catalogSync) =>
{
    var job = catalogSync.GetJob(jobId);
    return job is null ? Results.NotFound() : Results.Ok(job);
});

app.MapGet("/api/mods/{slug}", async (string slug, SevenDaysModsApiClient api, CancellationToken ct) =>
{
    var mod = await api.GetModAsync(slug, ct);
    return Results.Ok(mod);
});

app.MapPost("/api/mods/install", (InstallModRequest request, DownloadJobService jobs) =>
{
    if (string.IsNullOrWhiteSpace(request.Slug))
        return Results.BadRequest(new { error = "Slug is required." });

    var fileIds = request.FileIds?
        .Where(id => !string.IsNullOrWhiteSpace(id))
        .Distinct(StringComparer.Ordinal)
        .ToList();

    if (fileIds is null or { Count: 0 })
    {
        if (string.IsNullOrWhiteSpace(request.FileId))
            return Results.BadRequest(new { error = "FileId or FileIds is required." });

        fileIds = [request.FileId];
    }

    try
    {
        var jobId = jobs.StartInstall(request.Slug, fileIds);
        return Results.Ok(new { jobId, fileCount = fileIds.Count });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/downloads/{jobId}", (string jobId, DownloadJobService jobs) =>
{
    var job = jobs.GetJob(jobId);
    return job is null ? Results.NotFound() : Results.Ok(job);
});

app.MapGet("/api/installed", async (bool? enrich, InstalledModsService installed, CancellationToken ct) =>
    Results.Ok(await installed.GetAllAsync(enrich ?? false, ct)));

app.MapGet("/api/installed/{folderName}/icon", (string folderName, bool? enabled, InstalledModsService installed) =>
{
    var iconPath = installed.GetIconFilePath(folderName, enabled ?? true);
    if (iconPath is null || !File.Exists(iconPath))
        return Results.NotFound();

    var contentType = Path.GetExtension(iconPath).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/png"
    };

    return Results.File(iconPath, contentType);
});

app.MapPost("/api/installed/{folderName}/disable", (string folderName, InstalledModsService installed) =>
{
    try
    {
        installed.DisableMod(folderName);
        return Results.Ok(new { success = true });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/api/installed/{folderName}/enable", (string folderName, InstalledModsService installed) =>
{
    try
    {
        installed.EnableMod(folderName);
        return Results.Ok(new { success = true });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPut("/api/installed/{folderName}/catalog", async (
    string folderName,
    LinkCatalogRequest request,
    InstalledModsService installed,
    CancellationToken ct) =>
{
    try
    {
        var mod = await installed.LinkToCatalogAsync(folderName, request.Slug, ct);
        return Results.Ok(mod);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapDelete("/api/installed/{folderName}/catalog", (string folderName, InstalledModsService installed) =>
{
    try
    {
        return Results.Ok(installed.UnlinkFromCatalog(folderName));
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/installed/{folderName}/catalog/suggestions", async (
    string folderName,
    InstalledModsService installed,
    CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await installed.GetCatalogSuggestionsAsync(folderName, ct));
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/api/installed/link-all", async (InstalledModsService installed, CancellationToken ct) =>
{
    try
    {
        var linked = await installed.AutoLinkAllAsync(ct);
        return Results.Ok(new { linked });
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/favorites", (FavoritesService favorites) => Results.Ok(favorites.GetAll()));

app.MapGet("/api/favorites/{slug}", (string slug, FavoritesService favorites) =>
    favorites.Contains(slug) ? Results.Ok(new { favorited = true }) : Results.Ok(new { favorited = false }));

app.MapPost("/api/favorites", async (
    AddFavoriteRequest request,
    FavoritesService favorites,
    SevenDaysModsApiClient api,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Slug))
        return Results.BadRequest(new { error = "Slug is required." });

    try
    {
        var slug = request.Slug.Trim();
        string title = request.Title ?? slug;
        string? thumbnail = request.ThumbnailUrl;
        string? fileId = request.FileId;

        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(fileId))
        {
            var mod = await api.GetModAsync(slug, ct);
            title = mod.Title;
            thumbnail ??= mod.Thumbnail?.Url ?? mod.FeaturedImage?.Url;
            fileId ??= mod.ModFiles.FirstOrDefault()?.Id;
        }

        var entry = favorites.Add(new FavoriteEntry(slug, title, thumbnail, fileId, DateTime.UtcNow));
        return Results.Ok(entry);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapDelete("/api/favorites/{slug}", (string slug, FavoritesService favorites) =>
{
    if (!favorites.Remove(slug))
        return Results.NotFound(new { error = "Not in favorites." });

    return Results.Ok(new { success = true });
});

app.MapPost("/api/favorites/remove", (RemoveFavoritesRequest request, FavoritesService favorites) =>
{
    var removed = favorites.RemoveMany(request.Slugs ?? Array.Empty<string>());
    return Results.Ok(new { removed });
});

app.Run();
