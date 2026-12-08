using System;

namespace PublishingTracker.Domain.Entities;

/// <summary>
/// A single normalized sales/royalty line parsed out of a source statement (R-Phase 1 Epic 1.3,
/// ADR 0006). Staged here rather than written directly to <see cref="Sale"/> or any
/// ledger-affecting table, so parsing stays separate from catalogue matching and from royalty
/// allocation - the Ledger module (Phase 2) only ever reads from this table, never from a
/// source-specific format.
/// </summary>
public class RevenueEvent : IEntity
{
    public int Id { get; private set; }
    public int TenantId { get; private set; }
    public Tenant? Tenant { get; private set; }
    public int ImportJobId { get; private set; }
    public ImportJob? ImportJob { get; private set; }

    /// <summary>The statement source this line was parsed from, e.g. "KDP" or "D2D".</summary>
    public string Source { get; private set; } = string.Empty;

    /// <summary>Title exactly as it appeared on the statement, for catalogue matching.</summary>
    public string RawTitle { get; private set; } = string.Empty;
    public string? RawAuthor { get; private set; }
    public string? RawIdentifier { get; private set; }
    public string PlatformName { get; private set; } = string.Empty;
    public string? Format { get; private set; }

    public DateTime PeriodStart { get; private set; }
    public DateTime PeriodEnd { get; private set; }
    public int UnitsSold { get; private set; }
    public int UnitsRefunded { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public static RevenueEvent Create(
        int tenantId,
        int importJobId,
        string source,
        string rawTitle,
        string platformName,
        DateTime periodStart,
        DateTime periodEnd,
        int unitsSold,
        int unitsRefunded,
        string currency,
        decimal amount,
        string? rawAuthor = null,
        string? rawIdentifier = null,
        string? format = null)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Source is required.", nameof(source));
        if (string.IsNullOrWhiteSpace(rawTitle))
            throw new ArgumentException("Raw title is required.", nameof(rawTitle));
        if (string.IsNullOrWhiteSpace(platformName))
            throw new ArgumentException("Platform name is required.", nameof(platformName));
        if (string.IsNullOrWhiteSpace(currency))
            throw new ArgumentException("Currency is required.", nameof(currency));
        if (periodEnd < periodStart)
            throw new ArgumentException("Period end cannot be before period start.", nameof(periodEnd));

        return new RevenueEvent
        {
            TenantId = tenantId,
            ImportJobId = importJobId,
            Source = source.Trim(),
            RawTitle = rawTitle.Trim(),
            RawAuthor = string.IsNullOrWhiteSpace(rawAuthor) ? null : rawAuthor.Trim(),
            RawIdentifier = string.IsNullOrWhiteSpace(rawIdentifier) ? null : rawIdentifier.Trim(),
            PlatformName = platformName.Trim(),
            Format = string.IsNullOrWhiteSpace(format) ? null : format.Trim(),
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            UnitsSold = unitsSold,
            UnitsRefunded = unitsRefunded,
            Currency = currency.Trim(),
            Amount = amount,
            CreatedAt = DateTime.UtcNow
        };
    }

    private RevenueEvent() { }
}
