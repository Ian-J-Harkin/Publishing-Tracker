using MediatR;
using PublishingTracker.Application.Common.Interfaces;

namespace PublishingTracker.Application.Users.Commands;

/// <summary>
/// Gives an SSO-only user (no existing password) a password, so they keep a sign-in method
/// if they later unlink their only external provider. Step 7.3.
/// </summary>
public record SetPasswordCommand(string NewPassword) : IRequest<Result<bool>>;

public class SetPasswordCommandHandler : IRequestHandler<SetPasswordCommand, Result<bool>>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public SetPasswordCommandHandler(IApplicationDbContext context, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _context = context;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result<bool>> Handle(SetPasswordCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Result<bool>.Failure("Unauthorized");

        var user = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == userId.Value), cancellationToken);
        if (user is null)
            return Result<bool>.Failure("User not found");

        if (user.HasPassword)
            return Result<bool>.Failure("This account already has a password. Use change password instead.");

        if (string.IsNullOrWhiteSpace(request.NewPassword))
            return Result<bool>.Failure("Password cannot be empty.");

        var salt = BCrypt.Net.BCrypt.GenerateSalt();
        var newHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword, salt, false, BCrypt.Net.HashType.SHA256);

        user.ChangePassword(newHash);
        await _context.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }
}
