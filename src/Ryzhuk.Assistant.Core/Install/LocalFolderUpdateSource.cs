namespace Ryzhuk.Assistant.Core.Install;

/// <summary>
/// Lists Velopack full packages (<c>RyzhukAssistant-MAJOR.MINOR.PATCH-full.nupkg</c>) in the owner-configured local folder.
/// Non-recursive; other names, links and non-files are ignored. A missing folder is an empty feed.
/// </summary>
public sealed class LocalFolderUpdateSource : IUpdateSource
{
    private readonly string _folder;

    public LocalFolderUpdateSource(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
    }

    public IReadOnlyList<UpdatePackage> List()
    {
        if (!Directory.Exists(_folder))
        {
            return [];
        }

        var result = new List<UpdatePackage>();
        foreach (var path in Directory.EnumerateFiles(_folder, "*.nupkg", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (!PackageName.TryParse(name, out var version))
            {
                continue;
            }

            if (new FileInfo(path).LinkTarget is not null)
            {
                continue;
            }

            result.Add(new UpdatePackage(version, name, path));
        }

        return result;
    }
}
