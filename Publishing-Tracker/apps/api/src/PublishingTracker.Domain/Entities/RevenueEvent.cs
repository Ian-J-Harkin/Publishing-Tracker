using System;
using PublishingTracker.Domain.Exceptions;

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
    public const string AmountTypeGross = "Gross";
    public const string AmountTypeNet = "Net";
    public const string FxSourceActualBankReceipt = "ActualBankReceipt";
    public const string FxSourceEcbProvisional = "ECBProvisional";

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
    public int UnitsReturned { get; private set; }

    /// <summary>Free/promotional units (e.g. KENP-borrowed or giveaway copies), separate from paid sales.</summary>
    public int UnitsFree { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The amount in <see cref="Currency"/>, exactly as the statement reported it - never a converted figure.</summary>
    public decimal NetReceiptsOriginalCurrency { get; private set; }

    /// <summary>
    /// The <see cref="Currency"/>-to-USD rate applied at ingestion time (R-Phase 1 Epic 1.3i).
    /// Always provisional at this stage - see <see cref="FxSource"/>.
    /// </summary>
    public decimal FxRateApplied { get; private set; }

    /// <summary>
    /// <see cref="FxSourceActualBankReceipt"/> or <see cref="FxSourceEcbProvisional"/> (ADR 0007).
    /// Ingestion (Phase 1) always stamps <see cref="FxSourceEcbProvisional"/>, since no payment has
    /// been matched yet at this point - only Phase 3's payment-matching can ever promote an event
    /// to <see cref="FxSourceActualBankReceipt"/>.
    /// </summary>
    public string FxSource { get; private set; } = string.Empty;

    /// <summary>
    /// <see cref="AmountTypeGross"/> or <see cref="AmountTypeNet"/> (ADR 0007). MVP's royalty basis
    /// is net-receipts-only, so every event is <see cref="AmountTypeNet"/> today; the field exists
    /// so a future list-price (Gross) basis rule isn't a breaking schema change.
    /// </summary>
    public string AmountType { get; private set; } = string.Empty;

    public DateTime CreatedAt { get; private set; }

    /// <summary>
    /// The catalogue Edition this line was matched to (R-Phase 1 Epic 1.3g), by ISBN or an
    /// unambiguous title match. Null until matched; stays null forever if the line was instead
    /// routed to a <see cref="MatchReviewQueueItem"/>.
    /// </summary>
    public int? MatchedEditionId { get; private set; }
    public Edition? MatchedEdition { get; private set; }

    public static RevenueEvent Create(
        int tenantId,
        int importJobId,
        string source,
        string rawTitle,
        string platformName,
        DateTime periodStart,
        DateTime periodEnd,
        int unitsSold,
        int unitsReturned,
        int unitsFree,
        string currency,
        decimal netReceiptsOriginalCurrency,
        decimal fxRateApplied,
        string fxSource,
        string amountType,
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
        if (fxSource != FxSourceActualBankReceipt && fxSource != FxSourceEcbProvisional)
            throw new ArgumentException($"FxSource must be '{FxSourceActualBankReceipt}' or '{FxSourceEcbProvisional}'.", nameof(fxSource));
        if (amountType != AmountTypeGross && amountType != AmountTypeNet)
            throw new ArgumentException($"AmountType must be '{AmountTypeGross}' or '{AmountTypeNet}'.", nameof(amountType));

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
            UnitsReturned = unitsReturned,
            UnitsFree = unitsFree,
            Currency = currency.Trim(),
            NetReceiptsOriginalCurrency = netReceiptsOriginalCurrency,
            FxRateApplied = fxRateApplied,
            FxSource = fxSource,
            AmountType = amountType,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Records the catalogue Edition this line was matched to. Set once per event.</summary>
    public void SetMatchedEdition(int editionId)
    {
        if (MatchedEditionId.HasValue)
            throw new InvalidDomainStateException("RevenueEvent is already matched to an Edition.");

        MatchedEditionId = editionId;
    }

    private RevenueEvent() { }
}
