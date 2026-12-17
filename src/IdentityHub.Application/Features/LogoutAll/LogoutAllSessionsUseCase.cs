using IdentityHub.Application.Common.Interfaces;

namespace IdentityHub.Application.Features.LogoutAll;

public sealed class LogoutAllSessionsUseCase 
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly TimeProvider _timeProvider;

    public LogoutAllSessionsUseCase(
        IRefreshTokenRepository refreshTokenRepository,
        TimeProvider timeProvider)
    {
        _refreshTokenRepository = refreshTokenRepository;
        _timeProvider = timeProvider;
    }
    
    public async Task HandleAsync(Guid userId, CancellationToken ct)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        await _refreshTokenRepository.RevokeAllActiveByUserIdAsync(userId, utcNow, ct);
    }
}