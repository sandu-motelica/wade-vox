using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Vox.CoreApi.Configuration;

namespace Vox.CoreApi.Security;

/// <summary>
/// Issues the bearer tokens that replace P2's <c>X-Vox-User</c> header.
///
/// The difference is the whole point of this phase. The header was *identification*:
/// the server believed whatever it was told, so isolation between users was real but
/// rested on everyone being honest about who they were. A token is *authentication*:
/// it is signed by this server, so a caller cannot produce one for an identifier
/// whose password they do not know.
///
/// Isolation did not change. The same named-graph scoping decides what a request may
/// read; what changed is that the identity feeding it is now verified.
/// </summary>
public sealed class TokenService
{
    private readonly AuthOptions _options;
    private readonly SymmetricSecurityKey _key;

    public TokenService(AuthOptions options)
    {
        _options = options;
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey));
    }

    public TokenPair Issue(VoxUser user, Uri owner)
    {
        var expires = DateTime.UtcNow.AddMinutes(_options.TokenLifetimeMinutes);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Identifier),
                // The owner IRI travels in the token so the API never has to re-derive
                // it, but it is not trusted on its own: the subject is what every
                // ownership decision uses.
                new Claim(VoxClaims.OwnerUri, owner.AbsoluteUri),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ],
            notBefore: DateTime.UtcNow,
            expires: expires,
            signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));

        return new TokenPair(
            new JwtSecurityTokenHandler().WriteToken(token),
            "Bearer",
            (int)TimeSpan.FromMinutes(_options.TokenLifetimeMinutes).TotalSeconds,
            user.Identifier);
    }

    public TokenValidationParameters ValidationParameters => new()
    {
        ValidateIssuer = true,
        ValidIssuer = _options.Issuer,
        ValidateAudience = true,
        ValidAudience = _options.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = _key,
        ValidateLifetime = true,
        // The default five minutes of slack means an expired token keeps working for
        // five more. For a token that lives an hour that is a meaningful share of its
        // life, and there is no clock skew between a server and itself.
        ClockSkew = TimeSpan.Zero,
        NameClaimType = JwtRegisteredClaimNames.Sub,
    };
}

public static class VoxClaims
{
    public const string OwnerUri = "vox:owner";
}

public sealed record TokenPair(string AccessToken, string TokenType, int ExpiresInSeconds, string Identifier);
