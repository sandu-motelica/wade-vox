using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Vox.CoreApi.Security;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// What P3 adds over P2: the identity a request acts under is one this server issued
/// after checking a password, not one the caller asserted.
///
/// These tests are deliberately about forgery and leakage rather than happy paths. A
/// login that works is easy to get right; a login that cannot be bypassed, and that
/// does not tell an attacker which accounts exist, is the part worth pinning.
/// </summary>
[Collection(VoxApiCollection.Name)]
public sealed class AuthenticationTests
{
    private readonly VoxApiFactory _api;

    public AuthenticationTests(VoxApiFactory api) => _api = api;

    private HttpClient Anonymous() => _api.CreateClient();

    private static HttpClient WithToken(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // -- registration --------------------------------------------------------

    [SkippableFact]
    public async Task Registering_returns_a_token_that_works_immediately()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var identifier = $"fresh-{Guid.NewGuid():N}"[..20];

        var registered = await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password = VoxApiFactory.TestPassword });

        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var token = (await registered.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;

        var me = await WithToken(Anonymous(), token).GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(identifier,
            (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("identifier").GetString());
    }

    [SkippableFact]
    public async Task The_same_identifier_cannot_be_registered_twice()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var identifier = $"taken-{Guid.NewGuid():N}"[..20];
        var body = new { identifier, password = VoxApiFactory.TestPassword };

        await Anonymous().PostAsJsonAsync("/api/v1/auth/register", body);

        // Without this, a second registration would overwrite the first account's hash
        // and hand somebody else's vocabularies to whoever registered last.
        var second = await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password = "a-completely-different-password" });

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [SkippableFact]
    public async Task A_short_password_is_refused()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var response = await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier = $"short-{Guid.NewGuid():N}"[..20], password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- login ---------------------------------------------------------------

    [SkippableFact]
    public async Task The_wrong_password_does_not_authenticate()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var identifier = $"wrongpw-{Guid.NewGuid():N}"[..20];
        await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password = VoxApiFactory.TestPassword });

        var response = await Anonymous().PostAsJsonAsync("/api/v1/auth/login",
            new { identifier, password = VoxApiFactory.TestPassword + "x" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task A_wrong_password_and_an_unknown_account_are_indistinguishable()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var identifier = $"oracle-{Guid.NewGuid():N}"[..20];
        await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password = VoxApiFactory.TestPassword });

        var wrongPassword = await Anonymous().PostAsJsonAsync("/api/v1/auth/login",
            new { identifier, password = "not-the-right-password" });
        var noSuchAccount = await Anonymous().PostAsJsonAsync("/api/v1/auth/login",
            new { identifier = $"ghost-{Guid.NewGuid():N}"[..20], password = "not-the-right-password" });

        // Same status and same body. Different answers would let anyone enumerate who
        // has an account here, which is exactly what a pseudonymous system must not leak.
        Assert.Equal(noSuchAccount.StatusCode, wrongPassword.StatusCode);
        Assert.Equal(await noSuchAccount.Content.ReadAsStringAsync(),
                     await wrongPassword.Content.ReadAsStringAsync());
    }

    [SkippableFact]
    public async Task No_response_ever_contains_a_hash_or_a_password()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var identifier = $"noleak-{Guid.NewGuid():N}"[..20];

        var registered = await Anonymous().PostAsJsonAsync("/api/v1/auth/register",
            new { identifier, password = VoxApiFactory.TestPassword });
        var loggedIn = await Anonymous().PostAsJsonAsync("/api/v1/auth/login",
            new { identifier, password = VoxApiFactory.TestPassword });

        foreach (var response in new[] { registered, loggedIn })
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(VoxApiFactory.TestPassword, body);
            Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("passwordSalt", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    // -- token handling ------------------------------------------------------

    [SkippableFact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // The whole difference between P2 and P3 in one assertion: this token claims to
        // be a real user and is well-formed, but this server did not sign it.
        var forged = Forge("victim", Convert.ToBase64String(new byte[48]));

        var response = await WithToken(Anonymous(), forged).GetAsync("/api/v1/collections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task An_expired_token_is_rejected()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var expired = Forge("victim", VoxApiFactory.SigningKey, lifetime: TimeSpan.FromMinutes(-5));

        var response = await WithToken(Anonymous(), expired).GetAsync("/api/v1/collections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task A_token_for_another_audience_is_rejected()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // A token minted for a different service, with the same secret, must not be
        // usable here. Without the audience check, one leaked secret compromises every
        // system that shares it.
        var wrongAudience = Forge("victim", VoxApiFactory.SigningKey, audience: "some-other-service");

        var response = await WithToken(Anonymous(), wrongAudience).GetAsync("/api/v1/collections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableTheory]
    [InlineData("not-a-token")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ2aWN0aW0ifQ.")]   // "alg" with an empty signature
    public async Task A_malformed_token_is_rejected_without_an_error(string token)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var response = await WithToken(Anonymous(), token).GetAsync("/api/v1/collections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task An_alg_none_token_is_rejected()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // The classic JWT attack: strip the signature and declare the algorithm "none".
        var header = Base64Url("""{"alg":"none","typ":"JWT"}""");
        var payload = Base64Url("""{"sub":"victim","iss":"vox-core-api","aud":"vox-clients","exp":4102444800}""");

        var response = await WithToken(Anonymous(), $"{header}.{payload}.")
            .GetAsync("/api/v1/collections");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task A_token_identifies_one_user_and_cannot_be_used_as_another()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // Alice's token names Alice however the request is dressed up. In P2 the
        // caller chose the identifier on every request, so this could not be asserted.
        var aliceToken = await _api.TokenForAsync("auth-alice");
        var client = WithToken(Anonymous(), aliceToken);
        client.DefaultRequestHeaders.Add("X-Vox-User", "auth-bob");

        var me = await client.GetAsync("/api/v1/auth/me");

        Assert.Equal("auth-alice",
            (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("identifier").GetString());
    }

    // -- hashing -------------------------------------------------------------

    [Fact]
    public void The_same_password_hashes_differently_for_two_accounts()
    {
        var hasher = new PasswordHasher();

        var first = hasher.Hash("the-same-password", iterations: 100_000);
        var second = hasher.Hash("the-same-password", iterations: 100_000);

        // Different salts, so a precomputed table cannot cover both, and equal
        // passwords are not visible as equal hashes in the store.
        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
        Assert.True(hasher.Verify("the-same-password", first.Hash, first.Salt, first.Iterations));
        Assert.True(hasher.Verify("the-same-password", second.Hash, second.Salt, second.Iterations));
    }

    [Fact]
    public void Verification_fails_safely_on_a_corrupt_record()
    {
        var hasher = new PasswordHasher();

        Assert.False(hasher.Verify("password", "not-base64!!", "also-not-base64!!", 100_000));
        Assert.False(hasher.Verify("password", "", "", 0));
    }

    [Fact]
    public void The_production_iteration_count_meets_the_shape_floor()
    {
        // The SHACL shape refuses anything below 100000. If the default were ever
        // lowered past that, registration would start failing validation instead of
        // silently weakening; this asserts the intended margin is still there.
        Assert.True(PasswordHasher.DefaultIterations >= 100_000);
    }

    // -- credentials stay out of the domain ----------------------------------

    [SkippableFact]
    public async Task Credentials_are_not_reachable_through_any_vocabulary_endpoint()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var client = await _api.ClientForAsync("creds-probe");

        var created = await client.PostAsJsonAsync("/api/v1/collections", new
        {
            titleEn = "Credential leak probe",
            titleRo = "Verificare scurgere credentiale",
            descriptionEn = "Checks that an account cannot be read through a collection.",
        });
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        // The accounts graph is never part of a user's read scope, so an export -- the
        // widest read the API offers -- cannot reach it. This asserts the structural
        // claim rather than trusting it.
        var export = await client.GetAsync($"/api/v1/collections/{id}/export?format=turtle");
        var turtle = await export.Content.ReadAsStringAsync();

        Assert.DoesNotContain("passwordHash", turtle, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordSalt", turtle, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vox:Account", turtle, StringComparison.OrdinalIgnoreCase);
    }

    // -- helpers -------------------------------------------------------------

    private static string Forge(
        string subject, string key, TimeSpan? lifetime = null, string audience = "vox-clients")
    {
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: "vox-core-api",
            audience: audience,
            claims: [new Claim(JwtRegisteredClaimNames.Sub, subject)],
            notBefore: DateTime.UtcNow.AddMinutes(-10),
            expires: DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(10)),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string Base64Url(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
