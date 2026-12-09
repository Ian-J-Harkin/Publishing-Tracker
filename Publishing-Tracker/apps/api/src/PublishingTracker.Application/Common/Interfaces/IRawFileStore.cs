namespace PublishingTracker.Application.Common.Interfaces;

public record RawFileStoreResult(string StorageKey, string ContentHash, long SizeBytes);

/// <summary>
/// Durable retention for raw uploaded statement files (R-Phase 0 Epic 0.2), kept separate
/// from the ephemeral working copy used for parsing. The local-disk implementation is a
/// stand-in for a real Blob Storage container; swap the implementation, not the call sites,
/// when cloud storage is actually provisioned.
/// </summary>
public interface IRawFileStore
{
    /// <summary>
    /// Saves the file and returns its storage details, or null if retention is disabled via
    /// config (rollback mechanism: "ImportRetention:Enabled" = false) - the caller should then
    /// skip writing a RawStatementFile row and proceed exactly as it did before this feature.
    /// </summary>
    Task<RawFileStoreResult?> SaveAsync(int tenantId, string fileName, Stream content, CancellationToken cancellationToken = default);
}
