using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Attachments;

public sealed record ValidatedAttachmentFile(
    string SafeOriginalFileName,
    string Extension,
    string CanonicalContentType,
    long SizeBytes,
    string Sha256Hash
);

public sealed class AttachmentValidator(IOptions<AttachmentOptions> options)
{
    private static readonly Dictionary<string, (string[] MimeTypes, string CanonicalMime)> SupportedFormats =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = (["application/pdf"], "application/pdf"),
            [".png"] = (["image/png"], "image/png"),
            [".jpg"] = (["image/jpeg", "image/pjpeg"], "image/jpeg"),
            [".jpeg"] = (["image/jpeg", "image/pjpeg"], "image/jpeg"),
            [".docx"] = (["application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/zip"], "application/vnd.openxmlformats-officedocument.wordprocessingml.document")
        };

    public async Task<(bool IsValid, ValidatedAttachmentFile? Metadata, string? ErrorMessage)> ValidateAsync(
        string? rawFileName,
        string? contentType,
        Stream contentStream,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var maxBytes = settings.MaxFileSizeBytes > 0 ? settings.MaxFileSizeBytes : 10 * 1024 * 1024;

        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            return (false, null, "Attachment file name is required.");
        }

        if (rawFileName.Contains('/') || rawFileName.Contains('\\') || rawFileName.Contains(".."))
        {
            return (false, null, "Attachment file name contains invalid path characters.");
        }

        var safeName = Path.GetFileName(rawFileName).Trim();
        if (string.IsNullOrWhiteSpace(safeName) || safeName.Length > 255)
        {
            return (false, null, "Attachment file name is invalid or exceeds 255 characters.");
        }

        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        var allowedExts = settings.AllowedExtensions is { Length: > 0 }
            ? settings.AllowedExtensions.Select(e => e.ToLowerInvariant()).ToHashSet()
            : [".pdf", ".png", ".jpg", ".jpeg", ".docx"];

        if (string.IsNullOrEmpty(ext) || !allowedExts.Contains(ext) || !SupportedFormats.TryGetValue(ext, out var formatInfo))
        {
            return (false, null, $"Unsupported file extension '{ext}'. Allowed types: {string.Join(", ", allowedExts.Order())}.");
        }

        var normalizedMime = (contentType ?? string.Empty).Split(';')[0].Trim();
        if (string.IsNullOrWhiteSpace(normalizedMime) ||
            !formatInfo.MimeTypes.Contains(normalizedMime, StringComparer.OrdinalIgnoreCase))
        {
            return (false, null, $"Invalid MIME type '{normalizedMime}' for '{ext}' file.");
        }

        if (!contentStream.CanSeek)
        {
            return (false, null, "Attachment stream must be seekable for signature verification.");
        }

        var size = contentStream.Length;
        if (size <= 0)
        {
            return (false, null, "Attachment file cannot be empty.");
        }

        if (size > maxBytes)
        {
            return (false, null, $"Attachment exceeds maximum allowed size of {maxBytes / (1024 * 1024)} MB.");
        }

        contentStream.Position = 0;
        if (!await HasValidSignatureAsync(ext, contentStream, cancellationToken))
        {
            return (false, null, $"File content does not match the expected binary signature for '{ext}'.");
        }

        contentStream.Position = 0;
        var hashBytes = await SHA256.HashDataAsync(contentStream, cancellationToken);
        var sha256 = Convert.ToHexStringLower(hashBytes);
        contentStream.Position = 0;

        return (true, new ValidatedAttachmentFile(
            safeName,
            ext,
            formatInfo.CanonicalMime,
            size,
            sha256), null);
    }

    private static async Task<bool> HasValidSignatureAsync(string ext, Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length), ct);

        switch (ext)
        {
            case ".pdf":
                return read >= 5
                    && header[0] == 0x25 // %
                    && header[1] == 0x50 // P
                    && header[2] == 0x44 // D
                    && header[3] == 0x46 // F
                    && header[4] == 0x2D; // -
            case ".png":
                return read >= 8
                    && header[0] == 0x89
                    && header[1] == 0x50
                    && header[2] == 0x4E
                    && header[3] == 0x47
                    && header[4] == 0x0D
                    && header[5] == 0x0A
                    && header[6] == 0x1A
                    && header[7] == 0x0A;
            case ".jpg":
            case ".jpeg":
                return read >= 3
                    && header[0] == 0xFF
                    && header[1] == 0xD8
                    && header[2] == 0xFF;
            case ".docx":
                if (read < 4 || header[0] != 0x50 || header[1] != 0x4B || header[2] != 0x03 || header[3] != 0x04)
                {
                    return false;
                }

                stream.Position = 0;
                try
                {
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                    var hasContentTypes = archive.Entries.Any(e =>
                        string.Equals(e.FullName, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase));
                    var hasWordDir = archive.Entries.Any(e =>
                        e.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase));
                    return hasContentTypes && hasWordDir;
                }
                catch
                {
                    return false;
                }
            default:
                return false;
        }
    }
}
