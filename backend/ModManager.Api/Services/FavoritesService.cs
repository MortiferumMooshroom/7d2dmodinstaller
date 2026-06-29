using System.Text.Json;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class FavoritesService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _favoritesPath;
    private Dictionary<string, FavoriteEntry> _entries;

    public FavoritesService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "7d2d-mod-manager");
        Directory.CreateDirectory(dir);
        _favoritesPath = Path.Combine(dir, "favorites.json");
        _entries = Load();
    }

    public IReadOnlyList<FavoriteEntry> GetAll() =>
        _entries.Values.OrderByDescending(e => e.AddedAt).ToList();

    public bool Contains(string slug) =>
        _entries.ContainsKey(NormalizeSlug(slug));

    public FavoriteEntry Add(FavoriteEntry entry)
    {
        var slug = NormalizeSlug(entry.Slug);
        var normalized = entry with
        {
            Slug = slug,
            AddedAt = entry.AddedAt ?? DateTime.UtcNow
        };
        _entries[slug] = normalized;
        Save();
        return normalized;
    }

    public bool Remove(string slug)
    {
        if (!_entries.Remove(NormalizeSlug(slug)))
            return false;

        Save();
        return true;
    }

    public int RemoveMany(IEnumerable<string> slugs)
    {
        var removed = 0;
        foreach (var slug in slugs)
        {
            if (_entries.Remove(NormalizeSlug(slug)))
                removed++;
        }

        if (removed > 0)
            Save();

        return removed;
    }

    private static string NormalizeSlug(string slug) => slug.Trim().ToLowerInvariant();

    private Dictionary<string, FavoriteEntry> Load()
    {
        if (!File.Exists(_favoritesPath))
            return new Dictionary<string, FavoriteEntry>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var json = File.ReadAllText(_favoritesPath);
            var list = JsonSerializer.Deserialize<List<FavoriteEntry>>(json) ?? [];
            return list.ToDictionary(e => NormalizeSlug(e.Slug), StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, FavoriteEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        var list = _entries.Values.OrderByDescending(e => e.AddedAt).ToList();
        File.WriteAllText(_favoritesPath, JsonSerializer.Serialize(list, JsonOptions));
    }
}
