using IdentityHub.Application.Common.Errors;
using IdentityHub.Application.Common.Exceptions;
using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Application.Common.Options;
using IdentityHub.Application.Common.Results;
using IdentityHub.Application.Features.RefreshTokens;
using IdentityHub.Domain.Entities;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace IdentityHub.Application.Tests;

public sealed class RefreshTokenUseCaseTests
{
    private readonly IIdentityService _identityService;
    private readonly ITokenService _tokenService;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly RefreshTokenUseCase _sut;
    
    private static readonly DateTimeOffset FixedUtcNow =
        new(2026, 7, 21, 12, 0, 0, TimeSpan.Zero);
    
    public RefreshTokenUseCaseTests()
    {
        _identityService = Substitute.For<IIdentityService>();
        _tokenService = Substitute.For<ITokenService>();
        _refreshTokenRepository = Substitute.For<IRefreshTokenRepository>();
        var timeProvider = Substitute.For<TimeProvider>();
        
        timeProvider
            .GetUtcNow()
            .Returns(FixedUtcNow);
        
        var options = Options.Create(new AuthenticationOptions
        {
            AccessTokenLifetimeMinutes = 15,
            RefreshTokenLifetimeDays = 7,
            AbsoluteRefreshTokenLifetimeDays = 30
        });

        _sut = new RefreshTokenUseCase(
            _identityService,
            _tokenService,
            _refreshTokenRepository,
            timeProvider,
            options
            );
    }
    
