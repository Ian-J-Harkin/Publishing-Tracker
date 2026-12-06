using MediatR;
using Microsoft.EntityFrameworkCore;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Domain.Entities;

using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Domain;

namespace PublishingTracker.Application.Auth.Commands;

public record RegisterUserCommand(string Email, string Password, string FirstName, string LastName) : IRequest<Result<AuthResponse>>;

public class RegisterUserCommandHandler : IRequestHandler<RegisterUserCommand, Result<AuthResponse>>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ITokenService _tokenService;

    public RegisterUserCommandHandler(IApplicationDbContext context, IQueryExecutor queries, ITokenService tokenService)
    {
        _context = context;
        _queries = queries;
        _tokenService = tokenService;
    }

    public async Task<Result<AuthResponse>> Handle(RegisterUserCommand request, CancellationToken cancellationToken)
    {
        var email = EmailNormalizer.Normalize(request.Email);
        if (string.IsNullOrWhiteSpace(email))
            return Result<AuthResponse>.Failure("Email required.");

        if (await _queries.AnyAsync(_context.Users.Where(u => u.Email == email), cancellationToken))
        {
            return Result<AuthResponse>.Failure("Email already exists.");
        }

        // First user ever registered becomes Admin; all others default to User.
        var isFirstUser = !await _queries.AnyAsync(_context.Users, cancellationToken);
        var role = isFirstUser ? "Admin" : "User";

        var user = User.Create(
            email,
            BCrypt.Net.BCrypt.HashPassword(request.Password, BCrypt.Net.BCrypt.GenerateSalt(), enhancedEntropy: false, hashType: BCrypt.Net.HashType.SHA256),
            request.FirstName,
            request.LastName,
            role
        );

        // R-Phase 1: every new registration gets its own personal tenant.
        var tenant = Tenant.Create($"{email}'s Workspace");
        user.AssignTenant(tenant);
        _context.Add(tenant);
        _context.Add(user);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueEmailViolation(ex))
        {
            // The pre-check above is not atomic: two concurrent registrations for the same
            // (normalized) email can both pass it and race to the unique index. Surface the
            // same user-facing failure as the pre-check, not a 500.
            return Result<AuthResponse>.Failure("Email already exists.");
        }

        var token = _tokenService.CreateToken(user);
        return Result<AuthResponse>.Success(new AuthResponse
        {
            Token = token,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName
        });
    }

    /// <summary>
    /// Detects a Postgres unique-violation (SQLSTATE 23505) without a direct package
    /// reference to Npgsql from the Application layer - duck-typed by name/property.
    /// </summary>
    private static bool IsUniqueEmailViolation(DbUpdateException ex) =>
        ex.InnerException is { } inner &&
        inner.GetType().Name == "PostgresException" &&
        inner.GetType().GetProperty("SqlState")?.GetValue(inner) as string == "23505";
}
