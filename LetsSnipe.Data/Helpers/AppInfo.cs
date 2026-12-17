namespace LetsSnipe.Data.Helpers;

public static class AppInfo
{
    public const string DisplayName = "LetsSnipe";

    // Debug Builds Never Touch The Real Settings
#if DEBUG
    public const string FolderName = "LetsSnipe Debug";
#else
    public const string FolderName = "LetsSnipe";
#endif

    // Created If Missing, Else Linux Answers Empty
    public static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.Create
        ),
        FolderName
    );
}
