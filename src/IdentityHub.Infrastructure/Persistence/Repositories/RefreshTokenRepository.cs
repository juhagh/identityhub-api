using System.Linq.Expressions;
using IdentityHub.Application.Common.Exceptions;
using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace IdentityHub.Infrastructure.Persistence.Repositories;

internal sealed class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly ApplicationDbContext _dbContext;

    public RefreshTokenRepository(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default)
    {
        return await _dbContext.RefreshTokens
            .SingleOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);
    }

    public async Task AddAsync(RefreshToken refreshToken, CancellationToken ct = default)
    {
        await _dbContext.RefreshTokens.AddAsync(refreshToken, ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException e)
        {
            throw new RefreshTokenUpdateConcurrencyException(e.Message, e);
        }
    }

    public async Task<int> RevokeAllActiveByUserIdAsync(Guid userId, DateTime revokedAt, CancellationToken ct = default)
    {
        return await _dbContext.RefreshTokens
            .Where(ActiveForUserAt(userId, revokedAt))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.RevokedAt, revokedAt), cancellationToken: ct);
    }

    private static Expression<Func<RefreshToken, bool>> ActiveForUserAt(Guid userId, DateTime at)
    {
        return token =>
            token.UserId == userId &&
            // Must mirror RefreshToken.IsActiveAt
            token.RevokedAt == null &&
            token.ExpiresAt > at;
    }
}