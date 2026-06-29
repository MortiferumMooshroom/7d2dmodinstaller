using System.Net.Http.Json;
using System.Text.Json;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class SevenDaysModsApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly HttpClient _installHttp;

    public SevenDaysModsApiClient(HttpClient http, IHttpClientFactory httpClientFactory)
    {
        _http = http;
        _installHttp = httpClientFactory.CreateClient("7dmods-install");
    }

    public async Task<MetadataResponse> GetMetadataAsync(CancellationToken ct = default)
    {
        var doc = await _http.GetFromJsonAsync<JsonElement>("/v1/metadata", JsonOptions, ct);
        return new MetadataResponse(
            ReadArray(doc, "game_versions", ReadGameVersion),
            ReadArray(doc, "categories", ReadCategory));
    }

    public async Task<string> GetModsRawJsonAsync(
        string? query,
        string? gameVersion,
        int page,
        int limit,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"page={page}",
            $"limit={limit}"
        };

        if (!string.IsNullOrWhiteSpace(query))
            queryParams.Add($"q={Uri.EscapeDataString(query)}");

        if (!string.IsNullOrWhiteSpace(gameVersion))
            queryParams.Add($"game_version={Uri.EscapeDataString(gameVersion)}");

        using var response = await _http.GetAsync($"/v1/mods?{string.Join('&', queryParams)}", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<ModListResponse> ListModsAsync(
        string? query,
        string? gameVersion,
        int page,
        int limit,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"page={page}",
            $"limit={limit}"
        };

        if (!string.IsNullOrWhiteSpace(query))
            queryParams.Add($"q={Uri.EscapeDataString(query)}");

        if (!string.IsNullOrWhiteSpace(gameVersion))
            queryParams.Add($"game_version={Uri.EscapeDataString(gameVersion)}");

        var doc = await _http.GetFromJsonAsync<JsonElement>(
            $"/v1/mods?{string.Join('&', queryParams)}",
            JsonOptions,
            ct);

        var items = ReadArray(doc, "items", ReadModListItem);
        var total = doc.TryGetProperty("total", out var totalProp) ? totalProp.GetInt32() : items.Count;
        var responsePage = doc.TryGetProperty("page", out var pageProp) ? pageProp.GetInt32() : page;
        var responseLimit = doc.TryGetProperty("limit", out var limitProp) ? limitProp.GetInt32() : limit;

        return new ModListResponse(items, total, responsePage, responseLimit);
    }

    public async Task<ModDetail> GetModAsync(string slug, CancellationToken ct = default)
    {
        var doc = await _http.GetFromJsonAsync<JsonElement>($"/v1/mods/{slug}", JsonOptions, ct);
        return ReadModDetail(doc);
    }

    public async Task<(string Token, int WaitMs)> RequestDownloadAsync(
        string modId,
        string fileId,
        CancellationToken ct = default)
    {
        using var response = await _installHttp.PostAsJsonAsync(
            $"/v1/mods/{modId}/files/{fileId}/download",
            new { },
            ct);

        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<DownloadTokenResponse>(JsonOptions, ct)
            ?? throw new InvalidOperationException("Empty download token response.");

        return (payload.Token, payload.WaitMs);
    }

    public async Task<string> ClaimDownloadAsync(string token, CancellationToken ct = default)
    {
        var payload = await _installHttp.GetFromJsonAsync<DownloadUrlResponse>(
            $"/v1/mods/downloads/{token}",
            JsonOptions,
            ct) ?? throw new InvalidOperationException("Empty download URL response.");

        return payload.Url;
    }

    private static ModListItem ReadModListItem(JsonElement item) => new(
        item.GetProperty("id").GetString()!,
        item.GetProperty("slug").GetString()!,
        item.GetProperty("title").GetString()!,
        item.TryGetProperty("summary", out var summary) ? summary.GetString() : null,
        item.TryGetProperty("thumbnail", out var thumb) && thumb.ValueKind != JsonValueKind.Null
            ? ReadThumbnail(thumb)
            : null,
        ReadArray(item, "categories", ReadCategory),
        item.TryGetProperty("server_side", out var serverSide) && serverSide.ValueKind != JsonValueKind.Null
            ? ReadServerSide(serverSide)
            : null,
        ReadArray(item, "game_versions", ReadGameVersion),
        item.TryGetProperty("current_version", out var version) ? version.GetString() : null,
        ReadAuthor(item.GetProperty("author")),
        item.TryGetProperty("favorite_count", out var fav) ? fav.GetInt32() : 0,
        item.TryGetProperty("view_count", out var views) ? views.GetInt32() : 0,
        item.TryGetProperty("download_count", out var downloads) ? downloads.GetInt32() : 0,
        item.TryGetProperty("download_source", out var source) ? source.GetString() : null,
        item.TryGetProperty("total_file_size", out var size) ? size.GetInt64() : null);

    private static ModDetail ReadModDetail(JsonElement item) => new(
        item.GetProperty("id").GetString()!,
        item.GetProperty("slug").GetString()!,
        item.GetProperty("title").GetString()!,
        item.TryGetProperty("summary", out var summary) ? summary.GetString() : null,
        item.TryGetProperty("description", out var description) ? description.GetString() : null,
        ReadArray(item, "categories", ReadCategory),
        ReadArray(item, "game_versions", ReadGameVersion),
        item.TryGetProperty("server_side", out var serverSide) && serverSide.ValueKind != JsonValueKind.Null
            ? ReadServerSide(serverSide)
            : null,
        item.TryGetProperty("thumbnail", out var thumb) && thumb.ValueKind != JsonValueKind.Null
            ? ReadThumbnail(thumb)
            : null,
        item.TryGetProperty("featured_image", out var featured) && featured.ValueKind != JsonValueKind.Null
            ? ReadThumbnail(featured)
            : null,
        ReadArray(item, "mod_files", ReadModFile),
        ReadArray(item, "external_links", ReadExternalLink),
        item.TryGetProperty("current_version", out var currentVersion) && currentVersion.ValueKind == JsonValueKind.Object
            ? ReadVersionInfo(currentVersion)
            : null,
        ReadArray(item, "version_history", ReadVersionInfo),
        item.TryGetProperty("download_instructions", out var instructions) ? instructions.GetString() : null,
        item.TryGetProperty("download_count", out var downloads) ? downloads.GetInt32() : 0,
        item.TryGetProperty("view_count", out var views) ? views.GetInt32() : 0,
        ReadAuthor(item.GetProperty("author")));

    private static ModFileInfo ReadModFile(JsonElement file) => new(
        file.GetProperty("id").GetString()!,
        file.GetProperty("filename").GetString()!,
        file.TryGetProperty("size", out var size) ? size.GetInt64() : 0,
        file.TryGetProperty("label", out var label) ? label.GetString() : null,
        file.TryGetProperty("description", out var description) ? description.GetString() : null,
        file.TryGetProperty("mod_version", out var version) ? version.GetString() : null,
        file.TryGetProperty("file_type", out var fileType) ? fileType.GetString() ?? "main" : "main",
        file.TryGetProperty("scan_status", out var scan) ? scan.GetString() ?? "unknown" : "unknown");

    private static ExternalLinkInfo ReadExternalLink(JsonElement link) => new(
        link.GetProperty("id").GetString()!,
        link.GetProperty("url").GetString()!,
        link.TryGetProperty("label", out var label) ? label.GetString() : null,
        link.TryGetProperty("mod_version", out var version) ? version.GetString() : null);

    private static VersionInfo ReadVersionInfo(JsonElement version) => new(
        version.GetProperty("id").GetString()!,
        version.GetProperty("version").GetString()!,
        version.TryGetProperty("changelog", out var changelog) ? changelog.GetString() : null);

    private static CategoryRef ReadCategory(JsonElement category) => new(
        category.GetProperty("id").GetString()!,
        category.GetProperty("slug").GetString()!,
        category.GetProperty("name").GetString()!,
        category.TryGetProperty("icon", out var icon) ? icon.GetString() : null);

    private static GameVersionRef ReadGameVersion(JsonElement version) => new(
        version.GetProperty("id").GetString()!,
        version.GetProperty("slug").GetString()!,
        version.GetProperty("name").GetString()!);

    private static ServerSideRef ReadServerSide(JsonElement serverSide) => new(
        serverSide.GetProperty("id").GetString()!,
        serverSide.GetProperty("slug").GetString()!,
        serverSide.GetProperty("name").GetString()!);

    private static AuthorRef ReadAuthor(JsonElement author) => new(
        author.GetProperty("id").GetString()!,
        author.GetProperty("username").GetString()!,
        author.GetProperty("display_name").GetString()!,
        author.TryGetProperty("is_verified", out var verified) && verified.GetBoolean(),
        author.TryGetProperty("is_premium", out var premium) && premium.GetBoolean());

    private static Thumbnail ReadThumbnail(JsonElement thumb) => new(
        thumb.GetProperty("id").GetString()!,
        thumb.GetProperty("url").GetString()!,
        thumb.TryGetProperty("blurhash", out var blur) ? blur.GetString() : null);

    private static IReadOnlyList<T> ReadArray<T>(JsonElement parent, string name, Func<JsonElement, T> reader)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<T>();

        return array.EnumerateArray().Select(reader).ToList();
    }
}
