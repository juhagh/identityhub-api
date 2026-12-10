using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using IdentityHub.Application.Common.Interfaces;
using IdentityHub.Application.Common.Options;
using IdentityHub.Application.Common.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IdentityHub.Infrastructure.Identity;

internal sealed class TokenService : ITokenService
{
    private readonly JwtOptions _jwtOptions;
    private readonly AuthenticationOptions _authenticationOptions;
    private readonly SigningCredentials _signingCredentials;
    private readonly TimeProvider _timeProvider;
    
    private static readonly JsonWebTokenHandler Handler = new();
    
    public TokenService(
        IOptions<JwtOptions> jwtOptions, 
        IOptions<AuthenticationOptions> authenticationOptions, 
        TimeProvider timeProvider)
    {
        _jwtOptions = jwtOptions.Value;
        _authenticationOptions = authenticationOptions.Value;
        _timeProvider = timeProvider;
        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(_jwtOptions.Secret)),
            SecurityAlgorithms.HmacSha256);
    }

    public string CreateAccessToken(Guid userId, string email, IReadOnlyList<string> roles)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        
        var claims = new List<Claim>
        {
            new (JwtRegisteredClaimNames.Sub, userId.ToString()),
            new (JwtRegisteredClaimNames.Email, email),
            new (JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        
        claims.AddRange(roles.Select(role => new Claim(JwtClaimTypes.Role, role)));
        
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _jwtOptions.Issuer,
            Audience = _jwtOptions.Audience,
            Expires = utcNow.AddMinutes(_authenticationOptions.AccessTokenLifetimeMinutes),
            SigningCredentials = _signingCredentials
        };

        return Handler.CreateToken(tokenDescriptor);
    }

    public string GenerateRefreshTokenValue()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        var refreshToken = Convert.ToBase64String(randomBytes);

        return refreshToken;
    }

    public string HashToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        
        return Convert.ToBase64String(
            SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}