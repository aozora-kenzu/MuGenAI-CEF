using System.Text.Json;
using System.Text.Json.Serialization;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;

namespace MuGenAI.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly PortablePaths _paths;

    public SettingsStore(PortablePaths paths)
    {
        _paths = paths;
    }

    public AppSettings LoadSettings() => LoadOrDefault<AppSettings>(_paths.SettingsFilePath);

    public void SaveSettings(AppSettings settings) => SaveAtomic(_paths.SettingsFilePath, settings);

    public WindowStateData LoadWindowState() => LoadOrDefault<WindowStateData>(_paths.WindowStateFilePath);

    public void SaveWindowState(WindowStateData state) => SaveAtomic(_paths.WindowStateFilePath, state);

    private static T LoadOrDefault<T>(string filePath) where T : new()
    {
        try
        {
            if (!File.Exists(filePath))
                return new T();

            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? new T();
        }
        catch
        {
            return new T();
        }
    }

    private static void SaveAtomic<T>(string filePath, T value)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempFile = filePath + ".tmp";
        var json = JsonSerializer.Serialize(value, JsonOptions);
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, filePath, overwrite: true);
    }
}
