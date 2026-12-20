using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaccoonWarehouse.Helpers.Printing
{
    /// <summary>One column of a saved preview layout; matched to the report's column by its original header.</summary>
    public sealed class PreviewColumnLayout
    {
        public string Original { get; set; } = "";
        public string Header { get; set; } = "";
        public bool Visible { get; set; } = true;
    }

    /// <summary>
    /// Per-user saved column layouts (visibility, titles, order) of the print preview,
    /// kept in a local JSON file per user (no database change).
    /// </summary>
    internal static class PreviewLayoutStore
    {
        private static string PathFor(int userId) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RaccoonWarehouse", "print-layouts", $"user-{userId}.json");

        /// <summary>Stable key of one table: report file name without trailing dates/numbers + table index + table title.</summary>
        public static string KeyFor(string? reportFileName, int sectionIndex, string? sectionTitle)
            => Regex.Replace(reportFileName ?? "", @"[\d\-_]+$", "") + "|" + sectionIndex + "|" + (sectionTitle ?? "");

        public static List<PreviewColumnLayout>? Get(int userId, string key)
            => Load(userId).TryGetValue(key, out var layout) ? layout : null;

        /// <summary>Saves the layout, or removes it when <paramref name="layout"/> is null. Throws when the file cannot be written.</summary>
        public static void Set(int userId, string key, List<PreviewColumnLayout>? layout)
        {
            var data = Load(userId);
            if (layout == null) data.Remove(key);
            else data[key] = layout;

            var path = PathFor(userId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(data));
        }

        private static Dictionary<string, List<PreviewColumnLayout>> Load(int userId)
        {
            try
            {
                var path = PathFor(userId);
                if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, List<PreviewColumnLayout>>>(File.ReadAllText(path)) is { } data)
                    return data;
            }
            catch (Exception)
            {
                // A damaged file starts fresh; layouts are optional.
            }
            return new Dictionary<string, List<PreviewColumnLayout>>();
        }
    }
}
