using System.IO;
using System.Text.Json;

namespace RaccoonWarehouse.ChatAssistant;

// Per-user state of the docked assistant panel, kept in a local JSON file (no database change).
internal sealed class ChatPanelPreferences
{
    public const double DefaultWidth = 400, MinWidth = 320, MaxWidth = 640;
    // One instance per file, so the Dashboard (open state, width) and the chat (motion) never overwrite each other.
    private static readonly Dictionary<string, ChatPanelPreferences> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path;
    private readonly Data _data;

    private ChatPanelPreferences(string path, Data data) { _path = path; _data = data; }

    public bool IsOpen => _data.IsOpen;
    public double Width => Math.Clamp(_data.Width <= 0 ? DefaultWidth : _data.Width, MinWidth, MaxWidth);
    public bool ReduceMotion => _data.ReduceMotion;

    public static ChatPanelPreferences Load(int? userId)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse", "chat-assistant", $"panel-user-{userId ?? 0}.json");
        if (Loaded.TryGetValue(path, out var existing)) return existing;
        var data = new Data();
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is { } saved)
                data = saved;
        }
        catch (Exception)
        {
            // A damaged file starts fresh.
        }
        return Loaded[path] = new ChatPanelPreferences(path, data);
    }

    public void SetReduceMotion(bool reduce)
    {
        if (_data.ReduceMotion == reduce) return;
        _data.ReduceMotion = reduce;
        Save();
    }

    public void SetOpen(bool open)
    {
        if (_data.IsOpen == open) return;
        _data.IsOpen = open;
        Save();
    }

    public void SetWidth(double width)
    {
        _data.Width = Math.Clamp(width, MinWidth, MaxWidth);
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
            // Preferences are a convenience; a failed write must not break the dashboard.
        }
    }

    private sealed class Data
    {
        public bool IsOpen { get; set; }
        public double Width { get; set; } = DefaultWidth;
        public bool ReduceMotion { get; set; }
    }
}
