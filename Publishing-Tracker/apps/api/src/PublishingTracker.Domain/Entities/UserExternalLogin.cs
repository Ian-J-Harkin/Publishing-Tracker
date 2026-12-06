namespace PublishingTracker.Domain.Entities;

/// <summary>
/// Links a <see cref="User"/> to an identity at an external OpenID Connect provider.
/// The identity is keyed on the validated (<see cref="Issuer"/>, <see cref="Subject"/>) pair, never on email.
/// </summary>
public class UserExternalLogin : IEntity
{
    public int Id { get; private set; }
    public int UserId { get; private set; }
    public User User { get; private set; } = null!;

    /// <summary>Configured provider key (e.g. "google"); informational.</summary>
    public string Provider { get; private set; } = string.Empty;

    /// <summary>Validated <c>iss</c> claim of the ID token.</summary>
    public string Issuer { get; private set; } = string.Empty;

    /// <summary>Validated <c>sub</c> claim of the ID token.</summary>
    public string Subject { get; private set; } = string.Empty;

    /// <summary>Email asserted by the provider when the link was created (audit only).</summary>
    public string? EmailAtLink { get; private set; }

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime LastLoginAt { get; private set; } = DateTime.UtcNow;

    public static UserExternalLogin Create(User user, string provider, string issuer, string subject, string? email)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(provider)) throw new ArgumentException("Provider required", nameof(provider));
        if (string.IsNullOrWhiteSpace(issuer)) throw new ArgumentException("Issuer required", nameof(issuer));
        if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("Subject required", nameof(subject));

        var now = DateTime.UtcNow;
        return new UserExternalLogin
        {
            User = user,
            UserId = user.Id,
            Provider = provider,
            Issuer = issuer,
            Subject = subject,
            EmailAtLink = email,
            CreatedAt = now,
            LastLoginAt = now
        };
    }

    public void RecordLogin() => LastLoginAt = DateTime.UtcNow;

    private UserExternalLogin() { }
}
