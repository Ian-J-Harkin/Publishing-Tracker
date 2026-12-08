using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    IQueryable<Tenant> Tenants { get; }
    IQueryable<User> Users { get; }
    IQueryable<UserExternalLogin> UserExternalLogins { get; }
    IQueryable<Book> Books { get; }
    IQueryable<Edition> Editions { get; }
    IQueryable<PlatformEditionMetadata> PlatformEditionMetadata { get; }
    IQueryable<Sale> Sales { get; }
    IQueryable<Platform> Platforms { get; }
    IQueryable<ImportJob> ImportJobs { get; }
    IQueryable<RawStatementFile> RawStatementFiles { get; }
    IQueryable<Contributor> Contributors { get; }
    IQueryable<BookContributor> BookContributors { get; }
    IQueryable<RevenueEvent> RevenueEvents { get; }
    IQueryable<MatchReviewQueueItem> MatchReviewQueueItems { get; }

    void Add<T>(T entity) where T : class;
    void Remove<T>(T entity) where T : class;
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
