using MediatR;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Common.Extensions;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Import.Models;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Import.Commands;

/// <summary>
/// The upload entry point for a KDP/D2D statement (R-Phase 1 Epic 1.3e, ADR 0006) - the
/// counterpart to <see cref="CreateImportJobCommand"/> for sources with a registered
/// <see cref="IStatementParser"/>, so the admin declares a source/format instead of mapping
/// columns by hand. Rejects an unsupported source/format and an exact duplicate file (by content
/// hash, reusing <see cref="IImportIdempotencyChecker"/> from Epic 1.3c) before the job is ever
/// queued for parsing.
/// </summary>
public record CreateStatementImportJobCommand(int UserId, string FileName, string FilePath, string Source, string FormatVersion)
    : IRequest<Result<ImportJobDto>>;

public class CreateStatementImportJobCommandHandler : IRequestHandler<CreateStatementImportJobCommand, Result<ImportJobDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly IRawFileStore _rawFileStore;
    private readonly IStatementParserRegistry _parserRegistry;
    private readonly IImportIdempotencyChecker _idempotencyChecker;
    private readonly IStatementImportQueue _statementImportQueue;

    public CreateStatementImportJobCommandHandler(
        IApplicationDbContext db,
        IQueryExecutor queries,
        IRawFileStore rawFileStore,
        IStatementParserRegistry parserRegistry,
        IImportIdempotencyChecker idempotencyChecker,
        IStatementImportQueue statementImportQueue)
    {
        _db = db;
        _queries = queries;
        _rawFileStore = rawFileStore;
        _parserRegistry = parserRegistry;
        _idempotencyChecker = idempotencyChecker;
        _statementImportQueue = statementImportQueue;
    }

    public async Task<Result<ImportJobDto>> Handle(CreateStatementImportJobCommand request, CancellationToken cancellationToken)
    {
        if (!UploadedFilePathResolver.TryResolve(request.UserId, request.FileName, request.FilePath, out var safeFileName, out var resolvedPath, out var pathError))
            return Result<ImportJobDto>.Failure(pathError!);

        if (_parserRegistry.Resolve(request.Source, request.FormatVersion) is null)
            return Result<ImportJobDto>.Failure($"No parser registered for source '{request.Source}' format '{request.FormatVersion}'.");

        var owner = await _queries.FirstOrDefaultAsync(_db.Users.Where(u => u.Id == request.UserId), cancellationToken);
        if (owner is null)
            return Result<ImportJobDto>.Failure("Unauthorized");

        var job = ImportJob.Create(request.UserId, safeFileName);
        job.AssignTenant(owner.TenantId);
        job.DeclareFormat(request.Source, request.FormatVersion);
        _db.Add(job);
        await _db.SaveChangesAsync(cancellationToken);

        // Retain the original file before any parse attempt, same as the generic CSV path (R-Phase 0 Epic 0.2).
        await using (var uploadedFile = File.OpenRead(resolvedPath))
        {
            var stored = await _rawFileStore.SaveAsync(owner.TenantId, safeFileName, uploadedFile, cancellationToken);
            if (stored is not null)
            {
                // Checked before this upload's own RawStatementFile row is written below, so the
                // row we're about to add can never match itself as a "duplicate".
                var isDuplicate = await _idempotencyChecker.IsDuplicateContentAsync(owner.TenantId, request.Source, stored.ContentHash, cancellationToken);

                var rawFile = RawStatementFile.Create(owner.TenantId, job.Id, safeFileName, stored.StorageKey, stored.ContentHash, stored.SizeBytes);
                _db.Add(rawFile);
                await _db.SaveChangesAsync(cancellationToken);

                if (isDuplicate)
                {
                    job.MarkFailed($"An identical file has already been imported for source '{request.Source}'. Re-upload skipped.");
                    await _db.SaveChangesAsync(cancellationToken);
                    return Result<ImportJobDto>.Success(job.ToDto());
                }
            }
        }

        await _statementImportQueue.EnqueueAsync(new StatementImportRequest(request.UserId, job.Id, resolvedPath, safeFileName), cancellationToken);

        return Result<ImportJobDto>.Success(job.ToDto());
    }
}
