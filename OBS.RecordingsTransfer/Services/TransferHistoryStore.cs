using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OBS.RecordingsTransfer.Models;

namespace OBS.RecordingsTransfer.Services;

/// <summary>
/// Append-only JSON Lines file of finished transfers. One entry per line keeps writes cheap and
/// lets a damaged line be skipped without losing the rest of the history.
/// </summary>
public static class TransferHistoryStore
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string FilePath => AppPaths.HistoryFile;

    /// <summary>Returns every stored entry, newest first.</summary>
    public static List<TransferHistoryEntry> LoadAll()
    {
        var entries = new List<TransferHistoryEntry>();
        lock (Gate)
        {
            try
            {
                if (!File.Exists(FilePath))
                    return entries;

                foreach (var line in File.ReadLines(FilePath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    try
                    {
                        var entry = JsonSerializer.Deserialize<TransferHistoryEntry>(line, JsonOptions);
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.FileName))
                            entries.Add(entry);
                    }
                    catch (JsonException)
                    {
                        // Skip a damaged line (e.g. power loss mid-write) and keep the rest.
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLogService.Write(ex);
            }
        }

        entries.Sort((a, b) => b.CompletedAt.CompareTo(a.CompletedAt));
        return entries;
    }

    public static void Append(TransferHistoryEntry entry)
    {
        lock (Gate)
        {
            try
            {
                AppPaths.EnsureAppDataDirectory();
                File.AppendAllText(FilePath, JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                ErrorLogService.Write(ex);
            }
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath))
                    File.Delete(FilePath);
            }
            catch (Exception ex)
            {
                ErrorLogService.Write(ex);
            }
        }
    }
}
