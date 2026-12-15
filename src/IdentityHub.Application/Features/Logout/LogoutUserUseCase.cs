using IdentityHub.Application.Common.Exceptions;
using IdentityHub.Application.Common.Interfaces;

namespace IdentityHub.Application.Features.Logout;

public sealed class LogoutUserUseCase
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly TimeProvider _timeProvider;
    private readonly ITokenService _tokenService;

    public LogoutUserUseCase(
        IRefreshTokenRepository refreshTokenRepository,
        TimeProvider timeProvider,
        ITokenService tokenService)
    {
        _refreshTokenRepository = refreshTokenRepository;
        _timeProvider = timeProvider;
        _tokenService = tokenService;
    }

    public async Task HandleAsync(string refreshTokenValue, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenValue))
            return;
        
        var refreshTokenHash = _tokenService.HashToken(refreshTokenValue);
        
        var refreshToken = await _refreshTokenRepository.GetByTokenHashAsync(refreshTokenHash, ct);
        if (refreshToken is null)
            return;
        
        if (refreshToken.IsRevoked)
            return;

        refreshToken.Revoke(_timeProvider.GetUtcNow().UtcDateTime);

        try
        {
            await _refreshTokenRepository.SaveChangesAsync(ct);
        }
        catch (RefreshTokenUpdateConcurrencyException)
        {
            // no-op, another request revoked this token first (rotation or another logout),
            // so logout's goal is already met.
        }
    }
}