namespace AiArena.Orchestration.Highlights;

public sealed class ShortsSettings
{
    public const string Section = "Shorts";

    /// <summary>Where the "Vertical shorts" workflow puts the shorts (a folder of the VPS, mounted read-only).</summary>
    public string Directory { get; set; } = "/data/shorts";
}

/// <summary>A short ready to post, and the text to post with it.</summary>
public sealed record ShortFile(string Name, long Size, DateTime CreatedAt, string? Title, string? Caption);

/// <summary>
/// The vertical shorts the workflow filmed, for the administration: listed newest first with
/// their caption, and served one by one. Only plain file names of the folder are served.
/// </summary>
public sealed class ShortsLibrary(ShortsSettings settings)
{
    private const int MaxCaption = 4000;

    public IReadOnlyList<ShortFile> List()
    {
        var folder = new DirectoryInfo(settings.Directory);
        if (!folder.Exists)
            return [];
        return folder.EnumerateFiles("*.mp4").OrderByDescending(f => f.LastWriteTimeUtc).Take(200).Select(f =>
        {
            var caption = Caption(Path.ChangeExtension(f.FullName, ".txt"));
            return new ShortFile(f.Name, f.Length, f.LastWriteTimeUtc, caption?.Split('\n')[0].Trim(), caption);
        }).ToList();
    }

    /// <summary>The path of a short or its caption, or null for any other name.</summary>
    public string? PathOf(string name)
    {
        if (name != System.IO.Path.GetFileName(name) || !(name.EndsWith(".mp4", StringComparison.Ordinal) || name.EndsWith(".txt", StringComparison.Ordinal))
            || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            return null;
        var path = System.IO.Path.Combine(settings.Directory, name);
        return File.Exists(path) ? path : null;
    }

    private static string? Caption(string path)
    {
        if (!File.Exists(path))
            return null;
        var text = File.ReadAllText(path);
        return text.Length <= MaxCaption ? text : text[..MaxCaption];
    }
}
