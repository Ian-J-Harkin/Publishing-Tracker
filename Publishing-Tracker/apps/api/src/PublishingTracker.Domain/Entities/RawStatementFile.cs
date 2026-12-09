using System;

namespace PublishingTracker.Domain.Entities;

/// <summary>
/// An unaltered copy of an uploaded statement file, retained before any parse attempt
/// (R-Phase 0 Epic 0.2) so a failed or disputed import can be re-inspected or replayed
/// from the exact bytes the publisher uploaded, not from whatever survived parsing.
/// </summary>
public class RawStatementFile : IEntity
{
    public int Id { get; private set; }
    public int TenantId { get; private set; }
    public Tenant? Tenant { get; private set; }
    public int ImportJobId { get; private set; }
    public ImportJob? ImportJob { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string ContentHash { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public DateTime RetainedAt { get; private set; }

    public static RawStatementFile Create(
        int tenantId,
        int importJobId,
        string fileName,
        string storageKey,
        string contentHash,
        long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("File name cannot be empty.", nameof(fileName));
        if (string.IsNullOrWhiteSpace(storageKey))
            throw new ArgumentException("Storage key cannot be empty.", nameof(storageKey));
        if (string.IsNullOrWhiteSpace(contentHash))
            throw new ArgumentException("Content hash cannot be empty.", nameof(contentHash));

        return new RawStatementFile
        {
            TenantId = tenantId,
            ImportJobId = importJobId,
            FileName = fileName,
            StorageKey = storageKey,
            ContentHash = contentHash,
            SizeBytes = sizeBytes,
            RetainedAt = DateTime.UtcNow
        };
    }

    private RawStatementFile() { }
}
