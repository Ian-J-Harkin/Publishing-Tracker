using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Common.Interfaces;

/// <summary>
/// Parses one source-and-format-specific statement file into normalized <see cref="RevenueEvent"/>
/// rows (R-Phase 1 Epic 1.3, ADR 0006). One implementation per (<see cref="Source"/>,
/// <see cref="FormatVersion"/>) pair, resolved at import time via <see cref="IStatementParserRegistry"/>
/// rather than any single parser trying to handle every format revision.
/// </summary>
public interface IStatementParser
{
    /// <summary>The statement source this parser handles, e.g. "KDP" or "D2D".</summary>
    string Source { get; }

    /// <summary>The specific format revision this parser was built and tested against, e.g. "v1".</summary>
    string FormatVersion { get; }

    /// <summary>
    /// Parses the file into normalized <see cref="RevenueEvent"/> rows. Throws
    /// <see cref="PublishingTracker.Domain.Exceptions.StatementParseException"/> if the file's
    /// structure doesn't match this parser's expectations - never returns a partial or guessed
    /// result for a structural mismatch.
    /// </summary>
    Task<IReadOnlyList<RevenueEvent>> ParseAsync(
        int tenantId,
        int importJobId,
        Stream content,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves the correct <see cref="IStatementParser"/> for a declared (source, format version) pair.
/// A file whose declared format has no registered parser must fail loudly - caller is expected to
/// mark the import job failed and route it to review, never to fall back to guessing a parser.
/// </summary>
public interface IStatementParserRegistry
{
    IStatementParser? Resolve(string source, string formatVersion);
}
