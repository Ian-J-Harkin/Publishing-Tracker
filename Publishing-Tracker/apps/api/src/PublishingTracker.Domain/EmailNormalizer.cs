namespace PublishingTracker.Domain;

/// <summary>Canonical form for comparing/storing email addresses: trimmed, lower-invariant.</summary>
public static class EmailNormalizer
{
    public static string? Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
}
