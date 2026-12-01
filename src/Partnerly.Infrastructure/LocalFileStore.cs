using System.Text.RegularExpressions;
using Partnerly.Application;

namespace Partnerly.Infrastructure;

/// <summary>
/// Stores uploads on a local volume outside wwwroot (Files:Root). Paths are built only from the random hex key, never
/// from a client-supplied name, and are checked to stay under the root.
/// </summary>
internal sealed partial class LocalFileStore : IFileStore
{
    private readonly string root;

    public LocalFileStore(string root)
    {
        this.root = Path.GetFullPath(root);
        Directory.CreateDirectory(this.root);
    }

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex KeyFormat();

    private string PathOf(string key)
    {
        if (!KeyFormat().IsMatch(key)) throw new ArgumentException("Invalid storage key.", nameof(key));
        var path = Path.GetFullPath(Path.Combine(root, key[..2], key));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new ArgumentException("Invalid storage key.", nameof(key));
        return path;
    }

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        try
        {
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await content.CopyToAsync(target, cancellationToken);
            File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public Task<Stream?> OpenAsync(string key)
    {
        var path = PathOf(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null);
    }

    public Task QuarantineAsync(string key)
    {
        var path = PathOf(key);
        if (!File.Exists(path)) return Task.CompletedTask;
        var quarantine = Path.Combine(root, "quarantine");
        Directory.CreateDirectory(quarantine);
        File.Move(path, Path.Combine(quarantine, key), overwrite: true);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key)
    {
        var path = PathOf(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
