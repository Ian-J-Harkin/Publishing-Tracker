using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Persistence.Sso;

namespace PublishingTracker.Infrastructure.Authentication;

/// <summary>
/// Database-backed single-use code store (Step 7.4). Safe across multiple API instances, unlike
/// <see cref="InMemorySsoCodeStore"/>. On PostgreSQL, redemption is atomic via a single
/// <c>DELETE ... RETURNING</c> statement; other providers (the EF in-memory provider used in tests)
/// fall back to a non-atomic read-then-remove, matching the pattern already used for RAG search
/// in <see cref="PublishingTrackerDbContext"/>.
/// </summary>
public sealed class DbSsoCodeStore : ISsoCodeStore
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    private readonly PublishingTrackerDbContext _context;
    private readonly TimeProvider _timeProvider;

    public DbSsoCodeStore(PublishingTrackerDbContext context) : this(context, TimeProvider.System) { }

    public DbSsoCodeStore(PublishingTrackerDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public string Issue(AuthResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _context.SsoLoginCodes.Add(new SsoLoginCodeRecord
        {
            Code = code,
            ResponseJson = JsonSerializer.Serialize(response),
            ExpiresAt = _timeProvider.GetUtcNow() + DefaultLifetime
        });
        _context.SaveChanges();
        return code;
    }

    public bool TryRedeem(string code, out AuthResponse? response)
    {
        response = null;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128)
            return false;

        var now = _timeProvider.GetUtcNow();

        if (_context.Database.IsNpgsql())
        {
            var rows = _context.Database.SqlQuery<string>($"""
                DELETE FROM "SsoLoginCodes" WHERE "Code" = {code} AND "ExpiresAt" > {now}
                RETURNING "ResponseJson"
                """).ToList();
            if (rows.Count == 0)
                return false;

            response = JsonSerializer.Deserialize<AuthResponse>(rows[0]);
            return response is not null;
        }

        var record = _context.SsoLoginCodes.FirstOrDefault(r => r.Code == code);
        if (record is null)
            return false;

        _context.SsoLoginCodes.Remove(record);
        _context.SaveChanges();

        if (record.ExpiresAt <= now)
            return false;

        response = JsonSerializer.Deserialize<AuthResponse>(record.ResponseJson);
        return response is not null;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
