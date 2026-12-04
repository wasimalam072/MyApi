using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MyApi.Application.Common;
using MyApi.Application.Contracts.Auth;
using MyApi.Application.Contracts.Users;
using MyApi.Domain.Constants;
using MyApi.Domain.Entities;
using MyApi.Persistence.Identity;
using MyApi.Client;

namespace MyApi.IntegrationTests;

public sealed class RefreshTokenTests
{
    private const string RefreshUrl = "/api/v1/auth/refresh";
    private const string RevokeUrl = "/api/v1/auth/revoke";
    private const string ProfileUrl = "/api/v1/users/GetCurrentUser";

    [Fact]
    public async Task Reusable_client_logs_in_automatically_renews_and_logs_out_against_the_real_API()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = new MyApiClient(factory.Server.CreateHandler(), factory.Client(),
            new MyApiClientOptions
            {
                BaseAddress = new Uri("https://localhost/"), ApiKey = factory.ApiKey,
                RefreshBeforeExpiry = TimeSpan.FromHours(1)
            });
        var login = await client.LoginAsync(new LoginRequest { Email = factory.AdminEmail, Password = factory.Password });
        Assert.True(login.Success);
        var profile = await ApiAssert.Data<RegisteredUserResponse>(client.Api.GetAsync(ProfileUrl));
        Assert.Equal(login.Data!.UserId, profile.UserId);
        await using var database = factory.CreateDbContext();
        Assert.Equal(2, await database.Set<RefreshToken>().CountAsync());
        Assert.Equal(1, await database.Set<RefreshToken>().CountAsync(token => token.RevokedAtUtc == null));
        await client.LogoutAsync();
        Assert.False(client.IsAuthenticated);
        Assert.False(await database.Set<RefreshToken>().AnyAsync(token => token.RevokedAtUtc == null));
    }

    [Fact]
    public async Task Login_stores_only_the_hash_and_rotation_issues_a_working_token_pair()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        using var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = factory.AdminEmail, Password = factory.Password });
        Assert.True(loginResponse.Headers.CacheControl?.NoStore);
        var login = (await loginResponse.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!;
        Assert.Equal(86, login.RefreshToken.Length);
        await using var database = factory.CreateDbContext();
        var original = await database.Set<RefreshToken>().AsNoTracking().SingleAsync();
        Assert.Equal(Hash(login.RefreshToken), original.TokenHash);
        Assert.NotEqual(login.RefreshToken, original.TokenHash);
        Assert.NotEqual(Guid.Empty, original.FamilyId);

        var renewed = await RefreshAsync(client, login.RefreshToken);
        Assert.NotEqual(login.AccessToken, renewed.AccessToken);
        Assert.NotEqual(login.RefreshToken, renewed.RefreshToken);
        Assert.Equal(login.RefreshTokenExpiresAtUtc, renewed.RefreshTokenExpiresAtUtc);
        var tokens = await database.Set<RefreshToken>().AsNoTracking().OrderBy(token => token.Id).ToArrayAsync();
        Assert.Equal(2, tokens.Length);
        Assert.NotNull(tokens[0].RevokedAtUtc);
        Assert.Equal(tokens[1].TokenHash, tokens[0].ReplacedByTokenHash);
        Assert.Equal(tokens[0].FamilyId, tokens[1].FamilyId);
        using var authorized = factory.Client(renewed.AccessToken);
        Assert.Equal(login.UserId, (await ApiAssert.Data<RegisteredUserResponse>(authorized.GetAsync(ProfileUrl))).UserId);
    }

    [Fact]
    public async Task Replay_revokes_descendants_but_leaves_a_separate_login_usable()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var first = await LoginAsync(factory, client);
        var independent = await LoginAsync(factory, client);
        var second = await RefreshAsync(client, first.RefreshToken);
        var third = await RefreshAsync(client, second.RefreshToken);
        await InvalidRefreshAsync(client, first.RefreshToken);
        await InvalidRefreshAsync(client, third.RefreshToken);
        await RefreshAsync(client, independent.RefreshToken);
    }

    [Fact]
    public async Task Logout_accepts_an_old_family_token_and_is_idempotent_without_an_access_token()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        var renewed = await RefreshAsync(client, login.RefreshToken);
        foreach (string token in new[] { login.RefreshToken, login.RefreshToken, new string('x', 86) })
            await ApiAssert.Response<object>(client.PostAsJsonAsync(RevokeUrl,
                new RefreshTokenRequest { RefreshToken = token }), HttpStatusCode.OK);
        await InvalidRefreshAsync(client, renewed.RefreshToken);
    }

    [Fact]
    public async Task Expired_unknown_and_missing_refresh_tokens_are_rejected()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        await using (var database = factory.CreateDbContext())
            await database.Set<RefreshToken>().ExecuteUpdateAsync(update =>
                update.SetProperty(token => token.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await InvalidRefreshAsync(client, login.RefreshToken);
        await InvalidRefreshAsync(client, new string('x', 86));
        await ApiAssert.Response<object>(client.PostAsJsonAsync(RefreshUrl, new { }), HttpStatusCode.BadRequest);
        await ApiAssert.Response<object>(client.PostAsJsonAsync(RefreshUrl, new { refreshToken = new string('x', 257) }), HttpStatusCode.BadRequest);
        client.DefaultRequestHeaders.Remove("ApiKey");
        using var missingKey = await client.PostAsJsonAsync(RefreshUrl, new RefreshTokenRequest { RefreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, missingKey.StatusCode);
        Assert.Empty(missingKey.Headers.WwwAuthenticate);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("lockout")]
    [InlineData("delete")]
    public async Task Refresh_rejects_accounts_after_security_changes(string change)
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(login.UserId))!;
            var result = change switch
            {
                "password" => await users.ChangePasswordAsync(user, factory.Password, "Changed-Password-9!"),
                "lockout" => await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10)),
                _ => await users.DeleteAsync(user)
            };
            Assert.True(result.Succeeded);
        }
        await InvalidRefreshAsync(client, login.RefreshToken);
        if (change is "lockout" or "delete")
        {
            using var access = factory.Client(login.AccessToken);
            await ApiAssert.Response<object>(access.GetAsync(ProfileUrl), HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Refreshed_tokens_use_current_roles_and_permissions()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(login.UserId))!;
            Assert.True((await users.RemoveFromRoleAsync(user, ApplicationRoles.Admin)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, ApplicationRoles.User)).Succeeded);
        }
        var renewed = await RefreshAsync(client, login.RefreshToken);
        Assert.Equal([ApplicationRoles.User], renewed.Roles);
        Assert.DoesNotContain(Permissions.UsersDelete, renewed.Permissions);
        using var access = factory.Client(renewed.AccessToken);
        await ApiAssert.Response<object>(access.GetAsync("/api/v1/adminusers/AllRegisteredUsers"), HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    public async Task Invalid_access_tokens_are_rejected_but_refresh_works_without_them(string failure)
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        var original = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken);
        string key = failure == "signature" ? new string('x', 64) : "integration-test-signing-key-with-at-least-32-characters";
        var invalid = new JwtSecurityToken(
            issuer: failure == "issuer" ? "wrong" : original.Issuer,
            audience: failure == "audience" ? "wrong" : original.Audiences.Single(),
            claims: original.Claims.Where(claim => claim.Type is not ("iss" or "aud" or "nbf" or "exp")),
            notBefore: DateTime.UtcNow.AddMinutes(-20),
            expires: failure == "expired" ? DateTime.UtcNow.AddMinutes(-1) : DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        using var access = factory.Client(new JwtSecurityTokenHandler().WriteToken(invalid));
        using var denied = await access.GetAsync(ProfileUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Contains(denied.Headers.WwwAuthenticate, challenge =>
            challenge.Scheme == "Bearer" && challenge.Parameter == "error=\"invalid_token\"");
        await RefreshAsync(client, login.RefreshToken);
    }

    [Fact]
    public async Task Failed_replacement_insert_rolls_back_consumption_of_the_old_token()
    {
        var failure = new FailRefreshInsert();
        await using var factory = await PermissionApiFactory.StartAsync(failure);
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        failure.Enabled = true;
        await ApiAssert.Response<object>(client.PostAsJsonAsync(RefreshUrl,
            new RefreshTokenRequest { RefreshToken = login.RefreshToken }), HttpStatusCode.InternalServerError);
        failure.Enabled = false;
        await using (var database = factory.CreateDbContext())
            Assert.Null((await database.Set<RefreshToken>().SingleAsync()).RevokedAtUtc);
        await RefreshAsync(client, login.RefreshToken);
    }

    [SqlServerFact]
    public async Task Concurrent_refreshes_have_one_winner_and_revoke_the_compromised_family()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync(RefreshUrl,
            new RefreshTokenRequest { RefreshToken = login.RefreshToken }))).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Unauthorized);
            var winner = (await responses.Single(response => response.IsSuccessStatusCode)
                .Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!;
            await InvalidRefreshAsync(client, winner.RefreshToken);
            await using var database = factory.CreateDbContext();
            Assert.False(await database.Set<RefreshToken>().AnyAsync(token => token.RevokedAtUtc == null));
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [SqlServerFact]
    public async Task Concurrent_logout_and_rotation_leave_no_active_descendant()
    {
        await using var factory = await PermissionApiFactory.StartAsync();
        using var client = factory.Client();
        var login = await LoginAsync(factory, client);
        var renewed = await RefreshAsync(client, login.RefreshToken);
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync(RevokeUrl, new RefreshTokenRequest { RefreshToken = login.RefreshToken }),
            client.PostAsJsonAsync(RefreshUrl, new RefreshTokenRequest { RefreshToken = renewed.RefreshToken }))
            .WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized });
            await using var database = factory.CreateDbContext();
            Assert.False(await database.Set<RefreshToken>().AnyAsync(token => token.RevokedAtUtc == null));
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    private static Task<LoginResponse> LoginAsync(PermissionApiFactory factory, HttpClient client) =>
        ApiAssert.Data<LoginResponse>(client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = factory.AdminEmail, Password = factory.Password }));

    private static Task<LoginResponse> RefreshAsync(HttpClient client, string token) =>
        ApiAssert.Data<LoginResponse>(client.PostAsJsonAsync(RefreshUrl, new RefreshTokenRequest { RefreshToken = token }));

    private static Task<ApiResponse<object>> InvalidRefreshAsync(HttpClient client, string token) =>
        ApiAssert.Response<object>(client.PostAsJsonAsync(RefreshUrl, new RefreshTokenRequest { RefreshToken = token }), HttpStatusCode.Unauthorized);

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private sealed class FailRefreshInsert : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries<RefreshToken>().Any(entry => entry.State == EntityState.Added))
                throw new InvalidOperationException("Simulated refresh-token insert failure.");
            return ValueTask.FromResult(result);
        }
    }
}
