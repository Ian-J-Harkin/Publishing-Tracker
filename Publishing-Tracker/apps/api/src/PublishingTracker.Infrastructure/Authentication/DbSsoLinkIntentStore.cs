using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Persistence.Sso;

namespace PublishingTracker.Infrastructure.Authentication;

/// <summary>
/// Database-backed single-use code store for the account-linking intent (Step 7.4), mirroring
/// <see cref="DbSsoCodeStore"/>. Safe across multiple API instances, unlike <see cref="InMemorySsoLinkIntentStore"/>.
/// </summary>
public sealed class DbSsoLinkIntentStore : ISsoLinkIntentStore
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    private readonly PublishingTrackerDbContext _context;
    private readonly TimeProvider _timeProvider;

    public DbSsoLinkIntentStore(PublishingTrackerDbContext context) : this(context, TimeProvider.System) { }

    public DbSsoLinkIntentStore(PublishingTrackerDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public string Issue(int userId)
    {
        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _context.SsoLinkIntentCodes.Add(new SsoLinkIntentCodeRecord
        {
            Code = code,
            UserId = userId,
            ExpiresAt = _timeProvider.GetUtcNow() + DefaultLifetime
        });
        _context.SaveChanges();
        return code;
    }

    public bool TryRedeem(string code, out int userId)
    {
        userId = 0;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128)
            return false;

        var now = _timeProvider.GetUtcNow();

        if (_context.Database.IsNpgsql())
        {
            var rows = _context.Database.SqlQuery<int>($"""
                DELETE FROM "SsoLinkIntentCodes" WHERE "Code" = {code} AND "ExpiresAt" > {now}
                RETURNING "UserId"
                """).ToList();
            if (rows.Count == 0)
                return false;

            userId = rows[0];
            return true;
        }

        var record = _context.SsoLinkIntentCodes.FirstOrDefault(r => r.Code == code);
        if (record is null)
            return false;

        _context.SsoLinkIntentCodes.Remove(record);
        _context.SaveChanges();

        if (record.ExpiresAt <= now)
            return false;

        userId = record.UserId;
        return true;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
