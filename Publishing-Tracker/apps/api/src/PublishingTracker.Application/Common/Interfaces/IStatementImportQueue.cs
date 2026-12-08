using PublishingTracker.Application.Import.Models;

namespace PublishingTracker.Application.Common.Interfaces;

/// <summary>
/// Queues a KDP/D2D statement for background parsing (R-Phase 1 Epic 1.3e), parallel to
/// <see cref="IImportQueue"/>'s generic CSV path - a separate queue because statement jobs carry
/// no <see cref="PublishingTracker.Application.Common.Dtos.ColumnMappingDto"/> and are processed
/// with <see cref="IStatementParser"/> instead of <see cref="ICsvReader"/>.
/// </summary>
public interface IStatementImportQueue
{
    ValueTask EnqueueAsync(StatementImportRequest request, CancellationToken cancellationToken = default);
}
