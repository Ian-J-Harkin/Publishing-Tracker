namespace PublishingTracker.Domain.Exceptions;

/// <summary>
/// Thrown when a statement file's structure doesn't match what its declared (Source,
/// FormatVersion) parser expects (R-Phase 1 Epic 1.3, ADR 0006). The caller is expected to mark
/// the import job failed and route it to review, never to catch this and fall back to a guess.
/// </summary>
public class StatementParseException : Exception
{
    public StatementParseException(string message) : base(message)
    {
    }
}
