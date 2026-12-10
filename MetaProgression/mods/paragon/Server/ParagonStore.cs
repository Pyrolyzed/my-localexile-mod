using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>One account's (or account and league's) Paragon: lifetime XP, what earned it, and the points in each bonus.</summary>
public sealed class ParagonProfile
{
    public long Xp { get; set; }
    public int Maps { get; set; }
    public int Bosses { get; set; }
    public int UberBosses { get; set; }
    public int Respecs { get; set; }
    public long GoldSpent { get; set; }
    public Dictionary<string, int> Points { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int PointsIn(string bonus) => Points.GetValueOrDefault(bonus);

    public ParagonProfile Copy()
    {
        var copy = new ParagonProfile { Xp = Xp, Maps = Maps, Bosses = Bosses, UberBosses = UberBosses, Respecs = Respecs, GoldSpent = GoldSpent };
        foreach (var (key, value) in Points) copy.Points[key] = value;
        return copy;
    }
}

/// <summary>
/// The profiles, kept in <c>data/mods/paragon/profiles/</c> (one JSON file each, written whole through a temporary file) and
/// cached. Every change goes through <see cref="Change{T}"/>, under one lock: changes are rare (a map, a boss, a click).
/// Readers get copies, so nothing outside the lock sees a profile while it changes.
/// </summary>
public sealed class ParagonStore(string folder, Action<string> log)
{
    readonly ConcurrentDictionary<string, ParagonProfile> _cache = new(StringComparer.Ordinal);
    readonly object _gate = new();

    public string Folder => folder;

    public ParagonProfile Read(string key)
    {
        lock (_gate) return Load(key).Copy();
    }

    /// <summary>Runs <paramref name="change"/> on the stored profile and saves it when <paramref name="save"/> says so.</summary>
    public T Change<T>(string key, Func<ParagonProfile, (T Result, bool Save)> change)
    {
        lock (_gate)
        {
            var profile = Load(key);
            var (result, save) = change(profile);
            if (save) Save(key, profile);
            return result;
        }
    }

    ParagonProfile Load(string key)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        var profile = new ParagonProfile();
        string path = PathOf(key);
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject json)
            {
                profile.Xp = Math.Max(0, Long(json, "xp"));
                profile.Maps = (int)Long(json, "maps");
                profile.Bosses = (int)Long(json, "bosses");
                profile.UberBosses = (int)Long(json, "uberBosses");
                profile.Respecs = (int)Long(json, "respecs");
                profile.GoldSpent = Long(json, "goldSpent");
                if (json["points"] is JsonObject points)
                    foreach (var (bonus, value) in points)
                        if (value is JsonValue v && v.TryGetValue(out int n) && n > 0) profile.Points[bonus] = n;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // A copy of the unreadable file is kept for the user to look at; the profile starts over.
            log($"Paragon: could not read {path} ({ex.Message}); a copy is kept as {path}.unreadable and the profile starts over");
            try { File.Copy(path, path + ".unreadable", overwrite: true); } catch (IOException) { }
        }
        _cache[key] = profile;
        return profile;
    }

    void Save(string key, ParagonProfile profile)
    {
        string path = PathOf(key);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = new JsonObject
            {
                ["version"] = 1,
                ["owner"] = key,
                ["xp"] = profile.Xp,
                ["maps"] = profile.Maps,
                ["bosses"] = profile.Bosses,
                ["uberBosses"] = profile.UberBosses,
                ["respecs"] = profile.Respecs,
                ["goldSpent"] = profile.GoldSpent,
            };
            var points = new JsonObject();
            foreach (var (bonus, value) in profile.Points.OrderBy(p => p.Key, StringComparer.Ordinal))
                if (value > 0) points[bonus] = value;
            json["points"] = points;
            string temp = path + ".tmp";
            File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log($"Paragon: could not save {path}: {ex.Message}");
        }
    }

    static long Long(JsonObject json, string name) =>
        json[name] is JsonValue v && v.TryGetValue(out long n) ? n : 0;

    /// <summary>A file name for a key: its safe characters, then a hash of the whole key so two keys never share a file.</summary>
    string PathOf(string key)
    {
        var safe = new StringBuilder();
        foreach (char ch in key) safe.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        if (safe.Length > 60) safe.Length = 60;
        uint hash = 2166136261;
        foreach (char ch in key) hash = (hash ^ ch) * 16777619;
        return Path.Combine(folder, "profiles", $"{safe}-{hash:x8}.json");
    }
}
