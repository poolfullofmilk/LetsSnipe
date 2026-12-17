using System.Text.Encodings.Web;
using System.Text.Json;
using LetsSnipe.Data.Helpers;

namespace LetsSnipe.Services.Storage;

// Settings And Memory, Each One File Beside The Other
internal static class JsonFile
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Read<T>(string name, T fallback)
    {
        // A Missing Or Damaged File Reads As The Fallback
        try
        {
            return JsonSerializer.Deserialize<T>(
                File.ReadAllText(Path.Combine(AppInfo.DataDirectory, name)),
                s_json
            ) ?? fallback;
        }
        catch (Exception exception)
            when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }

    public static void Write<T>(string name, T value)
    {
        // Never Throws, A Failed Write Keeps The Old File
        try
        {
            var path = Path.Combine(AppInfo.DataDirectory, name);
            Directory.CreateDirectory(AppInfo.DataDirectory);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, s_json));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { }
    }
}
