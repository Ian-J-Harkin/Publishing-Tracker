using System.Collections.Concurrent;
using System.Security.Cryptography;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Interfaces;

namespace PublishingTracker.Infrastructure.Authentication;

/// <summary>
/// Process-local single-use code store. Suitable for a single API instance only; a horizontally
/// scaled deployment must replace it with a shared store behind <see cref="ISsoCodeStore"/>.
/// </summary>
public sealed class InMemorySsoCodeStore : ISsoCodeStore
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;

    public InMemorySsoCodeStore() : this(TimeProvider.System, DefaultLifetime) { }

    public InMemorySsoCodeStore(TimeProvider timeProvider, TimeSpan lifetime)
    {
        _timeProvider = timeProvider;
        _lifetime = lifetime;
    }

    public string Issue(AuthResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        PurgeExpired();

        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _entries[code] = new Entry(response, _timeProvider.GetUtcNow() + _lifetime);
        return code;
    }

    public bool TryRedeem(string code, out AuthResponse? response)
    {
        response = null;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128)
            return false;

        // TryRemove makes redemption atomic: concurrent redeems of one code cannot both succeed.
        if (!_entries.TryRemove(code, out var entry))
            return false;

        if (entry.ExpiresAt <= _timeProvider.GetUtcNow())
            return false;

        response = entry.Response;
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

    private sealed record Entry(AuthResponse Response, DateTimeOffset ExpiresAt);
}
