using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using PublishingTracker.Application.Common.Interfaces;

namespace PublishingTracker.Infrastructure.Services;

public class LocalRawFileStore : IRawFileStore
{
    private readonly string _baseDir;
    private readonly bool _enabled;

    public LocalRawFileStore(IConfiguration configuration)
    {
        _baseDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "raw_statements"));
        _enabled = configuration.GetValue("ImportRetention:Enabled", true);
    }

    public async Task<RawFileStoreResult?> SaveAsync(int tenantId, string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
            return null;

        var tenantDir = Path.Combine(_baseDir, tenantId.ToString());
        Directory.CreateDirectory(tenantDir);

        var storageKey = $"{tenantId}/{Guid.NewGuid():N}_{fileName}";
        var destinationPath = Path.Combine(_baseDir, storageKey.Replace('/', Path.DirectorySeparatorChar));

        using var sha256 = SHA256.Create();
        long sizeBytes;
        await using (var destination = File.Create(destinationPath))
        {
            await using var hashingStream = new CryptoStream(destination, sha256, CryptoStreamMode.Write, leaveOpen: true);
            await content.CopyToAsync(hashingStream, cancellationToken);
            await hashingStream.FlushFinalBlockAsync(cancellationToken);
            sizeBytes = destination.Length;
        }

        var contentHash = Convert.ToHexStringLower(sha256.Hash!);
        return new RawFileStoreResult(storageKey, contentHash, sizeBytes);
    }
}
