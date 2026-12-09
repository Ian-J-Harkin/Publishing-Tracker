using System;
using System.Collections.Generic;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Domain.Entities;

public class Book : IEntity
{
    public int Id { get; private set; }
    public int UserId { get; private set; }
    public int TenantId { get; private set; }
    public Tenant? Tenant { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Author { get; private set; } = string.Empty;
    public string? SeriesName { get; private set; }
    public int? SeriesNumber { get; private set; }
    public string? Genre { get; private set; }
    public string? Description { get; private set; }
    public string? CoverImageUrl { get; private set; }
    
    [Auditable(isCreationTime: true)]
    public DateTime CreatedAt { get; private set; }

    [Auditable]
    public DateTime UpdatedAt { get; private set; }

    // Navigation properties
    public User User { get; private set; } = null!;
    public List<Edition> Editions { get; private set; } = new();
    public List<Sale> Sales { get; private set; } = new();
    public List<BookContributor> Contributors { get; private set; } = new();

    // Private constructor for EF Core
    private Book() { }

    // Factory method enforcing invariants
    public Book(int userId, string title, string author, 
        string? seriesName = null, int? seriesNumber = null, 
        string? genre = null, string? description = null, 
        string? coverImageUrl = null)
    {
        if (string.IsNullOrWhiteSpace(title)) 
            throw new ArgumentException("Title is required", nameof(title));
        if (string.IsNullOrWhiteSpace(author)) 
            throw new ArgumentException("Author is required", nameof(author));

        UserId = userId;
        Title = title;
        Author = author;
        SeriesName = seriesName;
        SeriesNumber = seriesNumber;
        Genre = genre;
        Description = description;
        CoverImageUrl = coverImageUrl;
    }
    
    public void Update(string title, string author, 
        string? seriesName, int? seriesNumber, 
        string? genre, string? description, 
        string? coverImageUrl)
    {
        if (string.IsNullOrWhiteSpace(title)) 
            throw new ArgumentException("Title cannot be empty.", nameof(title));
        if (string.IsNullOrWhiteSpace(author)) 
            throw new ArgumentException("Author cannot be empty.", nameof(author));
            
        Title = title;
        Author = author;
        SeriesName = seriesName;
        SeriesNumber = seriesNumber;
        Genre = genre;
        Description = description;
        CoverImageUrl = coverImageUrl;
    }

    public void VerifyOwnership(int userId)
    {
        if (UserId != userId)
            throw new InvalidDomainStateException("User does not own this book.");
    }

    /// <summary>
    /// Assigns this book to a tenant (R-Phase 1), establishing the isolation boundary
    /// enforced by the EF global query filter. Set once, right after construction.
    /// </summary>
    public void AssignTenant(Tenant tenant)
    {
        if (Tenant is not null || TenantId != 0)
            throw new InvalidDomainStateException("Book is already assigned to a tenant.");
        Tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
    }

    /// <summary>Assigns this book to an already-persisted tenant, by id.</summary>
    public void AssignTenant(int tenantId)
    {
        if (Tenant is not null || TenantId != 0)
            throw new InvalidDomainStateException("Book is already assigned to a tenant.");
        TenantId = tenantId;
    }

    public Edition AddEdition(EditionFormat format, string? isbn = null, 
        DateTime? publicationDate = null, decimal? basePrice = null,
        int? pageCount = null, string? dimensions = null, decimal? fileSize = null,
        string? narrator = null, TimeSpan? duration = null)
    {
        if (TenantId == 0)
            throw new InvalidDomainStateException("Book must be assigned to a tenant before adding editions.");

        var edition = new Edition(
            bookId: Id,
            tenantId: TenantId,
            format: format,
            isbn: isbn,
            publicationDate: publicationDate,
            basePrice: basePrice,
            pageCount: pageCount,
            dimensions: dimensions,
            fileSize: fileSize,
            narrator: narrator,
            duration: duration);
        Editions.Add(edition);
        return edition;
    }

    /// <summary>
    /// Attaches an already-persisted <see cref="Contributor"/> to this work with a role
    /// (R-Phase 1 Epic 1.2). The free-text <see cref="Author"/> field is untouched - this is
    /// additive structured data, not a replacement for it.
    /// </summary>
    public BookContributor AddContributor(int contributorId, ContributorRole role)
    {
        if (TenantId == 0)
            throw new InvalidDomainStateException("Book must be assigned to a tenant before adding contributors.");

        var bookContributor = BookContributor.Create(TenantId, Id, contributorId, role);
        Contributors.Add(bookContributor);
        return bookContributor;
    }
}
