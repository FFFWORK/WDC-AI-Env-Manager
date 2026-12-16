using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevEnvManager.Services;

public sealed class DetectionCacheEntry
{
    public bool Installed { get; set; }
    public string? Version { get; set; }
    public DateTimeOffset CheckedAtUtc { get; set; }
}

public sealed class MarkerState
{
    public List<string> Installed { get; set; } = new();
}

public sealed class AppStateStore
{
    private readonly object _sync = new();
    private readonly Dictionary<string, DetectionCacheEntry> _detectionCache;
    private readonly HashSet<string> _markers;

    public AppStateStore()
    {
        _detectionCache = LoadDetectionCache();
        _markers = LoadMarkers();
    }

    public bool TryGetCachedDetection(string toolId, out DetectionResult result)
    {
        lock (_sync)
        {
            if (_detectionCache.TryGetValue(toolId, out var entry))
            {
                result = new DetectionResult(entry.Installed, entry.Version);
                return true;
            }
        }

        result = new DetectionResult(false, null);
        return false;
    }

    public void SetCachedDetection(string toolId, DetectionResult result)
    {
        lock (_sync)
        {
            _detectionCache[toolId] = new DetectionCacheEntry
            {
                Installed = result.Installed,
                Version = result.Version,
                CheckedAtUtc = DateTimeOffset.UtcNow,
            };
            SaveDetectionCache();
        }
    }

    public bool HasMarker(string toolId)
    {
        lock (_sync)
        {
            return _markers.Contains(toolId);
        }
    }

    public void AddMarker(string toolId)
    {
        lock (_sync)
        {
            if (_markers.Add(toolId))
            {
                SaveMarkers();
            }
        }
    }

    private Dictionary<string, DetectionCacheEntry> LoadDetectionCache()
    {
        try
        {
            if (File.Exists(AppPaths.LocalCacheFile))
            {
                var json = File.ReadAllText(AppPaths.LocalCacheFile);
                return JsonSerializer.Deserialize<Dictionary<string, DetectionCacheEntry>>(json, JsonOptions)
                       ?? new Dictionary<string, DetectionCacheEntry>();
            }
        }
        catch
        {
            // Ignore unreadable cache.
        }

        return new Dictionary<string, DetectionCacheEntry>();
    }

    private HashSet<string> LoadMarkers()
    {
        try
        {
            if (File.Exists(AppPaths.MarkersFile))
            {
                var json = File.ReadAllText(AppPaths.MarkersFile);
                var state = JsonSerializer.Deserialize<MarkerState>(json, JsonOptions);
                return new HashSet<string>(state?.Installed ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // Ignore unreadable markers.
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private void SaveDetectionCache()
    {
        try
        {
            File.WriteAllText(AppPaths.LocalCacheFile, JsonSerializer.Serialize(_detectionCache, JsonOptions));
        }
        catch
        {
            // Cache write failures are non-fatal.
        }
    }

    private void SaveMarkers()
    {
        try
        {
            var state = new MarkerState { Installed = _markers.OrderBy(x => x).ToList() };
            File.WriteAllText(AppPaths.MarkersFile, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch
        {
            // Marker write failures are non-fatal.
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
