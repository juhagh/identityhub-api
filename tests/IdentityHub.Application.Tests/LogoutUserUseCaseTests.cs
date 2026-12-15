using IdentityHub.Application.Common.Exceptions;
using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Application.Features.Logout;
using IdentityHub.Domain.Entities;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace IdentityHub.Application.Tests;

public sealed class LogoutUserUseCaseTests
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly LogoutUserUseCase _sut;
    private readonly TimeProvider _timeProvider;
    private readonly ITokenService _tokenService;

    private static readonly DateTimeOffset FixedUtcNow =
        new(2026, 10, 05, 15, 0, 0, TimeSpan.Zero);
    
    public LogoutUserUseCaseTests()
    {
        _refreshTokenRepository = Substitute.For<IRefreshTokenRepository>();
        _tokenService = Substitute.For<ITokenService>();
        _timeProvider = Substitute.For<TimeProvider>();
        
        _timeProvider
            .GetUtcNow()
            .Returns(FixedUtcNow);
        
        _sut = new LogoutUserUseCase(_refreshTokenRepository, _timeProvider, _tokenService);
    }

    [Fact]
    public async Task HandleAsync_WhenTokenAlreadyRevoked_ShouldReturnSuccessWithoutSaving()
    {
        var userId = Guid.NewGuid();
        var utcNow = FixedUtcNow.UtcDateTime;
        var sessionStartedAt = utcNow.AddDays(-2);
        var issuedAt = utcNow.AddDays(-1);
        var revokedAt = utcNow.AddHours(-1);
        var revokedRefreshTokenValue = "old-refresh-token-value";
        var revokedRefreshTokenHash = "old-refresh-token-hash";
        
        var revokedRefreshToken = RefreshToken.Issue(
            userId: userId,
            refreshTokenHash: revokedRefreshTokenHash,
            expiresAt: utcNow.AddDays(7),
            sessionStartedAt: sessionStartedAt,
            issuedAt: issuedAt);
        
        revokedRefreshToken.Revoke(
            revokedAt: revokedAt, 
            replacedByTokenHash: null);

        _tokenService
            .HashToken(revokedRefreshTokenValue)
            .Returns(revokedRefreshTokenHash);
        
        _refreshTokenRepository
            .GetByTokenHashAsync(
                revokedRefreshTokenHash,
                Arg.Any<CancellationToken>())
            .Returns(revokedRefreshToken);

        await _sut.HandleAsync(revokedRefreshTokenValue, CancellationToken.None);
        
        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                revokedRefreshTokenHash,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenTokenIsActive_ShouldRevokeTokenAndSaveChanges()
    {
        var userId = Guid.NewGuid();
        var utcNow = FixedUtcNow.UtcDateTime;
        var sessionStartedAt = utcNow.AddDays(-2);
        var issuedAt = utcNow.AddDays(-1);
        var refreshTokenValue = "refresh-token-value";
        var refreshTokenHash = "refresh-token-hash";
        
        var refreshToken = RefreshToken.Issue(
            userId: userId,
            refreshTokenHash: refreshTokenHash,
            expiresAt: utcNow.AddDays(7),
            sessionStartedAt: sessionStartedAt,
            issuedAt: issuedAt);

        _tokenService
            .HashToken(refreshTokenValue)
            .Returns(refreshTokenHash);
        
        _refreshTokenRepository
            .GetByTokenHashAsync(
                refreshTokenHash,
                Arg.Any<CancellationToken>())
            .Returns(refreshToken);
        
        await _sut.HandleAsync(refreshTokenValue, CancellationToken.None);
        Assert.True(refreshToken.IsRevoked);
        Assert.Equal(utcNow, refreshToken.RevokedAt);
        
        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                refreshTokenHash,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository.Received(1).SaveChangesAsync(
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldCompleteWithoutException_WhenTokenIsRevokedConcurrently()
    {
        var userId = Guid.NewGuid();
        var utcNow = FixedUtcNow.UtcDateTime;
        var sessionStartedAt = utcNow.AddDays(-2);
        var issuedAt = utcNow.AddDays(-1);
        var refreshTokenValue = "refresh-token-value";
        var refreshTokenHash = "refresh-token-hash";
        
        var refreshToken = RefreshToken.Issue(
            userId: userId,
            refreshTokenHash: refreshTokenHash,
            expiresAt: utcNow.AddDays(7),
            sessionStartedAt: sessionStartedAt,
            issuedAt: issuedAt);

        _tokenService
            .HashToken(refreshTokenValue)
            .Returns(refreshTokenHash);
        
        _refreshTokenRepository
            .GetByTokenHashAsync(
                refreshTokenHash,
                Arg.Any<CancellationToken>())
            .Returns(refreshToken);
        
        _refreshTokenRepository
            .SaveChangesAsync(
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new RefreshTokenUpdateConcurrencyException());

        var exception = await Record.ExceptionAsync(() => _sut.HandleAsync(refreshTokenValue, CancellationToken.None));
        Assert.Null(exception);
        
        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                refreshTokenHash,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository.Received(1).SaveChangesAsync(
            Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task HandleAsync_WhenTokenDoesNotExist_ShouldReturnSuccess()
    {
        var refreshTokenValue = "refresh-token-value";
        var refreshTokenHash = "refresh-token-hash";

        _tokenService
            .HashToken(refreshTokenValue)
            .Returns(refreshTokenHash);
        
        await _sut.HandleAsync(refreshTokenValue, CancellationToken.None);
        
        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                refreshTokenHash,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task HandleAsync_WhenTokenIsEmpty_ShouldReturnSuccess(string? token)
    {
        await _sut.HandleAsync(token!, CancellationToken.None);
        
        await _refreshTokenRepository
            .DidNotReceive()
            .GetByTokenHashAsync(
                Arg.Any<string>(),
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());

        _tokenService
            .DidNotReceive()
            .HashToken(Arg.Any<string>());
    }
}