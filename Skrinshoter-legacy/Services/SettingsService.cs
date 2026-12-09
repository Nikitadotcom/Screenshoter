using System.Text.Json;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "Skrinshoter");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");

        // Перенос настроек из прежней папки SkrinshoterClone, если она есть.
        var oldPath = Path.Combine(appData, "SkrinshoterClone", "settings.json");
        if (!File.Exists(_path) && File.Exists(oldPath))
        {
            try
            {
                File.Copy(oldPath, _path);
            }
            catch
            {
                // Если перенос не удался, будут использованы настройки по умолчанию.
            }
        }

        Load();
    }

    public AppSettings Current { get; private set; } = new();

    public string SettingsPath => _path;

    public event EventHandler? Changed;

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var text = File.ReadAllText(_path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions);
                Current = loaded ?? new AppSettings();
            }
        }
        catch
        {
            Current = new AppSettings();
        }

        Current.Normalize();
    }

    public void Save()
    {
        Current.Normalize();
        try
        {
            var text = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(_path, text);
        }
        catch
        {
            // Настройки не критичны для работы: молча игнорируем ошибку записи.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
