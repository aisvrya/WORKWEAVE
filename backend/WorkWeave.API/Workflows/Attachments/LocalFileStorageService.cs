using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Attachments;

public interface IFileStorageService
{
    Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task<bool> DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default);
}

public sealed class LocalFileStorageService(IOptions<AttachmentOptions> options) : IFileStorageService
{
    private string GetCanonicalRoot()
    {
        var configured = string.IsNullOrWhiteSpace(options.Value.StorageRootPath)
            ? "./storage/attachments"
            : options.Value.StorageRootPath.Trim();
        var fullRoot = Path.GetFullPath(configured);
        Directory.CreateDirectory(fullRoot);
        return fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
    }

    private string ResolveContainedPath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..") || Path.IsPathRooted(storageKey))
        {
            throw new InvalidOperationException("Invalid attachment storage key.");
        }

        var rootWithSep = GetCanonicalRoot();
        var combined = Path.GetFullPath(Path.Combine(rootWithSep, storageKey));
        if (!combined.StartsWith(rootWithSep, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Attachment storage key escapes configured root directory.");
        }

        return combined;
    }

    public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var storageKey = Path.Combine(now.ToString("yyyy"), now.ToString("MM"), $"{Guid.NewGuid():N}.bin");
        var destinationPath = ResolveContainedPath(storageKey);

        var parentDir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        await using var fileStream = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        content.Position = 0;
        await content.CopyToAsync(fileStream, cancellationToken);
        await fileStream.FlushAsync(cancellationToken);

        return storageKey.Replace('\\', '/');
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveContainedPath(storageKey);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public Task<bool> DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveContainedPath(storageKey);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult(false);
        }

        File.Delete(fullPath);
        return Task.FromResult(true);
    }
}
