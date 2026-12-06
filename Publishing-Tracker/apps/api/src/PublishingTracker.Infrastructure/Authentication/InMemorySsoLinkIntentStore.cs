using System.Collections.Concurrent;
using System.Security.Cryptography;
using PublishingTracker.Application.Interfaces;

namespace PublishingTracker.Infrastructure.Authentication;

/// <summary>
/// Process-local single-use code store for the account-linking intent, mirroring <see cref="InMemorySsoCodeStore"/>.
/// Suitable for a single API instance only; see Step 7.4.
/// </summary>
public sealed class InMemorySsoLinkIntentStore : ISsoLinkIntentStore
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;

    public InMemorySsoLinkIntentStore() : this(TimeProvider.System, DefaultLifetime) { }

    public InMemorySsoLinkIntentStore(TimeProvider timeProvider, TimeSpan lifetime)
    {
        _timeProvider = timeProvider;
        _lifetime = lifetime;
    }

    public string Issue(int userId)
    {
        PurgeExpired();

        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _entries[code] = new Entry(userId, _timeProvider.GetUtcNow() + _lifetime);
        return code;
    }

    public bool TryRedeem(string code, out int userId)
    {
        userId = 0;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128)
            return false;

        if (!_entries.TryRemove(code, out var entry))
            return false;

        if (entry.ExpiresAt <= _timeProvider.GetUtcNow())
            return false;

        userId = entry.UserId;
        return true;
    }

    private void PurgeExpired()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var (key, entry) in _entries)
        {
            if (entry.ExpiresAt <= now)
                _entries.TryRemove(key, out _);
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record Entry(int UserId, DateTimeOffset ExpiresAt);
}
