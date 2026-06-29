using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class InstalledModsService
{
    private static readonly string[] IconFileNames =
    [
        "icon.png", "Icon.png", "modicon.png", "ModIcon.png", "logo.png", "Logo.png"
    ];

    private readonly SettingsService _settings;
    private readonly ModRegistryService _registry;
    private readonly SevenDaysModsApiClient _apiClient;
    private readonly ILogger<InstalledModsService> _logger;

    public InstalledModsService(
        SettingsService settings,
        ModRegistryService registry,
        SevenDaysModsApiClient apiClient,
        ILogger<InstalledModsService> logger)
    {
        _settings = settings;
        _registry = registry;
        _apiClient = apiClient;
        _logger = logger;
    }

    public string? GetDisabledModsPath()
    {
        var modsPath = _settings.GetModsPath();
        if (modsPath is null)
            return null;

        return Path.Combine(Path.GetDirectoryName(modsPath)!, "DisabledMods");
    }

    public async Task<IReadOnlyList<InstalledModDetail>> GetAllAsync(bool enrichCatalog = false, CancellationToken ct = default)
    {
        var modsPath = _settings.GetModsPath();
        if (modsPath is null || !Directory.Exists(modsPath))
            return Array.Empty<InstalledModDetail>();

        var disabledPath = GetDisabledModsPath();
        var results = new List<InstalledModDetail>();

        if (Directory.Exists(disabledPath))
        {
            foreach (var path in Directory.EnumerateDirectories(disabledPath))
            {
                var folderName = Path.GetFileName(path);
                if (ShouldSkipFolder(folderName))
                    continue;

                results.Add(BuildDetail(path, folderName, enabled: false));
            }
        }

        foreach (var path in Directory.EnumerateDirectories(modsPath))
        {
            var folderName = Path.GetFileName(path);
            if (ShouldSkipFolder(folderName))
                continue;

            results.Add(BuildDetail(path, folderName, enabled: true));
        }

        if (!enrichCatalog || results.Count == 0)
            return results.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

        using var enrichTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        enrichTimeout.CancelAfter(TimeSpan.FromSeconds(45));

        using var gate = new SemaphoreSlim(2, 2);
        var enriched = new InstalledModDetail[results.Count];
        var tasks = results.Select(async (mod, index) =>
        {
            await gate.WaitAsync(enrichTimeout.Token);
            try
            {
                enriched[index] = await EnrichWithCatalogAsync(mod, allowSearch: true, enrichTimeout.Token);
            }
            catch
            {
                enriched[index] = mod with { ThumbnailUrl = ResolveThumbnailUrl(mod) };
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);

        return enriched.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void DisableMod(string folderName)
    {
        var (source, target) = GetMovePaths(folderName, toDisabled: true);
        EnsureSafeFolderName(folderName);

        if (!Directory.Exists(source))
            throw new InvalidOperationException($"Mod folder not found: {folderName}");

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (Directory.Exists(target))
            throw new InvalidOperationException($"Disabled folder already exists: {folderName}");

        Directory.Move(source, target);
    }

    public void EnableMod(string folderName)
    {
        var (source, target) = GetMovePaths(folderName, toDisabled: false);
        EnsureSafeFolderName(folderName);

        if (!Directory.Exists(source))
            throw new InvalidOperationException($"Disabled mod not found: {folderName}");

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (Directory.Exists(target))
            throw new InvalidOperationException($"Mod folder already exists in Mods: {folderName}");

        Directory.Move(source, target);
    }

    public string? GetIconFilePath(string folderName, bool enabled)
    {
        EnsureSafeFolderName(folderName);

        var modsPath = _settings.GetModsPath();
        if (modsPath is null)
            return null;

        var disabledPath = GetDisabledModsPath();
        var modPath = enabled
            ? Path.Combine(modsPath, folderName)
            : disabledPath is not null ? Path.Combine(disabledPath, folderName) : null;

        return modPath is not null && Directory.Exists(modPath) ? FindLocalIcon(modPath) : null;
    }

    public async Task<InstalledModDetail> LinkToCatalogAsync(string folderName, string slug, CancellationToken ct = default)
    {
        EnsureSafeFolderName(folderName);
        slug = slug.Trim();
        if (string.IsNullOrWhiteSpace(slug))
            throw new InvalidOperationException("Catalog slug is required.");

        var mod = FindLocalMod(folderName)
            ?? throw new InvalidOperationException($"Mod folder not found: {folderName}");

        var catalog = await _apiClient.GetModAsync(slug, ct);
        PersistCatalogLink(mod, catalog.Slug, catalog.Id, catalog.Title, catalog.CurrentVersion?.Version, "manual");

        var linked = mod with
        {
            CatalogId = catalog.Id,
            CatalogSlug = catalog.Slug,
            CatalogTitle = catalog.Title,
            CatalogLinked = true,
            RegistrySource = "manual"
        };

        return await EnrichWithCatalogAsync(linked, allowSearch: false, ct);
    }

    public InstalledModDetail UnlinkFromCatalog(string folderName)
    {
        EnsureSafeFolderName(folderName);
        var mod = FindLocalMod(folderName)
            ?? throw new InvalidOperationException($"Mod folder not found: {folderName}");

        _registry.Remove(folderName);

        return mod with
        {
            CatalogId = null,
            CatalogSlug = null,
            CatalogTitle = null,
            CatalogLinked = false,
            RegistrySource = "none",
            LatestVersion = null,
            UpdateStatus = "unknown",
            ThumbnailUrl = ResolveThumbnailUrl(mod)
        };
    }

    public async Task<IReadOnlyList<ModListItem>> GetCatalogSuggestionsAsync(string folderName, CancellationToken ct = default)
    {
        var mod = FindLocalMod(folderName)
            ?? throw new InvalidOperationException($"Mod folder not found: {folderName}");

        return await SearchCatalogCandidatesAsync(mod.DisplayName, mod.FolderName, ct);
    }

    public async Task<int> AutoLinkAllAsync(CancellationToken ct = default)
    {
        var mods = await GetAllAsync(enrichCatalog: false, ct);
        var linked = 0;

        foreach (var mod in mods.Where(m => !m.CatalogLinked))
        {
            ct.ThrowIfCancellationRequested();
            var item = await TryFindCatalogListItemAsync(mod.DisplayName, mod.FolderName, ct);
            if (item is null)
                continue;

            PersistCatalogLink(mod, item.Slug, item.Id, item.Title, item.CurrentVersion, "auto");
            linked++;
        }

        return linked;
    }

    private InstalledModDetail? FindLocalMod(string folderName)
    {
        var modsPath = _settings.GetModsPath();
        if (modsPath is null)
            return null;

        var enabledPath = Path.Combine(modsPath, folderName);
        if (Directory.Exists(enabledPath))
            return BuildDetail(enabledPath, folderName, enabled: true);

        var disabledPath = GetDisabledModsPath();
        if (disabledPath is not null)
        {
            var archivedPath = Path.Combine(disabledPath, folderName);
            if (Directory.Exists(archivedPath))
                return BuildDetail(archivedPath, folderName, enabled: false);
        }

        return null;
    }

    private (string Source, string Target) GetMovePaths(string folderName, bool toDisabled)
    {
        var modsPath = _settings.GetModsPath()
            ?? throw new InvalidOperationException("Game path is not configured.");

        var disabledPath = GetDisabledModsPath()
            ?? throw new InvalidOperationException("Disabled mods path is unavailable.");

        Directory.CreateDirectory(disabledPath);

        return toDisabled
            ? (Path.Combine(modsPath, folderName), Path.Combine(disabledPath, folderName))
            : (Path.Combine(disabledPath, folderName), Path.Combine(modsPath, folderName));
    }

    private InstalledModDetail BuildDetail(string path, string folderName, bool enabled)
    {
        var modInfoPath = Path.Combine(path, "ModInfo.xml");
        var parsed = ModInfoParser.Parse(modInfoPath);
        var registry = _registry.Get(folderName);
        var localIcon = FindLocalIcon(path);

        return new InstalledModDetail(
            FolderName: folderName,
            Path: path,
            Enabled: enabled,
            HasModInfo: File.Exists(modInfoPath),
            DisplayName: parsed.Name ?? folderName,
            InstalledVersion: parsed.Version ?? registry?.InstalledVersion,
            ModAuthor: parsed.Author,
            ModDescription: parsed.Description,
            SizeBytes: GetDirectorySize(path),
            InstalledAt: registry?.InstalledAt ?? Directory.GetCreationTimeUtc(path),
            CatalogId: registry?.CatalogId,
            CatalogSlug: registry?.Slug,
            CatalogTitle: registry?.CatalogTitle,
            ThumbnailUrl: localIcon is not null
                ? BuildLocalIconUrl(folderName, enabled)
                : null,
            LatestVersion: registry?.CatalogVersion,
            UpdateStatus: "unknown",
            CatalogLinked: !string.IsNullOrWhiteSpace(registry?.Slug),
            RegistrySource: registry?.LinkSource ?? "none");
    }

    private async Task<InstalledModDetail> EnrichWithCatalogAsync(
        InstalledModDetail mod,
        bool allowSearch,
        CancellationToken ct)
    {
        try
        {
            ModListItem? listItem = null;
            ModDetail? catalog = null;

            if (!string.IsNullOrWhiteSpace(mod.CatalogSlug))
            {
                try
                {
                    catalog = await _apiClient.GetModAsync(mod.CatalogSlug, ct);
                }
                catch
                {
                    // fall back to search below
                }
            }

            if (catalog is null && allowSearch)
            {
                listItem = await TryFindCatalogListItemAsync(mod.DisplayName, mod.FolderName, ct);
                if (listItem is not null && !string.IsNullOrWhiteSpace(listItem.Slug))
                {
                    try
                    {
                        catalog = await _apiClient.GetModAsync(listItem.Slug, ct);
                    }
                    catch
                    {
                        // use list metadata only
                    }
                }
            }

            if (catalog is null && listItem is null)
            {
                return mod with
                {
                    UpdateStatus = "not-in-catalog",
                    CatalogLinked = mod.CatalogLinked,
                    ThumbnailUrl = ResolveThumbnailUrl(mod)
                };
            }

            var latestVersion = catalog?.CurrentVersion?.Version ?? listItem?.CurrentVersion;
            var slug = catalog?.Slug ?? listItem?.Slug ?? mod.CatalogSlug;
            var catalogId = catalog?.Id ?? listItem?.Id ?? mod.CatalogId;
            var title = catalog?.Title ?? listItem?.Title ?? mod.CatalogTitle;
            var thumbnail = catalog?.Thumbnail?.Url
                ?? catalog?.FeaturedImage?.Url
                ?? listItem?.Thumbnail?.Url
                ?? mod.ThumbnailUrl;
            var updateStatus = CompareVersions(mod.InstalledVersion, latestVersion);

            if (!string.IsNullOrWhiteSpace(slug))
            {
                PersistCatalogLink(
                    mod,
                    slug,
                    catalogId,
                    title,
                    latestVersion,
                    mod.CatalogLinked ? (mod.RegistrySource == "none" ? "auto" : mod.RegistrySource) : "auto");
            }

            var linked = _registry.Get(mod.FolderName);

            return mod with
            {
                CatalogId = catalogId ?? linked?.CatalogId,
                CatalogSlug = slug,
                CatalogTitle = title,
                ThumbnailUrl = thumbnail ?? ResolveThumbnailUrl(mod),
                LatestVersion = latestVersion,
                UpdateStatus = updateStatus,
                CatalogLinked = linked is not null,
                RegistrySource = linked?.LinkSource ?? "none"
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enrich installed mod {FolderName}", mod.FolderName);
            return mod with
            {
                ThumbnailUrl = ResolveThumbnailUrl(mod),
                UpdateStatus = "unknown"
            };
        }
    }

    private void PersistCatalogLink(
        InstalledModDetail mod,
        string slug,
        string? catalogId,
        string? title,
        string? latestVersion,
        string linkSource)
    {
        var existing = _registry.Get(mod.FolderName);
        _registry.Register(mod.FolderName, new ModRegistryEntry(
            slug,
            catalogId ?? existing?.CatalogId,
            existing?.FileId,
            mod.InstalledVersion ?? existing?.InstalledVersion,
            latestVersion ?? existing?.CatalogVersion,
            title ?? existing?.CatalogTitle,
            existing?.InstalledAt ?? (mod.InstalledAt == default ? DateTime.UtcNow : mod.InstalledAt),
            linkSource == "manual" ? "manual" : (existing?.LinkSource ?? linkSource)));
    }

    private string? ResolveThumbnailUrl(InstalledModDetail mod) =>
        FindLocalIcon(mod.Path) is not null
            ? BuildLocalIconUrl(mod.FolderName, mod.Enabled)
            : null;

    private async Task<ModListItem?> TryFindCatalogListItemAsync(string displayName, string folderName, CancellationToken ct)
    {
        var items = await SearchCatalogCandidatesAsync(displayName, folderName, ct);
        return items.FirstOrDefault();
    }

    private async Task<IReadOnlyList<ModListItem>> SearchCatalogCandidatesAsync(
        string displayName,
        string folderName,
        CancellationToken ct)
    {
        var queries = new[]
        {
            displayName,
            folderName,
            displayName.Replace('_', ' '),
            folderName.Replace('_', ' ')
        }.Where(q => q.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).Take(1);

        var results = new List<ModListItem>();
        foreach (var query in queries)
        {
            var response = await _apiClient.ListModsAsync(query, null, 1, 8, ct);
            foreach (var item in response.Items)
            {
                if (results.Any(existing => existing.Slug == item.Slug))
                    continue;

                if (TitlesMatch(item.Title, displayName) || TitlesMatch(item.Title, folderName))
                    results.Add(item);
            }
        }

        return results;
    }

    private static string? BuildLocalIconUrl(string folderName, bool enabled) =>
        $"/api/installed/{Uri.EscapeDataString(folderName)}/icon?enabled={(enabled ? "true" : "false")}";

    private static bool TitlesMatch(string a, string b)
    {
        var left = NormalizeTitle(a);
        var right = NormalizeTitle(b);
        return left.Contains(right, StringComparison.OrdinalIgnoreCase)
            || right.Contains(left, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeTitle(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray());

    private static string CompareVersions(string? installed, string? latest)
    {
        if (string.IsNullOrWhiteSpace(latest))
            return "unknown";

        if (string.IsNullOrWhiteSpace(installed))
            return "unknown";

        if (Version.TryParse(NormalizeVersion(installed), out var installedVersion)
            && Version.TryParse(NormalizeVersion(latest), out var latestVersion))
        {
            if (latestVersion > installedVersion)
                return "update-available";

            return "up-to-date";
        }

        return string.Equals(installed.Trim(), latest.Trim(), StringComparison.OrdinalIgnoreCase)
            ? "up-to-date"
            : "update-available";
    }

    private static string NormalizeVersion(string value)
    {
        var cleaned = value.Trim().TrimStart('v', 'V');
        var parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "0.0.0",
            1 => $"{parts[0]}.0.0",
            2 => $"{parts[0]}.{parts[1]}.0",
            _ => cleaned
        };
    }

    private static bool ShouldSkipFolder(string folderName) =>
        folderName.StartsWith("0_", StringComparison.OrdinalIgnoreCase)
        || folderName.StartsWith(".", StringComparison.OrdinalIgnoreCase);

    private static void EnsureSafeFolderName(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)
            || folderName.Contains("..", StringComparison.Ordinal)
            || folderName.Contains('/', StringComparison.Ordinal)
            || folderName.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid mod folder name.");
        }
    }

    private static string? FindLocalIcon(string modPath)
    {
        foreach (var fileName in IconFileNames)
        {
            var candidate = Path.Combine(modPath, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        try
        {
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp" })
            {
                var candidate = Directory
                    .EnumerateFiles(modPath, $"*{ext}", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(path => !Path.GetFileName(path).StartsWith("0_", StringComparison.OrdinalIgnoreCase));

                if (candidate is not null)
                    return candidate;
            }
        }
        catch
        {
            // ignore unreadable folders
        }

        return null;
    }

    private static long GetDirectorySize(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length);
        }
        catch
        {
            return 0;
        }
    }
}
