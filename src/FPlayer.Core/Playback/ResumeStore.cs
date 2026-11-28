using System.Text.Json;
using FPlayer.Core.Config;

namespace FPlayer.Core.Playback;

public sealed record ResumeEntry(double PositionSeconds, double DurationSeconds, DateTime UpdatedUtc);

/// <summary>
/// Portable JSON store for playback resume positions (FPlayer.resume.json).
/// Automatically clears entries once playback reaches >= 95% or < 3 seconds.
/// </summary>
public sealed class ResumeStore
{
    private const int MaxEntries = 300;
    private readonly string _path;
    private readonly Dictionary<string, ResumeEntry> _entries;

    public ResumeStore(string? pathOverride = null)
    {
        _path = pathOverride ?? SettingsStore.ResolveSiblingPath("FPlayer.resume.json");
        _entries = LoadInternal(_path);
    }

    public double? GetResumePosition(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        var key = Path.GetFullPath(filePath);
        if (_entries.TryGetValue(key, out var entry) && entry.PositionSeconds >= 3.0)
            return entry.PositionSeconds;
        return null;
    }

    public void SavePosition(string filePath, double positionSeconds, double durationSeconds)
    {
        if (string.IsNullOrWhiteSpace(filePath) || durationSeconds <= 10.0) return;
        var key = Path.GetFullPath(filePath);

        // Finished or near start -> remove resume marker
        if (positionSeconds < 3.0 || positionSeconds / durationSeconds >= 0.95)
        {
            if (_entries.Remove(key))
                Persist();
            return;
        }

        _entries[key] = new ResumeEntry(positionSeconds, durationSeconds, DateTime.UtcNow);

        if (_entries.Count > MaxEntries)
        {
            var oldest = _entries.OrderBy(kv => kv.Value.UpdatedUtc).Take(_entries.Count - MaxEntries).Select(kv => kv.Key).ToList();
            foreach (var k in oldest)
                _entries.Remove(k);
        }

        Persist();
    }

    public void ClearAll()
    {
        _entries.Clear();
        Persist();
    }

    private static Dictionary<string, ResumeEntry> LoadInternal(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var data = JsonSerializer.Deserialize<Dictionary<string, ResumeEntry>>(json);
                if (data != null)
                    return new Dictionary<string, ResumeEntry>(data, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }

        return new Dictionary<string, ResumeEntry>(StringComparer.OrdinalIgnoreCase);
    }

    private void Persist()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
