using System.Text.Encodings.Web;
using System.Text.Json;
using LetsSnipe.Data.Helpers;
using Microsoft.Extensions.Logging;

namespace LetsSnipe.Services.Storage;

internal static class JsonFile
{
    private const int MostTries = 20;

    private static readonly TimeSpan s_retryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly HashSet<string> s_unread = [];
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Read<T>(string name, T fallback, ILogger logger)
    {
        var value = fallback;
        var isRead = TryOnDisk("Read", name, logger, path =>
        {
            try
            {
                value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), s_json) ?? fallback;
            }
            catch (Exception exception)
                when (exception is FileNotFoundException or DirectoryNotFoundException) { }
            catch (JsonException)
            {
                File.Move(path, path + ".damaged", overwrite: true);
                logger.LogWarning("Set A Damaged File Aside: File={File}", name);
            }
        });
        if (!isRead)
        {
            s_unread.Add(name);
        }

        return value;
    }

    public static void Write<T>(string name, T value, ILogger logger)
    {
        if (s_unread.Contains(name))
        {
            return;
        }

        TryOnDisk("Save", name, logger, path =>
        {
            Directory.CreateDirectory(AppInfo.DataDirectory);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, s_json));
            File.Move(path + ".tmp", path, overwrite: true);
        });
    }

    private static bool TryOnDisk(string what, string name, ILogger logger, Action<string> work)
    {
        var path = Path.Combine(AppInfo.DataDirectory, name);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                work(path);
                return true;
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == MostTries)
                {
                    logger.LogWarning(
                        "Failed To {What} A File: File={File}, Error={Type}",
                        what,
                        name,
                        exception.GetType().Name
                    );
                    return false;
                }

                Thread.Sleep(s_retryDelay);
            }
        }
    }
}
