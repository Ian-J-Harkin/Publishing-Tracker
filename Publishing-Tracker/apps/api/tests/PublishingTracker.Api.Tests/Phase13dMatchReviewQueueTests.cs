using Microsoft.EntityFrameworkCore;
using Moq;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3d: the MatchReviewQueue entity (ADR 0006) - one row per RevenueEvent that
/// couldn't be matched to an existing catalogue Edition, queued for a publisher admin to resolve
/// by hand rather than auto-creating a placeholder Book/Edition. Nothing here wires the queue up
/// to anything that would populate it from a real import; that's a later story.
/// </summary>
public sealed class Phase13dMatchReviewQueueTests
{
    [Fact]
    public void Create_SetsTenantAndRevenueEventWithPendingStatus()
    {
        var item = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: 42);

        Assert.Equal(1, item.TenantId);
        Assert.Equal(42, item.RevenueEventId);
        Assert.Equal(MatchReviewQueueItem.StatusPending, item.Status);
        Assert.Null(item.ResolvedEditionId);
        Assert.Null(item.ResolvedByUserId);
        Assert.Null(item.ResolvedAt);
    }

    [Fact]
    public void ResolveToEdition_FromPending_SetsResolvedFieldsAndStatus()
    {
        var item = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: 42);

        item.ResolveToEdition(editionId: 7, resolvedByUserId: 3);

        Assert.Equal(MatchReviewQueueItem.StatusResolved, item.Status);
        Assert.Equal(7, item.ResolvedEditionId);
        Assert.Equal(3, item.ResolvedByUserId);
        Assert.NotNull(item.ResolvedAt);
    }

    [Fact]
    public void Dismiss_FromPending_SetsDismissedStatusWithNoEdition()
    {
        var item = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: 42);

        item.Dismiss(resolvedByUserId: 3);

        Assert.Equal(MatchReviewQueueItem.StatusDismissed, item.Status);
        Assert.Null(item.ResolvedEditionId);
        Assert.Equal(3, item.ResolvedByUserId);
        Assert.NotNull(item.ResolvedAt);
    }

    [Fact]
    public void ResolveToEdition_CalledTwice_Throws()
    {
        var item = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: 42);
        item.ResolveToEdition(editionId: 7, resolvedByUserId: 3);

        Assert.Throws<InvalidDomainStateException>(() => item.ResolveToEdition(editionId: 8, resolvedByUserId: 3));
    }

    [Fact]
    public void Dismiss_AfterResolved_Throws()
    {
        var item = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: 42);
        item.ResolveToEdition(editionId: 7, resolvedByUserId: 3);

        Assert.Throws<InvalidDomainStateException>(() => item.Dismiss(resolvedByUserId: 3));
    }

    [Fact]
    public async Task PersistedItem_IsScopedByTenantQueryFilter()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(x => x.TenantId).Returns(1);

        await using var context = new PublishingTrackerDbContext(options, currentUser.Object);

        var job = ImportJob.Create(1, "statement.xlsx");
        job.AssignTenant(1);
        context.Add(job);
        await context.SaveChangesAsync();

        var revenueEvent = RevenueEvent.Create(
            tenantId: 1,
            importJobId: job.Id,
            source: "KDP",
            rawTitle: "Unmatched Title",
            platformName: "Amazon.com",
            periodStart: new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            periodEnd: new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc),
            unitsSold: 1,
            unitsReturned: 0,
            unitsFree: 0,
            currency: "USD",
            netReceiptsOriginalCurrency: 1.00m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet);
        context.Add(revenueEvent);
        await context.SaveChangesAsync();

        var queueItem = MatchReviewQueueItem.Create(tenantId: 1, revenueEventId: revenueEvent.Id);
        context.Add(queueItem);
        await context.SaveChangesAsync();

        var visibleToOwnTenant = await context.MatchReviewQueueItems.CountAsync();
        Assert.Equal(1, visibleToOwnTenant);

        currentUser.SetupGet(x => x.TenantId).Returns(2);
        var visibleToOtherTenant = await context.MatchReviewQueueItems.CountAsync();
        Assert.Equal(0, visibleToOtherTenant);

        context.Database.EnsureDeleted();
    }
}
