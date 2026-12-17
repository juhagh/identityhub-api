using System.Net;
using System.Net.Http.Json;
using IdentityHub.API.Tests.Helpers;
using IdentityHub.Application.Common.Exceptions;
using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Domain.Entities;
using IdentityHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityHub.API.Tests;

[Collection("API integration tests")]
public sealed class RefreshTokenRepositoryTests
{
    private readonly HttpClient _client;
    private readonly IdentityHubWebApplicationFactory _factory;
    
    public RefreshTokenRepositoryTests(IdentityHubWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }
    
    [Fact]
    public async Task SaveChangesAsync_WhenSameTokenIsRotatedConcurrently_ShouldPersistOnlyOneReplacement()
    {
        var user = await AuthTestHelper.CreateAuthenticatedUserAsync(_client);
        
        await using var firstScope = _factory.Services.CreateAsyncScope();
        var firstRefreshRepository = firstScope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>();
        
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var secondRefreshRepository = secondScope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>();

        var firstToken = await firstRefreshRepository.GetByTokenHashAsync(AuthTestHelper.HashToken(user.RefreshToken));
        Assert.NotNull(firstToken);
        var secondToken = await secondRefreshRepository.GetByTokenHashAsync(AuthTestHelper.HashToken(user.RefreshToken));
        Assert.NotNull(secondToken);
        Assert.NotSame(firstToken, secondToken);

        var utcNow = DateTime.UtcNow;
        
        var firstReplacement = RefreshToken.Issue(
            userId: firstToken.UserId,
            refreshTokenHash: "first-new-token-hash",
            utcNow.AddDays(7),
            firstToken.SessionStartedAt,
            issuedAt: utcNow);
        
        var secondReplacement = RefreshToken.Issue(
            userId: secondToken.UserId,
            refreshTokenHash: "second-new-token-hash",
            utcNow.AddDays(7),
            secondToken.SessionStartedAt,
            issuedAt: utcNow);
        
        firstToken.Revoke(utcNow, firstReplacement.TokenHash);
        secondToken.Revoke(utcNow, secondReplacement.TokenHash);
        
        await firstRefreshRepository.AddAsync(firstReplacement, CancellationToken.None);
        await secondRefreshRepository.AddAsync(secondReplacement, CancellationToken.None);
        
        await firstRefreshRepository.SaveChangesAsync(CancellationToken.None);
        await Assert.ThrowsAsync<RefreshTokenUpdateConcurrencyException>(async () => 
            await secondRefreshRepository.SaveChangesAsync(CancellationToken.None));
        
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var tokens = dbContext.RefreshTokens.AsNoTracking();
        
        Assert.Single(await tokens
            .Where(r => 
            r.TokenHash == firstReplacement.TokenHash)
            .ToListAsync());

        Assert.False(await tokens
            .AnyAsync(r => 
            r.TokenHash == secondReplacement.TokenHash));
        
        Assert.Single(await tokens
            .Where(r =>
            r.TokenHash == firstToken.TokenHash &&
            r.ReplacedByTokenHash == firstReplacement.TokenHash)
            .ToListAsync());
    }
    
    [Fact]
    public async Task RevokeAllActiveByUserIdAsync_ShouldRevokeOnlyThatUsersActiveTokens()
    {
        var firstUser = await AuthTestHelper.CreateAuthenticatedUserAsync(_client);
        var secondUser = await AuthTestHelper.CreateAuthenticatedUserAsync(_client);
        
        var loginPayload = new { email = firstUser.Email, password = AuthTestHelper.TestPassword };
        var responseMessage = await _client.PostAsJsonAsync(
            "auth/login",
            loginPayload);
        Assert.Equal(HttpStatusCode.OK, responseMessage.StatusCode);
        
        await using var scope = _factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>();

        var numberOfAffectedRows = await repository.RevokeAllActiveByUserIdAsync(firstUser.UserId, DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(2, numberOfAffectedRows);
        
        await using var scopeForAssert = _factory.Services.CreateAsyncScope();
        var dbContext = scopeForAssert.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        dbContext.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

        var firstUserRows = await dbContext
            .RefreshTokens
            .Where(r => r.UserId == firstUser.UserId)
            .ToListAsync();
        
        var secondUserRows = await dbContext
            .RefreshTokens
            .Where(r => r.UserId == secondUser.UserId)
            .ToListAsync();
        
        Assert.Equal(2, firstUserRows.Count);
        Assert.Single(secondUserRows);
        
        Assert.All(
            firstUserRows, token =>
            {
                Assert.NotNull(token.RevokedAt);
            });
        
        Assert.All(
            secondUserRows, token =>
            {
                Assert.Null(token.RevokedAt);
            });
    }
}