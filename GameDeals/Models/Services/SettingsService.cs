using System;
using System.IO;
using System.Text.Json;

namespace GameDeals.Services;

public sealed class SettingsService
{
    private readonly string _path;
    private AppSettings _settings;

    public SettingsService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GameDeals");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        _settings = Load();
    }

    public string RegionCode
    {
        get => _settings.RegionCode;
        set { _settings.RegionCode = value; Save(); }
    }

    public string StoreFilterId
    {
        get => _settings.StoreFilterId;
        set { _settings.StoreFilterId = value; Save(); }
    }

    public string Language
    {
        get => _settings.Language;
        set { _settings.Language = value; Save(); }
    }

    public string Theme
    {
        get => _settings.Theme;
        set { _settings.Theme = value; Save(); }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                var s = JsonSerializer.Deserialize<AppSettings>(json);
                if (s is not null) return s;
            }
        }
        catch { }
        return new AppSettings();
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_path, json);
        }
        catch { }
    }

    private class AppSettings
    {
        public string RegionCode { get; set; } = "RU";
        public string StoreFilterId { get; set; } = "all";
        public string Language { get; set; } = "ru";
        public string Theme { get; set; } = "dark";
    }
}