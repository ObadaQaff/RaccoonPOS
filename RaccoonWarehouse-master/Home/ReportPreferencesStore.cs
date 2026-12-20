using System.IO;
using System.Text.Json;

namespace RaccoonWarehouse
{
    // Per-user favorite and recently opened reports, kept in a local JSON file (no database change).
    internal sealed class ReportPreferencesStore
    {
        private const int MaxRecent = 4;
        private readonly string _path;
        private readonly PreferencesData _data;

        private ReportPreferencesStore(string path, PreferencesData data)
        {
            _path = path;
            _data = data;
        }

        public IReadOnlyList<string> Favorites => _data.Favorites;
        public IReadOnlyList<string> Recent => _data.Recent;

        public static ReportPreferencesStore Load(int userId)
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaccoonWarehouse", "report-preferences", $"user-{userId}.json");
            try
            {
                if (File.Exists(path) && JsonSerializer.Deserialize<PreferencesData>(File.ReadAllText(path)) is { } data)
                    return new ReportPreferencesStore(path, data);
            }
            catch (Exception)
            {
                // A damaged file starts fresh.
            }
            return new ReportPreferencesStore(path, new PreferencesData());
        }

        public bool IsFavorite(string key) => _data.Favorites.Contains(key);

        public void ToggleFavorite(string key)
        {
            if (!_data.Favorites.Remove(key)) _data.Favorites.Add(key);
            Save();
        }

        public void MarkOpened(string key)
        {
            _data.Recent.Remove(key);
            _data.Recent.Insert(0, key);
            if (_data.Recent.Count > MaxRecent)
                _data.Recent.RemoveRange(MaxRecent, _data.Recent.Count - MaxRecent);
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
                // Preferences are optional; never block opening a report.
            }
        }

        private sealed class PreferencesData
        {
            public List<string> Favorites { get; set; } = new();
            public List<string> Recent { get; set; } = new();
        }
    }
}
