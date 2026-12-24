using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaccoonWarehouse.ChatAssistant;

// Phase 5D. Two local files on this computer (no database change), one JSON object per line:
//   unanswered-questions.jsonl : questions the assistant did not understand, or was unsure about.
//   answer-ratings.jsonl       : thumbs up / down on an answer, with the question that produced it.
// They are read by whoever maintains the help file, to add missing topics and fix wrong matches.
internal static class ChatFeedbackLog
{
    private const long MaxBytes = 5 * 1024 * 1024; // then the file moves to ".old" and a new one starts
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep Arabic readable in the file
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaccoonWarehouse", "chat-assistant");

    // kind: "unknown" = no answer, "unsure" = the assistant asked "which one do you mean?".
    public static void Unanswered(string kind, string question, IEnumerable<string> offered, int? userId, string? userName, string? screen) =>
        Append("unanswered-questions.jsonl", new
        {
            time = Now(), kind, question, offered = offered.ToArray(), userId, userName, screen
        });

    // rating: "up", "down" or "removed" (the user clicked the same thumb again).
    public static void Rating(string rating, Guid answerId, string question, string? topicId, string answer, int? userId, string? userName, string? screen) =>
        Append("answer-ratings.jsonl", new
        {
            time = Now(), rating, question, topicId, answer, answerId, userId, userName, screen
        });

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd hh:mm:ss tt", CultureInfo.GetCultureInfo("en-US"));

    private static void Append(string fileName, object entry)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = Path.Combine(Folder, fileName);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, JsonSerializer.Serialize(entry, Options) + Environment.NewLine);
            }
        }
        catch (Exception)
        {
            // The log is a convenience; a failed write must not break the chat.
        }
    }
}
