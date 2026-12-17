using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Application.Features.LogoutAll;
using NSubstitute;

namespace IdentityHub.Application.Tests;

public sealed class LogoutAllSessionsUseCaseTests
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly LogoutAllSessionsUseCase _sut;

    private static readonly DateTimeOffset FixedUtcNow =
        new(2026, 10, 05, 15, 0, 0, TimeSpan.Zero);

    public LogoutAllSessionsUseCaseTests()
    {
        _refreshTokenRepository = Substitute.For<IRefreshTokenRepository>();
        var timeProvider = Substitute.For<TimeProvider>();

        timeProvider
            .GetUtcNow()
            .Returns(FixedUtcNow);

        _sut = new LogoutAllSessionsUseCase(_refreshTokenRepository, timeProvider);
    }
    
    [Fact]
    public async Task HandleAsync_ShouldRevokeAllActiveTokensForUser_InOneCall()
    {
        var userId = Guid.NewGuid();
        var utcNow = FixedUtcNow.UtcDateTime;

        _refreshTokenRepository
            .RevokeAllActiveByUserIdAsync(userId, utcNow, CancellationToken.None)
            .Returns(1);

        await _sut.HandleAsync(userId, CancellationToken.None);

        await _refreshTokenRepository
            .Received(1)
            .RevokeAllActiveByUserIdAsync(userId, utcNow, Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceiveWithAnyArgs()
            .SaveChangesAsync(default);
    }
}