    [Fact]
    public async Task HandleAsync_ShouldReturnNewTokens_WhenRefreshTokenIsValid()
    {
        // Arrange
        var utcNow = FixedUtcNow.UtcDateTime;

        var oldRefreshTokenValue = "old-refresh-token-value";
        var newRefreshTokenValue = "new-refresh-token-value";
        var newRefreshTokenHash = "new-refresh-token-hash";
        var newAccessToken = "new-access-token";

        var sessionStartedAt = utcNow.AddDays(-1);
        var oldRefreshToken = CreateToken(sessionStartedAt: sessionStartedAt);

        var addedTokens = ArrangeValidRotation(
            oldRefreshTokenValue,
            oldRefreshToken,
            newAccessToken,
            newRefreshTokenValue,
            newRefreshTokenHash);
        
        // Act
        var result = await _sut.HandleAsync(
            oldRefreshTokenValue,
            CancellationToken.None);

        // Assert: returned result
        Assert.True(result.IsSuccess);
        Assert.Equal(newAccessToken, result.Value.AccessToken);
        Assert.Equal(newRefreshTokenValue, result.Value.RefreshToken);
        Assert.Equal(
            (long)TimeSpan.FromDays(7).TotalSeconds,
            result.Value.RefreshTokenExpiresInSeconds);
        Assert.Equal(
            (long)TimeSpan.FromMinutes(15).TotalSeconds,
            result.Value.AccessTokenExpiresInSeconds);
        
        // Assert: old token was rotated
        Assert.True(oldRefreshToken.IsRevoked);
        Assert.Equal(
            newRefreshTokenHash,
            oldRefreshToken.ReplacedByTokenHash);
        
        // Assert: new token passed to repository
        var addedRefreshToken = Assert.Single(addedTokens);
        Assert.Equal(oldRefreshToken.UserId, addedRefreshToken.UserId);
        Assert.Equal(newRefreshTokenHash, addedRefreshToken.TokenHash);
        Assert.Equal(sessionStartedAt, addedRefreshToken.SessionStartedAt);
        Assert.True(addedRefreshToken.IsActiveAt(utcNow));

        await _refreshTokenRepository.Received(1).SaveChangesAsync(
            Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task HandleAsync_ShouldFailWithGenericError_WhenRotationConflicts()
    {
        // Arrange
        var oldRefreshTokenValue = "old-refresh-token-value";
        var newRefreshTokenValue = "new-refresh-token-value";
        var newRefreshTokenHash = "new-refresh-token-hash";
        var newAccessToken = "new-access-token";
        
        var oldRefreshToken = CreateToken();
        
        var addedTokens = ArrangeValidRotation(
            oldRefreshTokenValue,
            oldRefreshToken,
            newAccessToken,
            newRefreshTokenValue,
            newRefreshTokenHash);

        _refreshTokenRepository
            .SaveChangesAsync(
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new RefreshTokenUpdateConcurrencyException());
        
        // Act
        var result = await _sut.HandleAsync(
            oldRefreshTokenValue,
            CancellationToken.None);
        
        // Assert
        Assert.True(result.IsFailure);
        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);
        Assert.Single(addedTokens);
        
        // Assert: repository operations occurred
        await _refreshTokenRepository.Received(1).AddAsync(
            Arg.Any<RefreshToken>(),
            Arg.Any<CancellationToken>());

        await _refreshTokenRepository.Received(1).SaveChangesAsync(
            Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceiveWithAnyArgs()
            .GetActiveByUserIdAsync(default, default, default);
    }
    
    [Fact]
    public async Task HandleAsync_ShouldRevokeAllActiveTokens_WhenReuseIsDetected()
    {
        // Arrange
        var utcNow = FixedUtcNow.UtcDateTime;
        var userId = Guid.NewGuid();
        var revokedRefreshTokenValue = "revoked-refresh-token-value";

        var revokedRefreshToken = CreateToken(userId: userId, sessionStartedAt: utcNow.AddDays(-2));
        var firstRefreshToken = CreateToken(userId: userId, sessionStartedAt: utcNow.AddDays(-2));
        var secondRefreshToken = CreateToken(userId: userId, sessionStartedAt: utcNow.AddDays(-1));
        
        revokedRefreshToken.Revoke(
            revokedAt: utcNow, 
            replacedByTokenHash: firstRefreshToken.TokenHash);
    
        IReadOnlyList<RefreshToken> activeRefreshTokens = 
        [
            firstRefreshToken, 
            secondRefreshToken
        ];
        
        ArrangeStoredToken(revokedRefreshTokenValue, revokedRefreshToken);
    
        _refreshTokenRepository
            .GetActiveByUserIdAsync(
                userId,
                utcNow,
                Arg.Any<CancellationToken>())
            .Returns(activeRefreshTokens);
        
        // Act
        var result = await _sut.HandleAsync(
            revokedRefreshTokenValue,
            CancellationToken.None);
    
        // Assert: returned result
        Assert.True(result.IsFailure);
    
        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);
        
        Assert.All(
            activeRefreshTokens, 
            token => Assert.True(token.IsRevoked));
        
        await _refreshTokenRepository
            .Received(1)
            .GetActiveByUserIdAsync(
                userId,
                utcNow,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .AddAsync(
                Arg.Any<RefreshToken>(),
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .Received(1)
            .SaveChangesAsync(
            Arg.Any<CancellationToken>());
        
        await _identityService
            .DidNotReceive()
            .GetEmailAsync(Arg.Any<Guid>());
        
        _tokenService
            .DidNotReceive()
            .GenerateRefreshTokenValue();
    }
    
    [Fact]
    public async Task HandleAsync_ShouldFailWithGenericError_WhenRefreshTokenIsExpired()
    {
        // Arrange
        var utcNow = FixedUtcNow.UtcDateTime;
        var expiredRefreshTokenValue = "expired-refresh-token-value";

        var expiredRefreshToken = CreateToken(
            expiresAt: utcNow.AddMinutes(-1),
            sessionStartedAt: utcNow.AddDays(-10),
            issuedAt: utcNow.AddDays(-1));
        
        ArrangeStoredToken(expiredRefreshTokenValue, expiredRefreshToken);
        
        // Act
        var result = await _sut.HandleAsync(
            expiredRefreshTokenValue,
            CancellationToken.None);
    
        // Assert
        Assert.True(result.IsFailure);
    
        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);

        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(expiredRefreshToken.TokenHash,
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .AddAsync(
                Arg.Any<RefreshToken>(),
                Arg.Any<CancellationToken>());
        
        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ShouldFailWithGenericError_WhenRefreshTokenIsUnknown()
    {
        // Arrange
        var unknownRefreshTokenValue = "unknown-refresh-token-value";
        var unknownRefreshTokenHash = "unknown-refresh-token-value-hash";

        _tokenService
            .HashToken(unknownRefreshTokenValue)
            .Returns(unknownRefreshTokenHash);
        
        // Act
        var result = await _sut.HandleAsync(
            unknownRefreshTokenValue,
            CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);

        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);

        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                unknownRefreshTokenHash,
                Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceive()
            .AddAsync(
                Arg.Any<RefreshToken>(),
                Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(
                Arg.Any<CancellationToken>());

        await _identityService
            .DidNotReceive()
            .GetEmailAsync(Arg.Any<Guid>());

        _tokenService
            .DidNotReceive()
            .GenerateRefreshTokenValue();
    }

    [Fact]
    public async Task HandleAsync_ShouldFailWithGenericError_WhenAbsoluteExpiryIsReached()
    {
        // Arrange
        var utcNow = FixedUtcNow.UtcDateTime;
        
        var oldRefreshTokenValue = "old-refresh-token-value";

        var oldRefreshToken = CreateToken(sessionStartedAt: utcNow.AddDays(-30));
        ArrangeStoredToken(oldRefreshTokenValue, oldRefreshToken);
        
        // Act
        var result = await _sut.HandleAsync(
            oldRefreshTokenValue,
            CancellationToken.None);
        
        // Assert
        Assert.True(result.IsFailure);
        
        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);
        
        await _refreshTokenRepository
            .Received(1)
            .GetByTokenHashAsync(
                oldRefreshToken.TokenHash,
                Arg.Any<CancellationToken>());

        await _identityService
            .DidNotReceive()
            .GetEmailAsync(Arg.Any<Guid>());
        
        await _identityService
            .DidNotReceive()
            .GetRolesAsync(Arg.Any<Guid>());

        _tokenService
            .DidNotReceive()
            .CreateAccessToken(
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<string>>());

        _tokenService
            .DidNotReceive()
            .GenerateRefreshTokenValue();
        
        await _refreshTokenRepository
            .DidNotReceive()
            .AddAsync(
                Arg.Any<RefreshToken>(),
                Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(
                Arg.Any<CancellationToken>());
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task HandleAsync_ShouldFailWithGenericError_WhenRefreshTokenIsMissing(string? token)
    {
        // Act
        var result = await _sut.HandleAsync(
            token!,
            CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);

        var error = Assert.Single(result.Errors);
        Assert.Equal(TokenErrors.InvalidRefreshToken, error);

        await _refreshTokenRepository
            .DidNotReceive()
            .GetByTokenHashAsync(
                Arg.Any<string>(),
                Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceive()
            .AddAsync(
                Arg.Any<RefreshToken>(),
                Arg.Any<CancellationToken>());

        await _refreshTokenRepository
            .DidNotReceive()
            .SaveChangesAsync(
                Arg.Any<CancellationToken>());

        await _identityService
            .DidNotReceive()
            .GetEmailAsync(Arg.Any<Guid>());

        _tokenService
            .DidNotReceive()
            .GenerateRefreshTokenValue();

        _tokenService
            .DidNotReceive()
            .HashToken(Arg.Any<string>());
    }
    
    private static RefreshToken CreateToken(
        Guid? userId = null, 
        string? refreshTokenHash = null, 
        DateTime? expiresAt = null, 
        DateTime? sessionStartedAt = null, 
        DateTime? issuedAt = null)
    {
        var utcNow = FixedUtcNow.UtcDateTime;
        var effectiveIssuedAt = issuedAt ?? utcNow;
        var effectiveSessionStartedAt = sessionStartedAt ?? effectiveIssuedAt;
        var effectiveExpiresAt = expiresAt ?? effectiveIssuedAt.AddDays(7);
        
        return RefreshToken.Issue(
            userId ?? Guid.NewGuid(),
            refreshTokenHash ?? $"hash-{Guid.NewGuid()}",
            effectiveExpiresAt,
            effectiveSessionStartedAt,
            effectiveIssuedAt);
    }

    private void ArrangeStoredToken(string rawToken, RefreshToken token)
    {
        _tokenService
            .HashToken(rawToken)
            .Returns(token.TokenHash);
        
        _refreshTokenRepository
            .GetByTokenHashAsync(
                token.TokenHash,
                Arg.Any<CancellationToken>())
            .Returns(token);
    }

    private List<RefreshToken> ArrangeValidRotation(
        string oldTokenValue,
        RefreshToken oldRefreshToken,
        string newAccessToken,
        string newTokenValue,
        string newTokenHash)
    {
        var email = "test@example.com";
        IReadOnlyList<string> roles = ["User"];
        List<RefreshToken> addedTokens = [];
        
        ArrangeStoredToken(oldTokenValue, oldRefreshToken);

        _identityService
            .GetEmailAsync(oldRefreshToken.UserId)
            .Returns(Result<string>.Success(email));

        _identityService
            .GetRolesAsync(oldRefreshToken.UserId)
            .Returns(roles);

        _tokenService
            .CreateAccessToken(oldRefreshToken.UserId, email, roles)
            .Returns(newAccessToken);

        _tokenService
            .GenerateRefreshTokenValue()
            .Returns(newTokenValue);
        
        _tokenService
            .HashToken(newTokenValue)
            .Returns(newTokenHash);

        _refreshTokenRepository
            .AddAsync(
                Arg.Do<RefreshToken>(addedTokens.Add),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        return addedTokens;
    }
}