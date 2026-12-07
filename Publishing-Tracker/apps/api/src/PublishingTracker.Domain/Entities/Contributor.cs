using System;
using System.Collections.Generic;

namespace PublishingTracker.Domain.Entities;

/// <summary>
/// A role a <see cref="Contributor"/> can hold on a work (R-Phase 1 Epic 1.2, brief §4.1).
/// </summary>
public enum ContributorRole
{
    Author,
    CoAuthor,
    Translator,
    Illustrator,
    Narrator
}

/// <summary>
/// A person credited on one or more works, structured separately from <see cref="Book.Author"/>
/// (kept as free text for backward compatibility with existing reporting). A tenant's
/// contributors are shared across their catalogue - the same translator or narrator can be
/// attached to many books without re-entering their name each time.
/// </summary>
public class Contributor : IEntity
{
    public int Id { get; private set; }
    public int TenantId { get; private set; }
    public Tenant? Tenant { get; private set; }
    public string Name { get; private set; } = string.Empty;

    public List<BookContributor> BookContributors { get; private set; } = new();

    private Contributor() { }

    public static Contributor Create(int tenantId, string name)
    {
        if (tenantId <= 0)
            throw new ArgumentException("Contributor must be assigned to a tenant.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name is required.", nameof(name));

        return new Contributor
        {
            TenantId = tenantId,
            Name = name.Trim()
        };
    }
}

/// <summary>
/// The many-to-many link between a <see cref="Book"/> and a <see cref="Contributor"/>, carrying
/// the role that contributor held on that specific work (the same person can hold different
/// roles on different books - e.g. author on one, translator on another).
/// </summary>
public class BookContributor : IEntity
{
    public int Id { get; private set; }
    public int TenantId { get; private set; }
    public int BookId { get; private set; }
    public Book? Book { get; private set; }
    public int ContributorId { get; private set; }
    public Contributor? Contributor { get; private set; }
    public ContributorRole Role { get; private set; }

    private BookContributor() { }

    public static BookContributor Create(int tenantId, int bookId, int contributorId, ContributorRole role)
    {
        if (tenantId <= 0)
            throw new ArgumentException("BookContributor must be assigned to a tenant.", nameof(tenantId));

        return new BookContributor
        {
            TenantId = tenantId,
            BookId = bookId,
            ContributorId = contributorId,
            Role = role
        };
    }
}
