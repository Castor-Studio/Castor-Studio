using CastorApplication.Models.Settings;

namespace CastorApplication.Services.Studio;

internal static class ReplayClipPath
{
    public const string FolderName = "Replays";
    public const string Extension = "mp4";

    // Clips go to a subfolder of the recording folder.
    public static string ResolveDirectory(string? recordingDirectory)
    {
        var directory = string.IsNullOrWhiteSpace(recordingDirectory)
            ? ApplicationSettings.DefaultOutputPath
            : recordingDirectory.Trim();

        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("Le dossier des replays doit être un chemin absolu.");

        try
        {
            return Path.Combine(Path.GetFullPath(directory), FolderName);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidOperationException($"Le dossier des replays est invalide : {exception.Message}", exception);
        }
    }

    // libobs overwrites a clip whose name is taken, and expands the name only when it writes the
    // file: every save gets a name of its own, decided here. taken: paths handed out for clips
    // whose files may not exist yet.
    public static string Create(string directory, DateTime timestamp, IReadOnlySet<string>? taken = null)
    {
        var baseName = $"Castor_Replay_{timestamp:yyyyMMdd_HHmmss_fff}";
        var path = Path.Combine(directory, $"{baseName}.{Extension}");
        for (var suffix = 2; File.Exists(path) || taken?.Contains(path) == true; suffix++)
            path = Path.Combine(directory, $"{baseName}_{suffix}.{Extension}");
        return path;
    }

    // libobs writes the path with forward slashes.
    public static bool IsSame(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
