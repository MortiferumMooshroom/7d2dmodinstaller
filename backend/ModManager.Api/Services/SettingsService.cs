using System.Text.Json;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _settingsPath;
    private AppSettings _settings;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "7d2d-mod-manager");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        _settings = Load();
    }

    public AppSettings Get() => _settings;

    public AppSettings Update(AppSettings settings)
    {
        _settings = settings with
        {
            GamePath = string.IsNullOrWhiteSpace(settings.GamePath)
                ? null
                : settings.GamePath.Trim(),
            GameVersionFilter = string.IsNullOrWhiteSpace(settings.GameVersionFilter)
                ? "v3"
                : settings.GameVersionFilter
        };
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, JsonOptions));
        return _settings;
    }

    public string? GetModsPath()
    {
        if (string.IsNullOrWhiteSpace(_settings.GamePath))
            return null;

        var modsPath = Path.Combine(_settings.GamePath, "Mods");
        return Directory.Exists(_settings.GamePath) ? modsPath : null;
    }

    private AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
            return new AppSettings(null, "v3");

        try
        {
            var json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings(null, "v3");
        }
        catch
        {
            return new AppSettings(null, "v3");
        }
    }
}
