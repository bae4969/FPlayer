using System.Runtime.InteropServices;

namespace FPlayer.Core.Playback;

public sealed record PlaylistItem(string FilePath, string FileName, MediaKind Kind);

/// <summary>
/// Manages playback queue with Windows Explorer natural sorting (e.g. ep2 before ep10)
/// and auto-population from the opened file's folder.
/// </summary>
public sealed class PlaylistService
{
    private readonly List<PlaylistItem> _items = [];
    public IReadOnlyList<PlaylistItem> Items => _items;
    public int CurrentIndex { get; private set; } = -1;
    public PlaylistItem? CurrentItem => CurrentIndex >= 0 && CurrentIndex < _items.Count ? _items[CurrentIndex] : null;

    public bool HasPrevious => CurrentIndex > 0;
    public bool HasNext => CurrentIndex >= 0 && CurrentIndex + 1 < _items.Count;

    public void LoadFromFile(string filePath, bool autoLoadFolder = true)
    {
        var fullPath = Path.GetFullPath(filePath);
        var kind = MediaFormats.Classify(fullPath);

        _items.Clear();

        if (autoLoadFolder)
        {
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                // Match same media category if possible (video folder -> videos, audio folder -> audios)
                var files = Directory.EnumerateFiles(dir)
                    .Where(f =>
                    {
                        var k = MediaFormats.Classify(f);
                        return kind == MediaKind.Audio ? k == MediaKind.Audio : (k is MediaKind.Video or MediaKind.Audio);
                    })
                    .OrderBy(Path.GetFileName, NaturalStringComparer.Instance)
                    .ToList();

                foreach (var f in files)
                    _items.Add(new PlaylistItem(f, Path.GetFileName(f), MediaFormats.Classify(f)));
            }
        }

        CurrentIndex = _items.FindIndex(i => i.FilePath.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
        if (CurrentIndex < 0)
        {
            _items.Add(new PlaylistItem(fullPath, Path.GetFileName(fullPath), kind));
            CurrentIndex = _items.Count - 1;
        }
    }

    public void AddFiles(IEnumerable<string> filePaths)
    {
        var existing = new HashSet<string>(_items.Select(i => i.FilePath), StringComparer.OrdinalIgnoreCase);
        foreach (var raw in filePaths)
        {
            if (string.IsNullOrWhiteSpace(raw) || !File.Exists(raw) || !MediaFormats.IsPlayable(raw))
                continue;
            var full = Path.GetFullPath(raw);
            if (existing.Add(full))
                _items.Add(new PlaylistItem(full, Path.GetFileName(full), MediaFormats.Classify(full)));
        }
    }

    public PlaylistItem? MoveToIndex(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        CurrentIndex = index;
        return _items[index];
    }

    public PlaylistItem? MoveNext() => HasNext ? MoveToIndex(CurrentIndex + 1) : null;
    public PlaylistItem? MovePrevious() => HasPrevious ? MoveToIndex(CurrentIndex - 1) : null;

    public void Clear()
    {
        _items.Clear();
        CurrentIndex = -1;
    }
}

public sealed class NaturalStringComparer : IComparer<string?>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;
        return StrCmpLogicalW(x, y);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);
}
