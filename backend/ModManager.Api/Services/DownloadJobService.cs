using System.Collections.Concurrent;
using System.IO.Compression;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class DownloadJobService
{
    private readonly ConcurrentDictionary<string, DownloadJobStatus> _jobs = new();
    private readonly SevenDaysModsApiClient _apiClient;
    private readonly SettingsService _settings;
    private readonly ModRegistryService _registry;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DownloadJobService> _logger;

    public DownloadJobService(
        SevenDaysModsApiClient apiClient,
        SettingsService settings,
        ModRegistryService registry,
        IHttpClientFactory httpClientFactory,
        ILogger<DownloadJobService> logger)
    {
        _apiClient = apiClient;
        _settings = settings;
        _registry = registry;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public DownloadJobStatus? GetJob(string jobId) =>
        _jobs.TryGetValue(jobId, out var job) ? job : null;

    public string StartInstall(string slug, IReadOnlyList<string> fileIds)
    {
        var ids = fileIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (ids.Count == 0)
            throw new ArgumentException("At least one file id is required.", nameof(fileIds));

        var jobId = Guid.NewGuid().ToString("N");
        _jobs[jobId] = new DownloadJobStatus(jobId, "queued", 0, "Queued", null, null);
        _ = Task.Run(() => RunInstallAsync(jobId, slug, ids));
        return jobId;
    }

    private async Task RunInstallAsync(string jobId, string slug, IReadOnlyList<string> fileIds)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "7d2d-mod-manager", jobId);

        try
        {
            Update(jobId, "preparing", 2, "Загрузка информации о моде...");

            var modsPath = _settings.GetModsPath();
            if (modsPath is null)
                throw new InvalidOperationException("Game path is not configured. Open Settings and set the 7 Days to Die folder.");

            Directory.CreateDirectory(modsPath);
            Directory.CreateDirectory(tempRoot);

            var mod = await _apiClient.GetModAsync(slug);
            var totalFiles = fileIds.Count;
            var allInstalled = new List<InstalledModInfo>();
            long totalBytes = 0;

            for (var index = 0; index < fileIds.Count; index++)
            {
                var fileId = fileIds[index];
                var fileNumber = index + 1;
                var file = mod.ModFiles.FirstOrDefault(f => f.Id == fileId)
                    ?? throw new InvalidOperationException($"Mod file not found: {fileId}.");

                var fileLabel = file.Label ?? file.Filename;
                var progressBase = 5 + index * 90 / totalFiles;
                var progressSpan = Math.Max(1, 90 / totalFiles);

                Update(
                    jobId,
                    "waiting",
                    progressBase,
                    totalFiles > 1
                        ? $"Файл {fileNumber}/{totalFiles}: запрос загрузки ({fileLabel})..."
                        : "Запрос загрузки...",
                    fileIndex: fileNumber,
                    fileCount: totalFiles);

                var (token, waitMs) = await _apiClient.RequestDownloadAsync(mod.Id, fileId);
                if (waitMs > 0)
                {
                    var waitSeconds = (waitMs + 999) / 1000;
                    Update(
                        jobId,
                        "waiting",
                        progressBase + 1,
                        totalFiles > 1
                            ? $"Файл {fileNumber}/{totalFiles}: ожидание таймера сайта ({waitSeconds} с)..."
                            : $"Ожидание таймера сайта ({waitSeconds} с)...",
                        fileIndex: fileNumber,
                        fileCount: totalFiles);
                    await Task.Delay(waitMs + 500);
                }

                Update(
                    jobId,
                    "downloading",
                    progressBase + 2,
                    totalFiles > 1
                        ? $"Файл {fileNumber}/{totalFiles}: получение ссылки..."
                        : "Получение ссылки на скачивание...",
                    fileIndex: fileNumber,
                    fileCount: totalFiles);

                var downloadUrl = await _apiClient.ClaimDownloadAsync(token);
                var zipPath = Path.Combine(tempRoot, SanitizeFilename(file.Filename, fileId));

                Update(
                    jobId,
                    "downloading",
                    progressBase + 3,
                    totalFiles > 1
                        ? $"Файл {fileNumber}/{totalFiles}: скачивание {file.Filename}..."
                        : $"Скачивание {file.Filename}...",
                    fileIndex: fileNumber,
                    fileCount: totalFiles);

                var bytesDownloaded = await DownloadFileAsync(
                    downloadUrl,
                    zipPath,
                    jobId,
                    progressBase + 3,
                    progressSpan - 5,
                    fileNumber,
                    totalFiles);

                totalBytes += bytesDownloaded;

                Update(
                    jobId,
                    "installing",
                    progressBase + progressSpan - 2,
                    totalFiles > 1
                        ? $"Файл {fileNumber}/{totalFiles}: распаковка..."
                        : "Распаковка мода...",
                    fileIndex: fileNumber,
                    fileCount: totalFiles);

                var installedFolders = InstallFromZip(zipPath, modsPath, tempRoot, fileId);

                foreach (var folder in installedFolders)
                {
                    RegisterInstalledMod(mod, file, folder);
                    allInstalled.Add(folder with { BytesDownloaded = bytesDownloaded });
                }

                try
                {
                    File.Delete(zipPath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete temp zip {ZipPath}", zipPath);
                }
            }

            if (allInstalled.Count == 0)
                throw new InvalidOperationException("Nothing was installed.");

            var lastResult = allInstalled[^1] with { BytesDownloaded = totalBytes };
            var doneMessage = totalFiles > 1
                ? $"Установлено файлов: {totalFiles} ({allInstalled.Count} папок модов)"
                : "Мод успешно установлен";

            Update(
                jobId,
                "completed",
                100,
                doneMessage,
                result: lastResult,
                fileIndex: totalFiles,
                fileCount: totalFiles,
                results: allInstalled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Install job {JobId} failed", jobId);
            Update(jobId, "failed", 0, "Installation failed.", ex.Message, null);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to clean temp folder {TempRoot}", tempRoot);
            }
        }
    }

    private async Task<long> DownloadFileAsync(
        string url,
        string destination,
        string jobId,
        int progressBase,
        int progressSpan,
        int fileIndex,
        int fileCount)
    {
        using var client = _httpClientFactory.CreateClient("downloads");
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var input = await response.Content.ReadAsStreamAsync();
        await using var output = File.Create(destination);

        var buffer = new byte[81920];
        long downloaded = 0;
        int read;

        while ((read = await input.ReadAsync(buffer)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read));
            downloaded += read;

            if (total > 0)
            {
                var fileProgress = (int)(downloaded * progressSpan / total);
                var progress = Math.Min(progressBase + fileProgress, 94);
                var prefix = fileCount > 1 ? $"Файл {fileIndex}/{fileCount}: " : string.Empty;
                Update(
                    jobId,
                    "downloading",
                    progress,
                    $"{prefix}{FormatBytes(downloaded)} / {FormatBytes(total)}",
                    fileIndex: fileIndex,
                    fileCount: fileCount);
            }
        }

        return downloaded;
    }

    private static List<InstalledModInfo> InstallFromZip(string zipPath, string modsPath, string tempRoot, string fileId)
    {
        var extractRoot = Path.Combine(tempRoot, $"extract-{fileId}");
        if (Directory.Exists(extractRoot))
            Directory.Delete(extractRoot, true);

        ZipFile.ExtractToDirectory(zipPath, extractRoot);

        var modFolders = FindModFolders(extractRoot).ToList();
        if (modFolders.Count == 0)
            throw new InvalidOperationException("Archive does not contain a valid mod folder (ModInfo.xml not found).");

        var installed = new List<InstalledModInfo>();

        foreach (var sourceFolder in modFolders)
        {
            var folderName = Path.GetFileName(sourceFolder);
            var targetFolder = Path.Combine(modsPath, folderName);

            if (Directory.Exists(targetFolder))
                Directory.Delete(targetFolder, true);

            CopyDirectory(sourceFolder, targetFolder);
            installed.Add(new InstalledModInfo(folderName, targetFolder, 0));
        }

        try
        {
            Directory.Delete(extractRoot, true);
        }
        catch
        {
            // non-critical
        }

        return installed;
    }

    private static IEnumerable<string> FindModFolders(string root)
    {
        foreach (var modInfo in Directory.EnumerateFiles(root, "ModInfo.xml", SearchOption.AllDirectories))
        {
            yield return Path.GetDirectoryName(modInfo)!;
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
    }

    private static string SanitizeFilename(string filename, string fileId)
    {
        var name = string.IsNullOrWhiteSpace(filename) ? $"{fileId}.zip" : filename;
        foreach (var ch in Path.GetInvalidFileNameChars())
            name = name.Replace(ch, '_');

        return name;
    }

    private void RegisterInstalledMod(ModDetail catalogMod, ModFileInfo file, InstalledModInfo installResult)
    {
        try
        {
            var modInfoPath = Path.Combine(installResult.InstallPath, "ModInfo.xml");
            var parsed = ModInfoParser.Parse(modInfoPath);
            var catalogVersion = file.ModVersion ?? catalogMod.CurrentVersion?.Version;

            _registry.Register(installResult.ModName, new ModRegistryEntry(
                catalogMod.Slug,
                catalogMod.Id,
                file.Id,
                parsed.Version ?? catalogVersion,
                catalogVersion,
                catalogMod.Title,
                DateTime.UtcNow,
                "manager"));

            _logger.LogInformation(
                "Registered catalog link for {Folder}: id={CatalogId}, slug={Slug}",
                installResult.ModName,
                catalogMod.Id,
                catalogMod.Slug);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to register mod {ModName} in registry", installResult.ModName);
        }
    }

    private void Update(
        string jobId,
        string state,
        int progress,
        string message,
        string? error = null,
        InstalledModInfo? result = null,
        int? fileIndex = null,
        int? fileCount = null,
        IReadOnlyList<InstalledModInfo>? results = null)
    {
        _jobs[jobId] = new DownloadJobStatus(
            jobId,
            state,
            progress,
            message,
            error,
            result,
            fileIndex,
            fileCount,
            results);
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        var unit = 0;

        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }
}
