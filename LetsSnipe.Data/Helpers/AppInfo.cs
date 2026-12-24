namespace LetsSnipe.Data.Helpers;

public static class AppInfo
{
    public const string DisplayName = "LetsSnipe";

#if DEBUG
    private const string FolderName = "LetsSnipe Debug";
#else
    private const string FolderName = "LetsSnipe";
#endif

    public static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.Create
        ),
        FolderName
    );
}
