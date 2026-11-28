using System.Runtime.InteropServices;

namespace FPlayer.Core.Playback;

public enum RepeatMode
{
    Off,
    All,
    One
}

public sealed record PlaylistItem(string FilePath, string FileName, MediaKind Kind);

/// <summary>
/// Manages playback queue with Windows Explorer natural sorting (e.g. ep2 before ep10),
/// folder auto-loading, repeat modes (Off/All/One), shuffle, and item editing.
/// </summary>
public sealed class PlaylistService
{
    private readonly List<PlaylistItem> _items = [];
    private readonly Random _rng = new();

    public IReadOnlyList<PlaylistItem> Items => _items;
    public int CurrentIndex { get; private set; } = -1;
    public PlaylistItem? CurrentItem => CurrentIndex >= 0 && CurrentIndex < _items.Count ? _items[CurrentIndex] : null;
    public RepeatMode RepeatMode { get; set; } = RepeatMode.Off;
    public bool IsShuffle { get; set; }

    public bool HasPrevious => _items.Count > 0 && (CurrentIndex > 0 || RepeatMode == RepeatMode.All);
    public bool HasNext => _items.Count > 0 && (CurrentIndex + 1 < _items.Count || RepeatMode != RepeatMode.Off || (IsShuffle && _items.Count > 1));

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

    public PlaylistItem? LoadFromFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return null;

        var files = Directory.EnumerateFiles(folderPath)
            .Where(MediaFormats.IsPlayable)
            .OrderBy(Path.GetFileName, NaturalStringComparer.Instance)
            .ToList();

        if (files.Count == 0)
            return null;

        _items.Clear();
        foreach (var f in files)
            _items.Add(new PlaylistItem(Path.GetFullPath(f), Path.GetFileName(f), MediaFormats.Classify(f)));

        CurrentIndex = 0;
        return _items[0];
    }

    public int AddFiles(IEnumerable<string> filePaths)
    {
        var existing = new HashSet<string>(_items.Select(i => i.FilePath), StringComparer.OrdinalIgnoreCase);
        int added = 0;
        foreach (var raw in filePaths)
        {
            if (string.IsNullOrWhiteSpace(raw) || !File.Exists(raw) || !MediaFormats.IsPlayable(raw))
                continue;
            var full = Path.GetFullPath(raw);
            if (existing.Add(full))
            {
                _items.Add(new PlaylistItem(full, Path.GetFileName(full), MediaFormats.Classify(full)));
                added++;
            }
        }
        return added;
    }

    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _items.Count) return false;
        _items.RemoveAt(index);

        if (_items.Count == 0)
            CurrentIndex = -1;
        else if (index < CurrentIndex)
            CurrentIndex--;
        else if (index == CurrentIndex)
            CurrentIndex = Math.Min(CurrentIndex, _items.Count - 1);

        return true;
    }

    public RepeatMode CycleRepeatMode()
    {
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        return RepeatMode;
    }

    public PlaylistItem? MoveToIndex(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        CurrentIndex = index;
        return _items[index];
    }

    public PlaylistItem? MoveNext(bool isAutoAdvance = false)
    {
        if (_items.Count == 0) return null;

        if (isAutoAdvance && RepeatMode == RepeatMode.One && CurrentIndex >= 0 && CurrentIndex < _items.Count)
            return _items[CurrentIndex];

        if (IsShuffle && _items.Count > 1)
        {
            int next;
            do { next = _rng.Next(_items.Count); } while (next == CurrentIndex);
            return MoveToIndex(next);
        }

        if (CurrentIndex + 1 < _items.Count)
            return MoveToIndex(CurrentIndex + 1);

        if (RepeatMode == RepeatMode.All)
            return MoveToIndex(0);

        return null;
    }

    public PlaylistItem? MovePrevious()
    {
        if (_items.Count == 0) return null;

        if (CurrentIndex > 0)
            return MoveToIndex(CurrentIndex - 1);

        if (RepeatMode == RepeatMode.All)
            return MoveToIndex(_items.Count - 1);

        return null;
    }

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
