using System.IO;
using System.Text.Json;

namespace RaccoonWarehouse.GoalsTasks;

// Per-user state of the "Latest updates" strip on the tasks board, kept in a local JSON file (no database change):
// the newest update the user has already seen, and whether the strip is hidden.
internal sealed class WorkFeedPreferences
{
    private readonly string _path;
    private readonly Data _data;

    private WorkFeedPreferences(string path, Data data) { _path = path; _data = data; }

    public int LastSeenEntryId => _data.LastSeenEntryId;
    public bool Hidden => _data.Hidden;

    public static WorkFeedPreferences Load(int? userId)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse", "goals-tasks", $"feed-user-{userId ?? 0}.json");
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is { } data)
                return new WorkFeedPreferences(path, data);
        }
        catch (Exception)
        {
            // A damaged file starts fresh.
        }
        return new WorkFeedPreferences(path, new Data());
    }

    public void MarkSeen(int entryId)
    {
        if (entryId <= _data.LastSeenEntryId) return;
        _data.LastSeenEntryId = entryId;
        Save();
    }

    public void SetHidden(bool hidden)
    {
        if (_data.Hidden == hidden) return;
        _data.Hidden = hidden;
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_data));
        }
        catch (Exception)
        {
            // Preferences are a convenience; a failed write must not break the board.
        }
    }

    private sealed class Data
    {
        public int LastSeenEntryId { get; set; }
        public bool Hidden { get; set; }
    }
}
