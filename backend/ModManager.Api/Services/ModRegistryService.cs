using System.Text.Json;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class ModRegistryService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _registryPath;
    private Dictionary<string, ModRegistryEntry> _entries;

    public ModRegistryService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "7d2d-mod-manager");
        Directory.CreateDirectory(dir);
        _registryPath = Path.Combine(dir, "mod-registry.json");
        _entries = Load();
    }

    public ModRegistryEntry? Get(string folderName) =>
        _entries.TryGetValue(folderName, out var entry) ? entry : null;

    public void Register(string folderName, ModRegistryEntry entry)
    {
        _entries[folderName] = entry with { InstalledAt = entry.InstalledAt ?? DateTime.UtcNow };
        Save();
    }

    public void Remove(string folderName)
    {
        if (_entries.Remove(folderName))
            Save();
    }

    private Dictionary<string, ModRegistryEntry> Load()
    {
        if (!File.Exists(_registryPath))
            return new Dictionary<string, ModRegistryEntry>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var json = File.ReadAllText(_registryPath);
            return JsonSerializer.Deserialize<Dictionary<string, ModRegistryEntry>>(json)
                ?? new Dictionary<string, ModRegistryEntry>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, ModRegistryEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        File.WriteAllText(_registryPath, JsonSerializer.Serialize(_entries, JsonOptions));
    }
}

public sealed record ModRegistryEntry(
    string Slug,
    string? CatalogId,
    string? FileId,
    string? InstalledVersion,
    string? CatalogVersion,
    string? CatalogTitle,
    DateTime? InstalledAt,
    string LinkSource = "manager");
