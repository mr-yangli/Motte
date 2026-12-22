using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuickSql;
using QuickSql.Schema;
using Motte.AspNetCore;
using Motte.AspNetCore.HttpApi;
using Motte.AspNetCore.Scalar;
using Motte.AspNetCore.Scalar.DependencyInjection;
using Motte.Authentication.Jwt;
using Motte.Authorization;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Security;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteAccessTokenIssuerTests
{
    static readonly byte[] Secret = new byte[32];
    static readonly byte[] OtherSecret = new byte[32];

    static MotteAccessTokenIssuerTests()
    {
        System.Security.Cryptography.RandomNumberGenerator.Fill(Secret);
        System.Security.Cryptography.RandomNumberGenerator.Fill(OtherSecret);
    }

    [Fact]
    public void Issue_EncodesSubjectTenantRolesAndStamp()
    {
        var issuer = CreateIssuer();
        var user = TestUser();

        var token = IssueWith(issuer, user, ["editors", "reviewers"]);
        var reader = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);

        Assert.Equal("12345", reader.Subject);
        Assert.Equal("1", reader.Claims.Single(claim => claim.Type == MotteTenantClaimTypes.TenantId).Value);
        Assert.Equal("ada", reader.Claims.Single(claim => claim.Type == "name").Value);
        Assert.Equal(
            ["editors", "reviewers"],
            reader.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ToArray());
        Assert.Equal("stamp-1", reader.Claims.Single(claim => claim.Type == MotteJwtOptions.SecurityStampClaim).Value);
        Assert.Equal("key-1", reader.Header.Kid);
        Assert.Equal("motte-test", reader.Issuer);
        Assert.InRange(reader.ValidTo.ToUniversalTime() - token.ExpiresAtUtc, TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ValidateAsync_AcceptsItsOwnToken()
    {
        var issuer = CreateIssuer();
        var token = IssueWith(issuer, TestUser(), ["editors"]);

        var result = await issuer.ValidateAsync(token.Token);

        Assert.True(result.IsValid, result.Failure);
        Assert.Equal(12345L, result.UserId);
        Assert.Equal("acme", TenantKey(result.TenantId));
    }

    [Fact]
    public async Task ValidateAsync_RejectsTamperedPayload()
    {
        var issuer = CreateIssuer();
        var token = IssueWith(issuer, TestUser(), ["editors"]);
        var segments = token.Token.Split('.');
        var swapped = string.Join('.', segments[0], Reverse(segments[1]), segments[2]);

        Assert.True(await issuer.ValidateAsync(swapped) is { IsValid: false });
        Assert.True(await issuer.ValidateAsync(token.Token + "x") is { IsValid: false });

        static string Reverse(string value)
        {
            var characters = value.ToCharArray();
            Array.Reverse(characters);
            return new string(characters);
        }
    }

    [Fact]
    public async Task ValidateAsync_RejectsForeignIssuerAndAudience()
    {
        var issuer = CreateIssuer();
        var token = IssueWith(issuer, TestUser(), []);

        var wrongIssuer = CreateIssuer(options => options.Issuer = "someone-else");
        var wrongAudience = CreateIssuer(options => options.Audience = "other-api");

        Assert.True((await wrongIssuer.ValidateAsync(token.Token)).IsValid == false);
        Assert.True((await wrongAudience.ValidateAsync(token.Token)).IsValid == false);
    }

    [Fact]
    public async Task ValidateAsync_RejectsTokenSignedWithAnotherKey()
    {
        var issuer = CreateIssuer(options =>
        {
            options.SigningKeys.Clear();
            options.SigningKeys.Add(Key("key-1", OtherSecret));
        });
        var token = IssueWith(issuer, TestUser(), []);

        Assert.False((await CreateIssuer().ValidateAsync(token.Token)).IsValid);
    }

    [Fact]
    public async Task ValidateAsync_RejectsUnsignedToken()
    {
        var issuer = CreateIssuer();
        var header = Base64UrlEncode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncode("{\"sub\":\"12345\",\"iss\":\"motte-test\",\"aud\":\"motte-test-api\"}");

        var result = await issuer.ValidateAsync($"{header}.{payload}.");

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_RejectsExpiredTokenBeyondSkew()
    {
        // IdentityModel compares nbf/exp against the system clock, so the issuing clock is shifted
        // backwards instead of advancing a fake clock.
        var withinSkew = CreateIssuer(clock: new TestTimeProvider(DateTimeOffset.UtcNow.AddMinutes(-5).AddSeconds(-30)));
        var recent = IssueWith(withinSkew, TestUser(), []);
        Assert.True((await withinSkew.ValidateAsync(recent.Token)).IsValid);

        var expired = CreateIssuer(clock: new TestTimeProvider(DateTimeOffset.UtcNow.AddMinutes(-10)));
        var stale = IssueWith(expired, TestUser(), []);
        Assert.False((await expired.ValidateAsync(stale.Token)).IsValid);
    }

    [Fact]
    public async Task ValidationAcceptsRotatedKeyUntilItsWindowCloses()
    {
        var clock = new TestTimeProvider(DateTimeOffset.UtcNow);
        var oldKey = Key("key-1", Secret);
        var issuer = CreateIssuer(options =>
        {
            options.SigningKeys.Clear();
            options.SigningKeys.Add(oldKey);
        }, clock: clock);
        var token = IssueWith(issuer, TestUser(), []);

        // Rotation overlap: the new key signs while the old one still validates issued tokens.
        var rotated = CreateIssuer(options =>
        {
            options.SigningKeys.Clear();
            options.SigningKeys.Add(new MotteJwtSigningKey
            {
                KeyId = "key-2",
                Base64Secret = Convert.ToBase64String(OtherSecret),
                IsActiveForSigning = true,
            });
            options.SigningKeys.Add(inactive(oldKey));
        }, clock: clock);

        Assert.True((await rotated.ValidateAsync(token.Token)).IsValid);

        var retired = CreateIssuer(options =>
        {
            options.SigningKeys.Clear();
            options.SigningKeys.Add(new MotteJwtSigningKey
            {
                KeyId = "key-2",
                Base64Secret = Convert.ToBase64String(OtherSecret),
                IsActiveForSigning = true,
            });
            options.SigningKeys.Add(new MotteJwtSigningKey
            {
                KeyId = "key-1",
                Base64Secret = Convert.ToBase64String(Secret),
                ExpiresUtc = clock.GetUtcNow().UtcDateTime,
            });
        }, clock: clock);

        Assert.False((await retired.ValidateAsync(token.Token)).IsValid);
    }

    [Fact]
    public async Task ValidateAsync_RejectsAlgorithmSubstitutionWithSameSecret()
    {
        // Re-signing with HS512 under the same secret must not be accepted as an HS256 token.
        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(64);
        var key = new SymmetricSecurityKey(secret) { KeyId = "shared" };
        var handler = new JsonWebTokenHandler();
        var substituted = handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(Microsoft.IdentityModel.JsonWebTokens.JwtRegisteredClaimNames.Sub, "12345")]),
            Issuer = "motte-test",
            Audience = "motte-test-api",
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha512),
        });

        var options = new MotteJwtOptions { Issuer = "motte-test", Audience = "motte-test-api" };
        options.SigningKeys.Add(new MotteJwtSigningKey
        {
            KeyId = "shared",
            Base64Secret = Convert.ToBase64String(secret),
            IsActiveForSigning = true,
        });
        var verifier = new MotteAccessTokenIssuer(
            new OptionsWrapper<MotteJwtOptions>(options),
            new TestTimeProvider(DateTimeOffset.UtcNow));

        Assert.False((await verifier.ValidateAsync(substituted)).IsValid);
    }

    [Fact]
    public void Options_RejectUnusableKeyMaterial()
    {
        Assert.Throws<InvalidOperationException>(() => CreateIssuer(options => options.SigningKeys.Clear()));

        Assert.Throws<InvalidOperationException>(() => CreateIssuer(options =>
        {
            options.SigningKeys.Add(new MotteJwtSigningKey { KeyId = "short", Base64Secret = Convert.ToBase64String(new byte[16]) });
        }));

        Assert.Throws<InvalidOperationException>(() => CreateIssuer(options =>
        {
            options.SigningKeys.Add(new MotteJwtSigningKey { KeyId = "broken", Base64Secret = "not base64!!" });
        }));

        Assert.Throws<InvalidOperationException>(() => CreateIssuer(options =>
        {
            options.SigningKeys.Add(Key("dup", Secret));
            options.SigningKeys.Add(Key("dup", OtherSecret));
        }));

        Assert.Throws<InvalidOperationException>(() => CreateIssuer(options =>
        {
            options.SigningKeys.Clear();
            options.SigningKeys.Add(Key("a", Secret));
            options.SigningKeys.Add(Key("b", OtherSecret));
        }));

        Assert.Throws<ArgumentOutOfRangeException>(() => CreateIssuer(options =>
        {
            options.AccessTokenLifetime = TimeSpan.FromHours(2);
        }));
    }

    [Fact]
    public void Issue_RejectsSubjectWithoutStamp()
    {
        var issuer = CreateIssuer();

        Assert.Throws<ArgumentException>(() => IssueWith(issuer, new MotteAccessTokenSubject(1, "ada", "", null, []), []));
    }

    static string TenantKey(long? tenantId) => tenantId switch
    {
        1 => "acme",
        _ => tenantId?.ToString() ?? "host",
    };

    static MotteJwtSigningKey inactive(MotteJwtSigningKey key) => new()
    {
        KeyId = key.KeyId,
        Base64Secret = key.Base64Secret,
        NotBeforeUtc = key.NotBeforeUtc,
        ExpiresUtc = key.ExpiresUtc,
    };

    static MotteJwtSigningKey Key(string keyId, byte[] secret) => new()
    {
        KeyId = keyId,
        Base64Secret = Convert.ToBase64String(secret),
        IsActiveForSigning = true,
    };

    static string Base64UrlEncode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    static MotteAccessTokenSubject TestUser()
        => new(12345, "ada", "stamp-1", 1, []);

    static MotteAccessToken IssueWith(MotteAccessTokenIssuer issuer, MotteAccessTokenSubject subject, IReadOnlyList<string> roleNames)
        => issuer.Issue(subject with { RoleNames = roleNames });

    static MotteAccessTokenIssuer CreateIssuer(
        Action<MotteJwtOptions>? configure = null,
        TestTimeProvider? clock = null)
    {
        var options = new MotteJwtOptions
        {
            Issuer = "motte-test",
            Audience = "motte-test-api",
            AccessTokenLifetime = TimeSpan.FromMinutes(5),
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        options.SigningKeys.Add(Key("key-1", Secret));
        configure?.Invoke(options);
        return new MotteAccessTokenIssuer(
            new OptionsWrapper<MotteJwtOptions>(options),
            clock ?? new TestTimeProvider(DateTimeOffset.UtcNow));
    }
}
