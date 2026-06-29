using System.Text.Json.Serialization;

namespace ModManager.Api.Models;

public sealed record ModListResponse(
    IReadOnlyList<ModListItem> Items,
    int Total,
    int Page,
    int Limit);

public sealed record ModListItem(
    string Id,
    string Slug,
    string Title,
    string? Summary,
    Thumbnail? Thumbnail,
    IReadOnlyList<CategoryRef> Categories,
    ServerSideRef? ServerSide,
    IReadOnlyList<GameVersionRef> GameVersions,
    string? CurrentVersion,
    AuthorRef Author,
    int FavoriteCount,
    int ViewCount,
    int DownloadCount,
    string? DownloadSource,
    long? TotalFileSize);

public sealed record ModDetail(
    string Id,
    string Slug,
    string Title,
    string? Summary,
    string? Description,
    IReadOnlyList<CategoryRef> Categories,
    IReadOnlyList<GameVersionRef> GameVersions,
    ServerSideRef? ServerSide,
    Thumbnail? Thumbnail,
    Thumbnail? FeaturedImage,
    IReadOnlyList<ModFileInfo> ModFiles,
    IReadOnlyList<ExternalLinkInfo> ExternalLinks,
    VersionInfo? CurrentVersion,
    IReadOnlyList<VersionInfo> VersionHistory,
    string? DownloadInstructions,
    int DownloadCount,
    int ViewCount,
    AuthorRef Author);

public sealed record ModFileInfo(
    string Id,
    string Filename,
    long Size,
    string? Label,
    string? Description,
    string? ModVersion,
    string FileType,
    string ScanStatus);

public sealed record ExternalLinkInfo(
    string Id,
    string Url,
    string? Label,
    string? ModVersion);

public sealed record VersionInfo(
    string Id,
    string Version,
    string? Changelog);

public sealed record CategoryRef(string Id, string Slug, string Name, string? Icon);

public sealed record GameVersionRef(string Id, string Slug, string Name);

public sealed record ServerSideRef(string Id, string Slug, string Name);

public sealed record AuthorRef(
    string Id,
    string Username,
    string DisplayName,
    bool IsVerified,
    bool IsPremium);

public sealed record Thumbnail(string Id, string Url, string? Blurhash);

public sealed record MetadataResponse(
    IReadOnlyList<GameVersionRef> GameVersions,
    IReadOnlyList<CategoryRef> Categories);

public sealed record DownloadTokenResponse(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("wait_ms")] int WaitMs);

public sealed record DownloadUrlResponse(
    [property: JsonPropertyName("url")] string Url);

public sealed record InstallModRequest(string Slug, string? FileId, IReadOnlyList<string>? FileIds);

public sealed record DownloadJobStatus(
    string JobId,
    string State,
    int Progress,
    string Message,
    string? Error,
    InstalledModInfo? Result,
    int? FileIndex = null,
    int? FileCount = null,
    IReadOnlyList<InstalledModInfo>? Results = null);

public sealed record InstalledModInfo(
    string ModName,
    string InstallPath,
    long BytesDownloaded);

public sealed record AppSettings(
    string? GamePath,
    string GameVersionFilter,
    string? PathWarning = null);

public sealed record DetectGamePathResponse(
    bool Found,
    string? Path,
    string? ModsPath);

public sealed record InstalledModDetail(
    string FolderName,
    string Path,
    bool Enabled,
    bool HasModInfo,
    string DisplayName,
    string? InstalledVersion,
    string? ModAuthor,
    string? ModDescription,
    long SizeBytes,
    DateTime InstalledAt,
    string? CatalogId,
    string? CatalogSlug,
    string? CatalogTitle,
    string? ThumbnailUrl,
    string? LatestVersion,
    string UpdateStatus,
    bool CatalogLinked,
    string RegistrySource);

public sealed record LinkCatalogRequest(string Slug);

public sealed record FavoriteEntry(
    string Slug,
    string Title,
    string? ThumbnailUrl,
    string? FileId,
    DateTime? AddedAt);

public sealed record AddFavoriteRequest(
    string Slug,
    string? Title,
    string? ThumbnailUrl,
    string? FileId);

public sealed record RemoveFavoritesRequest(IReadOnlyList<string> Slugs);

public sealed record CatalogSyncJobStatus(
    string JobId,
    string State,
    int Progress,
    string Message,
    string? Error,
    string GameVersion,
    int CurrentPage,
    int TotalPages,
    int TotalMods,
    DateTime? CompletedAt);

public sealed record CatalogSyncInfo(
    string GameVersion,
    int TotalPages,
    int TotalMods,
    int Limit,
    DateTime SyncedAt,
    bool InProgress);

public sealed record StartCatalogSyncRequest(string? GameVersion);
