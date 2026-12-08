using MediatR;
using Microsoft.Extensions.Logging;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Common.Extensions;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Application.Import.Commands;

/// <summary>
/// The background counterpart to <see cref="ImportCsvCommand"/> for KDP/D2D statements
/// (R-Phase 1 Epic 1.3f/1.3g, ADR 0006): resolves the job's declared parser, rejects a parsed
/// period that overlaps data already staged for this tenant+source (Epic 1.3c, blocking the
/// whole file rather than staging it partially), persists the parsed <see cref="RevenueEvent"/>
/// rows, then tries to match each one to an existing catalogue <see cref="Edition"/> - by ISBN
/// first, falling back to an unambiguous title match - queuing a <see cref="MatchReviewQueueItem"/>
/// for anything it can't confidently resolve, instead of auto-creating a placeholder Book.
/// </summary>
public record ProcessStatementImportCommand(int JobId, string FilePath) : IRequest<Result<ImportJobDto>>;

public class ProcessStatementImportCommandHandler : IRequestHandler<ProcessStatementImportCommand, Result<ImportJobDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly IStatementParserRegistry _parserRegistry;
    private readonly IImportIdempotencyChecker _idempotencyChecker;
    private readonly ILogger<ProcessStatementImportCommandHandler> _logger;

    public ProcessStatementImportCommandHandler(
        IApplicationDbContext db,
        IQueryExecutor queries,
        IStatementParserRegistry parserRegistry,
        IImportIdempotencyChecker idempotencyChecker,
        ILogger<ProcessStatementImportCommandHandler> logger)
    {
        _db = db;
        _queries = queries;
        _parserRegistry = parserRegistry;
        _idempotencyChecker = idempotencyChecker;
        _logger = logger;
    }

    public async Task<Result<ImportJobDto>> Handle(ProcessStatementImportCommand request, CancellationToken cancellationToken)
    {
        var job = await _queries.FirstOrDefaultAsync(_db.ImportJobs.Where(j => j.Id == request.JobId), cancellationToken);
        if (job is null)
        {
            _logger.LogError("Statement import job {JobId} not found in database.", request.JobId);
            return Result<ImportJobDto>.Failure("Job not found");
        }

        try
        {
            var parser = job.Source is null || job.FormatVersion is null
                ? null
                : _parserRegistry.Resolve(job.Source, job.FormatVersion);

            if (parser is null)
            {
                job.MarkFailed($"No parser registered for source '{job.Source}' format '{job.FormatVersion}'.");
            }
            else
            {
                job.MarkProcessing();
                await _db.SaveChangesAsync(cancellationToken);

                IReadOnlyList<RevenueEvent> events;
                await using (var fileStream = new FileStream(request.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    events = await parser.ParseAsync(job.TenantId, job.Id, fileStream, cancellationToken);
                }

                var overlap = await FindOverlappingPeriodAsync(job, events, cancellationToken);
                if (overlap is not null)
                {
                    job.MarkFailed(
                        $"Statement period {overlap.Value.PeriodStart:yyyy-MM-dd} to {overlap.Value.PeriodEnd:yyyy-MM-dd} " +
                        $"overlaps data already imported for source '{job.Source}'. Nothing from this file was staged.");
                }
                else
                {
                    foreach (var evt in events)
                    {
                        _db.Add(evt);
                        job.IncrementProcessed();
                        job.IncrementSuccessful();
                    }
                    await _db.SaveChangesAsync(cancellationToken);

                    await MatchAgainstCatalogueAsync(job.TenantId, events, cancellationToken);

                    job.MarkCompleted();
                }
            }
        }
        catch (StatementParseException ex)
        {
            job.MarkFailed($"Statement parse error: {ex.Message}");
            _logger.LogWarning(ex, "Statement import job {JobId} failed to parse.", request.JobId);
        }
        catch (OperationCanceledException)
        {
            job.MarkCancelled();
            _logger.LogWarning("Statement import job {JobId} was cancelled.", request.JobId);
        }
        catch (Exception ex)
        {
            job.MarkFailed($"Critical error: {ex.Message}");
            _logger.LogError(ex, "Statement import failed for job {JobId}", request.JobId);
        }

        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            if (File.Exists(request.FilePath))
                File.Delete(request.FilePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up temp file {FilePath}", request.FilePath);
        }

        return Result<ImportJobDto>.Success(job.ToDto());
    }

    private async Task<(DateTime PeriodStart, DateTime PeriodEnd)?> FindOverlappingPeriodAsync(
        ImportJob job, IReadOnlyList<RevenueEvent> events, CancellationToken cancellationToken)
    {
        var distinctPeriods = events
            .Select(e => (e.PeriodStart, e.PeriodEnd))
            .Distinct();

        foreach (var period in distinctPeriods)
        {
            if (await _idempotencyChecker.HasOverlappingPeriodAsync(job.TenantId, job.Source!, period.PeriodStart, period.PeriodEnd, cancellationToken))
                return period;
        }

        return null;
    }

    /// <summary>
    /// Tries to match each newly staged event to an existing Edition: by ISBN (RawIdentifier)
    /// first, since that's unambiguous; falling back to title only when exactly one Book has
    /// that title and that Book has exactly one Edition - anything less certain is queued for
    /// manual review rather than guessed.
    /// </summary>
    private async Task MatchAgainstCatalogueAsync(int tenantId, IReadOnlyList<RevenueEvent> events, CancellationToken cancellationToken)
    {
        if (events.Count == 0)
            return;

        var editions = await _queries.ToListAsync(_db.Editions.Where(e => e.TenantId == tenantId), cancellationToken);
        var books = await _queries.ToListAsync(_db.Books.Where(b => b.TenantId == tenantId), cancellationToken);

        foreach (var evt in events)
        {
            var matchedEdition = !string.IsNullOrWhiteSpace(evt.RawIdentifier)
                ? editions.FirstOrDefault(e => string.Equals(e.ISBN, evt.RawIdentifier, StringComparison.OrdinalIgnoreCase))
                : null;

            if (matchedEdition is null)
            {
                var matchingBooks = books
                    .Where(b => string.Equals(b.Title, evt.RawTitle, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (matchingBooks.Count == 1)
                {
                    var bookEditions = editions.Where(e => e.BookId == matchingBooks[0].Id).ToList();
                    if (bookEditions.Count == 1)
                        matchedEdition = bookEditions[0];
                }
            }

            if (matchedEdition is not null)
            {
                evt.SetMatchedEdition(matchedEdition.Id);
            }
            else
            {
                _db.Add(MatchReviewQueueItem.Create(tenantId, evt.Id));
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
