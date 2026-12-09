using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Import.Commands;
using PublishingTracker.Application.Import.Models;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Services;
using PublishingTracker.Infrastructure.Services.Statements;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3e/1.3f/1.3g: wiring the versioned ingestion pipeline (parser registry,
/// idempotency checks, catalogue matching, MatchReviewQueue) into an actual upload path, parallel
/// to the generic CSV commands (CreateImportJobCommand/ImportCsvCommand) this doesn't touch.
/// </summary>
public sealed class Phase13efgStatementWiringTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly IImportIdempotencyChecker _idempotencyChecker;

    public Phase13efgStatementWiringTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var currentUser = new Mock<ICurrentUserService>();
        _context = new PublishingTrackerDbContext(options, currentUser.Object);
        _queries = new QueryExecutor();
        _idempotencyChecker = new ImportIdempotencyChecker(_context, _queries);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private sealed class FakeParser : IStatementParser
    {
        private readonly Func<int, int, IReadOnlyList<RevenueEvent>> _factory;

        public FakeParser(string source, string formatVersion, Func<int, int, IReadOnlyList<RevenueEvent>> factory)
        {
            Source = source;
            FormatVersion = formatVersion;
            _factory = factory;
        }

        public string Source { get; }
        public string FormatVersion { get; }

        public Task<IReadOnlyList<RevenueEvent>> ParseAsync(int tenantId, int importJobId, Stream content, CancellationToken cancellationToken = default)
            => Task.FromResult(_factory(tenantId, importJobId));
    }

    private sealed class ThrowingParser : IStatementParser
    {
        public ThrowingParser(string source, string formatVersion)
        {
            Source = source;
            FormatVersion = formatVersion;
        }

        public string Source { get; }
        public string FormatVersion { get; }

        public Task<IReadOnlyList<RevenueEvent>> ParseAsync(int tenantId, int importJobId, Stream content, CancellationToken cancellationToken = default)
            => throw new StatementParseException("boom");
    }

    private static string CreateTempFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xlsx");
        File.WriteAllText(path, "fake-statement-bytes");
        return path;
    }

    // ── 1.3e: CreateStatementImportJobCommand ───────────────────────

    [Fact]
    public async Task CreateStatementImportJobCommand_WithRegisteredParser_CreatesJobRetainsFileAndEnqueues()
    {
        var owner = User.Create("statement-owner@example.test", "hash", "Statement", "Owner");
        _context.Users.Add(owner);
        await _context.SaveChangesAsync();

        var registry = new StatementParserRegistry([new FakeParser("KDP", "v1", (_, _) => [])]);
        var queue = new Mock<IStatementImportQueue>();
        var rawFileStore = new LocalRawFileStore(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var handler = new CreateStatementImportJobCommandHandler(_context, _queries, rawFileStore, registry, _idempotencyChecker, queue.Object);

        var fileName = $"{Guid.NewGuid():N}.xlsx";
        var tempPath = Path.Combine(Path.GetTempPath(), fileName);
        await File.WriteAllTextAsync(tempPath, "fake-statement-bytes");

        try
        {
            var result = await handler.Handle(new CreateStatementImportJobCommand(owner.Id, fileName, tempPath, "KDP", "v1"), CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("Queued", result.Value!.Status);
            Assert.Equal(1, await _context.ImportJobs.CountAsync());
            Assert.Equal(1, await _context.RawStatementFiles.CountAsync());

            var job = await _context.ImportJobs.SingleAsync();
            Assert.Equal("KDP", job.Source);
            Assert.Equal("v1", job.FormatVersion);

            queue.Verify(q => q.EnqueueAsync(
                It.Is<StatementImportRequest>(r => r.JobId == job.Id && r.FilePath == tempPath),
                It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task CreateStatementImportJobCommand_WithUnregisteredSource_ReturnsFailure_AndCreatesNoJob()
    {
        var owner = User.Create("statement-owner-2@example.test", "hash", "Statement", "Owner");
        _context.Users.Add(owner);
        await _context.SaveChangesAsync();

        var registry = new StatementParserRegistry([new FakeParser("KDP", "v1", (_, _) => [])]);
        var queue = new Mock<IStatementImportQueue>();
        var rawFileStore = new LocalRawFileStore(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var handler = new CreateStatementImportJobCommandHandler(_context, _queries, rawFileStore, registry, _idempotencyChecker, queue.Object);

        var fileName = $"{Guid.NewGuid():N}.xlsx";
        var tempPath = Path.Combine(Path.GetTempPath(), fileName);
        await File.WriteAllTextAsync(tempPath, "fake-statement-bytes");

        try
        {
            var result = await handler.Handle(new CreateStatementImportJobCommand(owner.Id, fileName, tempPath, "D2D", "v1"), CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(0, await _context.ImportJobs.CountAsync());
            queue.Verify(q => q.EnqueueAsync(It.IsAny<StatementImportRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task CreateStatementImportJobCommand_WithDuplicateContent_MarksJobFailed_AndDoesNotEnqueueSecondTime()
    {
        var owner = User.Create("statement-owner-3@example.test", "hash", "Statement", "Owner");
        _context.Users.Add(owner);
        await _context.SaveChangesAsync();

        var registry = new StatementParserRegistry([new FakeParser("KDP", "v1", (_, _) => [])]);
        var queue = new Mock<IStatementImportQueue>();
        var rawFileStore = new LocalRawFileStore(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var handler = new CreateStatementImportJobCommandHandler(_context, _queries, rawFileStore, registry, _idempotencyChecker, queue.Object);

        var firstFileName = $"{Guid.NewGuid():N}.xlsx";
        var firstTempPath = Path.Combine(Path.GetTempPath(), firstFileName);
        await File.WriteAllTextAsync(firstTempPath, "identical-bytes");

        var secondFileName = $"{Guid.NewGuid():N}.xlsx";
        var secondTempPath = Path.Combine(Path.GetTempPath(), secondFileName);
        await File.WriteAllTextAsync(secondTempPath, "identical-bytes");

        try
        {
            var first = await handler.Handle(new CreateStatementImportJobCommand(owner.Id, firstFileName, firstTempPath, "KDP", "v1"), CancellationToken.None);
            Assert.True(first.IsSuccess);
            Assert.Equal("Queued", first.Value!.Status);

            var second = await handler.Handle(new CreateStatementImportJobCommand(owner.Id, secondFileName, secondTempPath, "KDP", "v1"), CancellationToken.None);

            Assert.True(second.IsSuccess);
            Assert.Equal("Failed", second.Value!.Status);
            Assert.Contains("identical file", second.Value.ErrorLog);
            Assert.Equal(2, await _context.ImportJobs.CountAsync());

            queue.Verify(q => q.EnqueueAsync(It.IsAny<StatementImportRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (File.Exists(firstTempPath)) File.Delete(firstTempPath);
            if (File.Exists(secondTempPath)) File.Delete(secondTempPath);
        }
    }

    // ── 1.3f/1.3g: ProcessStatementImportCommand ────────────────────

    private async Task<ImportJob> CreateJobAsync(int tenantId, string source, string formatVersion)
    {
        var job = ImportJob.Create(1, "statement.xlsx");
        job.AssignTenant(tenantId);
        job.DeclareFormat(source, formatVersion);
        _context.Add(job);
        await _context.SaveChangesAsync();
        return job;
    }

    private static RevenueEvent MakeEvent(int tenantId, int jobId, string? rawIdentifier, string rawTitle,
        DateTime? periodStart = null, DateTime? periodEnd = null) =>
        RevenueEvent.Create(
            tenantId: tenantId,
            importJobId: jobId,
            source: "KDP",
            rawTitle: rawTitle,
            platformName: "Amazon.com",
            periodStart: periodStart ?? new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            periodEnd: periodEnd ?? new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc),
            unitsSold: 1,
            unitsReturned: 0,
            unitsFree: 0,
            currency: "USD",
            netReceiptsOriginalCurrency: 1.00m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet,
            rawIdentifier: rawIdentifier);

    [Fact]
    public async Task ProcessStatementImportCommand_WithIsbnMatch_SetsMatchedEditionAndNoQueueItem()
    {
        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        var edition = book.AddEdition(EditionFormat.Paperback, isbn: "9780000000025");
        _context.Add(book);
        await _context.SaveChangesAsync();

        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([
            new FakeParser("KDP", "v1", (tenantId, jobId) => [MakeEvent(tenantId, jobId, "9780000000025", "Trade Winds")])
        ]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("Completed", result.Value!.Status);

            var evt = await _context.RevenueEvents.SingleAsync();
            Assert.Equal(edition.Id, evt.MatchedEditionId);
            Assert.Equal(0, await _context.MatchReviewQueueItems.CountAsync());
            Assert.False(File.Exists(tempPath));
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WithNoIsbnButSingleBookSingleEdition_FallsBackToTitleMatch()
    {
        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        var edition = book.AddEdition(EditionFormat.Ebook, isbn: null);
        _context.Add(book);
        await _context.SaveChangesAsync();

        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([
            new FakeParser("KDP", "v1", (tenantId, jobId) => [MakeEvent(tenantId, jobId, rawIdentifier: null, rawTitle: "Trade Winds")])
        ]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.Equal("Completed", result.Value!.Status);
            var evt = await _context.RevenueEvents.SingleAsync();
            Assert.Equal(edition.Id, evt.MatchedEditionId);
            Assert.Equal(0, await _context.MatchReviewQueueItems.CountAsync());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WithAmbiguousTitleMatch_QueuesForReview()
    {
        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        book.AddEdition(EditionFormat.Ebook, isbn: null);
        book.AddEdition(EditionFormat.Paperback, isbn: null);
        _context.Add(book);
        await _context.SaveChangesAsync();

        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([
            new FakeParser("KDP", "v1", (tenantId, jobId) => [MakeEvent(tenantId, jobId, rawIdentifier: null, rawTitle: "Trade Winds")])
        ]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.Equal("Completed", result.Value!.Status);
            var evt = await _context.RevenueEvents.SingleAsync();
            Assert.Null(evt.MatchedEditionId);

            var queueItem = await _context.MatchReviewQueueItems.SingleAsync();
            Assert.Equal(evt.Id, queueItem.RevenueEventId);
            Assert.Equal(MatchReviewQueueItem.StatusPending, queueItem.Status);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WithNoMatchAtAll_QueuesForReview()
    {
        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([
            new FakeParser("KDP", "v1", (tenantId, jobId) => [MakeEvent(tenantId, jobId, rawIdentifier: "0000000000", rawTitle: "Unknown Title")])
        ]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            var evt = await _context.RevenueEvents.SingleAsync();
            Assert.Null(evt.MatchedEditionId);
            Assert.Equal(1, await _context.MatchReviewQueueItems.CountAsync());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WithOverlappingPeriod_MarksJobFailed_AndStagesNothing()
    {
        var seedJob = await CreateJobAsync(1, "KDP", "v1");
        var seeded = RevenueEvent.Create(1, seedJob.Id, "KDP", "Existing Title", "Amazon.com",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc),
            1, 0, 0, "USD", 1.00m, 1.0m, RevenueEvent.FxSourceEcbProvisional, RevenueEvent.AmountTypeNet);

        _context.Add(seeded);
        await _context.SaveChangesAsync();

        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([
            new FakeParser("KDP", "v1", (tenantId, jobId) => [MakeEvent(tenantId, jobId, "9780000000025", "Trade Winds",
                periodStart: new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
                periodEnd: new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc))])
        ]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.Equal("Failed", result.Value!.Status);
            Assert.Contains("overlaps", result.Value.ErrorLog);
            Assert.Equal(1, await _context.RevenueEvents.CountAsync()); // only the pre-seeded one
            Assert.Equal(0, await _context.MatchReviewQueueItems.CountAsync());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WhenParserThrowsStatementParseException_MarksJobFailed()
    {
        var job = await CreateJobAsync(1, "KDP", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([new ThrowingParser("KDP", "v1")]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.Equal("Failed", result.Value!.Status);
            Assert.Contains("boom", result.Value.ErrorLog);
            Assert.Equal(0, await _context.RevenueEvents.CountAsync());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task ProcessStatementImportCommand_WithNoRegisteredParserForJobsFormat_MarksJobFailed()
    {
        var job = await CreateJobAsync(1, "D2D", "v1");
        var tempPath = CreateTempFile();

        var registry = new StatementParserRegistry([new FakeParser("KDP", "v1", (_, _) => [])]);
        var handler = new ProcessStatementImportCommandHandler(_context, _queries, registry, _idempotencyChecker, NullLogger<ProcessStatementImportCommandHandler>.Instance);

        try
        {
            var result = await handler.Handle(new ProcessStatementImportCommand(job.Id, tempPath), CancellationToken.None);

            Assert.Equal("Failed", result.Value!.Status);
            Assert.Contains("No parser registered", result.Value.ErrorLog);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
