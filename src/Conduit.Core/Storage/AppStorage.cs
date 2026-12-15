using System.Text.Json;
using System.Text.Json.Serialization;

namespace Conduit.Core.Storage;

/// <summary>Per-user data in %LocalAppData%\Conduit. Nothing is written outside the user's own profile.</summary>
public static class AppStorage
{
    public static string Directory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Conduit");

    internal static T Load<T>(string file, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, Func<T> fallback)
    {
        try
        {
            string path = Path.Combine(Directory, file);
            if (File.Exists(path) && JsonSerializer.Deserialize(File.ReadAllText(path), type) is { } value) return value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return fallback();
    }

    /// <summary>Writes to a temporary file first, so a crash never leaves a half-written file.</summary>
    internal static void Save<T>(string file, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string path = Path.Combine(Directory, file), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, type));
        File.Move(temp, path, overwrite: true);
    }
}

public sealed class Settings
{
    public bool CloseToTray { get; set; } = true;
    public bool Notifications { get; set; } = true;
    /// <summary>Ask GitHub for a new version every day. Off until the user switches it on.</summary>
    public bool CheckForUpdates { get; set; }
    /// <summary>Profile ids (config paths) to connect when the app starts.</summary>
    public List<string> AutoConnect { get; set; } = [];

    private const string File = "settings.json";
    public static Settings Load() => AppStorage.Load(File, StorageJson.Default.Settings, () => new Settings());
    public void Save() => AppStorage.Save(File, this, StorageJson.Default.Settings);
}

/// <summary>One finished (or interrupted) connection: when, and how much traffic.</summary>
public sealed record SessionRecord(string ProfileId, string ProfileName, DateTimeOffset Start, DateTimeOffset End, long BytesIn, long BytesOut)
{
    [JsonIgnore] public TimeSpan Duration => End - Start;
}

/// <summary>The connection history behind the statistics page. Keeps a year, at most 5000 sessions.</summary>
public sealed class TrafficHistory
{
    private const string File = "history.json";
    private const int MaxSessions = 5000;

    public List<SessionRecord> Sessions { get; set; } = [];

    public static TrafficHistory Load() => AppStorage.Load(File, StorageJson.Default.TrafficHistory, () => new TrafficHistory());

    public void Add(SessionRecord session)
    {
        Sessions.Add(session);
        var cutoff = DateTimeOffset.Now.AddDays(-366);
        Sessions.RemoveAll(s => s.End < cutoff);
        if (Sessions.Count > MaxSessions) Sessions.RemoveRange(0, Sessions.Count - MaxSessions);
        try { AppStorage.Save(File, this, StorageJson.Default.TrafficHistory); }
        catch (IOException) { }
    }

    public void Clear()
    {
        Sessions.Clear();
        try { AppStorage.Save(File, this, StorageJson.Default.TrafficHistory); }
        catch (IOException) { }
    }

    /// <summary>Traffic per local day, oldest first, including days without traffic. A session counts on the day it ended.</summary>
    public static List<(DateOnly Day, long BytesIn, long BytesOut)> Daily(IEnumerable<SessionRecord> sessions, int days)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = today.AddDays(1 - days);
        var byDay = sessions
            .GroupBy(s => DateOnly.FromDateTime(s.End.LocalDateTime))
            .ToDictionary(g => g.Key, g => (In: g.Sum(s => s.BytesIn), Out: g.Sum(s => s.BytesOut)));
        return [.. Enumerable.Range(0, days).Select(i =>
        {
            var day = first.AddDays(i);
            var v = byDay.GetValueOrDefault(day);
            return (day, v.In, v.Out);
        })];
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(TrafficHistory))]
internal sealed partial class StorageJson : JsonSerializerContext;
