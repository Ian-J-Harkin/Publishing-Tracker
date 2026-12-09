using MediatR;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Common.Extensions;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Import.Models;
using PublishingTracker.Application.Import;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Import.Commands;

public record CreateImportJobCommand(int UserId, string FileName, string FilePath, ColumnMappingDto Mapping) : IRequest<Result<ImportJobDto>>;

public class CreateImportJobCommandHandler : IRequestHandler<CreateImportJobCommand, Result<ImportJobDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly IImportQueue _importQueue;
    private readonly IQueryExecutor _queries;
    private readonly IRawFileStore _rawFileStore;

    public CreateImportJobCommandHandler(IApplicationDbContext db, IImportQueue importQueue, IQueryExecutor queries, IRawFileStore rawFileStore)
    {
        _db = db;
        _importQueue = importQueue;
        _queries = queries;
        _rawFileStore = rawFileStore;
    }

    public async Task<Result<ImportJobDto>> Handle(CreateImportJobCommand request, CancellationToken cancellationToken)
    {
        if (!UploadedFilePathResolver.TryResolve(request.UserId, request.FileName, request.FilePath, out var safeFileName, out var resolvedPath, out var pathError))
            return Result<ImportJobDto>.Failure(pathError!);

        var owner = await _queries.FirstOrDefaultAsync(_db.Users.Where(u => u.Id == request.UserId), cancellationToken);
        if (owner is null)
            return Result<ImportJobDto>.Failure("Unauthorized");

        var job = ImportJob.Create(request.UserId, safeFileName);
        job.AssignTenant(owner.TenantId);
        _db.Add(job);
        await _db.SaveChangesAsync(cancellationToken);

        // Retain the original file before any parse attempt (R-Phase 0 Epic 0.2), so a failed or
        // disputed import can still be re-inspected or replayed from the exact uploaded bytes.
        // Rollback: "ImportRetention:Enabled" = false skips this and falls back to the prior
        // delete-after-processing behavior, with no schema rollback needed.
        await using (var uploadedFile = File.OpenRead(resolvedPath))
        {
            var stored = await _rawFileStore.SaveAsync(owner.TenantId, safeFileName, uploadedFile, cancellationToken);
            if (stored is not null)
            {
                var rawFile = RawStatementFile.Create(owner.TenantId, job.Id, safeFileName, stored.StorageKey, stored.ContentHash, stored.SizeBytes);
                _db.Add(rawFile);
                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        await _importQueue.EnqueueAsync(new ImportRequest(request.UserId, job.Id, resolvedPath, safeFileName, request.Mapping), cancellationToken);

        return Result<ImportJobDto>.Success(job.ToDto());
    }
}
