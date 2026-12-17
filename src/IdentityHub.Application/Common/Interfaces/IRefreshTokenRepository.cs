using IdentityHub.Domain.Entities;

namespace IdentityHub.Application.Common.Interfaces;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default);
    Task AddAsync(RefreshToken refreshToken, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
    Task<int> RevokeAllActiveByUserIdAsync(Guid userId, DateTime revokedAt, CancellationToken ct = default);
}