using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyApi.Application.Abstractions.Authentication;
using MyApi.Domain.Entities;
using MyApi.Infrastructure;
using MyApi.Infrastructure.Configuration;
using MyApi.Presentation.Authentication;
using MyApi.Presentation.Extensions;

namespace MyApi.Tests;

public sealed class AuthenticationOptionsTests
{
    private const string DevelopmentSigningKey = "use-a-long-secret-key-with-at-least-32-characters";
    private const string DevelopmentApiKey = "YOUR-DEVELOPMENT-API-KEY";

    [Fact]
    public void Development_keys_merge_with_shared_settings_and_produce_a_valid_bearer_token()
    {
        using var configuration = Configuration();
        using var services = Services(configuration);
        services.GetRequiredService<IStartupValidator>().Validate();

        JwtSettings jwt = services.GetRequiredService<IOptions<JwtSettings>>().Value;
        ApiKeySettings apiKey = services.GetRequiredService<IOptions<ApiKeySettings>>().Value;
        Assert.Equal(DevelopmentSigningKey, jwt.Key);
        Assert.Equal("MyApi", jwt.Issuer);
        Assert.Equal("MyApiClient", jwt.Audience);
        Assert.Equal(15, jwt.ExpirationMinutes);
        Assert.Equal(7, jwt.RefreshTokenExpirationDays);
        Assert.Equal(DevelopmentApiKey, apiKey.Key);
        Assert.Equal("ApiKey", apiKey.HeaderName);

        using var scope = services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<ITokenService>().CreateAccessToken(
            new User { Id = "options-test-user" }, [], []);
        JwtBearerOptions bearer = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        new JwtSecurityTokenHandler().ValidateToken(token.AccessToken, bearer.TokenValidationParameters, out var validated);
        Assert.Equal("MyApi", validated.Issuer);
        Assert.Equal(TimeSpan.Zero, bearer.TokenValidationParameters.ClockSkew);
        Assert.NotNull(bearer.Events.OnTokenValidated);
        Assert.NotNull(bearer.Events.OnChallenge);
    }

    [Fact]
    public void Higher_priority_configuration_overrides_the_Development_keys()
    {
        using var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "higher-priority-signing-key-with-at-least-32-characters",
            ["ApiKeyAuthentication:Key"] = "higher-priority-api-key",
            ["ApiKeyAuthentication:HeaderName"] = "X-Application-Key"
        });
        using var services = Services(configuration);
        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.Equal(configuration["Jwt:Key"], services.GetRequiredService<IOptions<JwtSettings>>().Value.Key);
        var apiKey = services.GetRequiredService<IOptions<ApiKeySettings>>().Value;
        Assert.Equal("higher-priority-api-key", apiKey.Key);
        Assert.Equal("X-Application-Key", apiKey.HeaderName);
    }

    [Fact]
    public void Configuration_reload_cannot_make_token_signing_and_validation_use_different_settings()
    {
        using var configuration = Configuration();
        using var services = Services(configuration);
        services.GetRequiredService<IStartupValidator>().Validate();
        JwtSettings originalJwt = services.GetRequiredService<IOptions<JwtSettings>>().Value;
        ApiKeySettings originalApiKey = services.GetRequiredService<IOptions<ApiKeySettings>>().Value;

        // Simulate a reload after startup, before bearer options have been resolved.
        configuration["Jwt:Key"] = "a-different-signing-key-with-at-least-32-characters";
        configuration["Jwt:Issuer"] = "ChangedIssuer";
        configuration["Jwt:Audience"] = "ChangedAudience";
        configuration["ApiKeyAuthentication:Key"] = "changed-api-key";
        configuration.Reload();

        using var scope = services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<ITokenService>().CreateAccessToken(new User(), [], []);
        var bearer = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        new JwtSecurityTokenHandler().ValidateToken(token.AccessToken, bearer.TokenValidationParameters, out _);
        Assert.Equal("MyApi", bearer.TokenValidationParameters.ValidIssuer);
        Assert.Equal("MyApiClient", bearer.TokenValidationParameters.ValidAudience);
        Assert.Same(originalJwt, services.GetRequiredService<IOptions<JwtSettings>>().Value);
        Assert.Same(originalApiKey, services.GetRequiredService<IOptions<ApiKeySettings>>().Value);
    }

    [Fact]
    public void The_bearer_setup_does_not_change_other_named_authentication_schemes()
    {
        using var configuration = Configuration();
        using var services = Services(configuration);
        var other = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("OtherScheme");
        Assert.Null(other.TokenValidationParameters.IssuerSigningKey);
        Assert.Null(other.TokenValidationParameters.ValidIssuer);
    }

    [Theory]
    [InlineData("Jwt:Key", "", "JWT signing key")]
    [InlineData("Jwt:Key", "short-key", "JWT signing key")]
    [InlineData("Jwt:Issuer", "", "JWT issuer")]
    [InlineData("Jwt:Audience", " ", "JWT audience")]
    [InlineData("Jwt:ExpirationMinutes", "0", "JWT expiration")]
    [InlineData("Jwt:ExpirationMinutes", "61", "JWT expiration")]
    [InlineData("Jwt:RefreshTokenExpirationDays", "0", "Refresh-token expiration")]
    [InlineData("Jwt:RefreshTokenExpirationDays", "91", "Refresh-token expiration")]
    [InlineData("ApiKeyAuthentication:Key", "", "API key")]
    [InlineData("ApiKeyAuthentication:HeaderName", " ", "API-key header name")]
    public void Invalid_authentication_settings_fail_startup_validation(string key, string value, string expectedMessage)
    {
        using var configuration = Configuration(new Dictionary<string, string?> { [key] = value });
        using var services = Services(configuration);
        var failure = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
        Assert.Contains(expectedMessage, failure.Message);
        Assert.DoesNotContain(DevelopmentSigningKey, failure.Message);
        Assert.DoesNotContain(DevelopmentApiKey, failure.Message);
    }

    private static ServiceProvider Services(IConfiguration configuration) => new ServiceCollection()
        .AddLogging()
        .AddSingleton(configuration)
        .AddInfrastructure(configuration)
        .AddPresentation(configuration)
        .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    private static ConfigurationRoot Configuration(Dictionary<string, string?>? overrides = null)
    {
        // Same section split as appsettings.json and appsettings.Development.json.
        // Test data is independent of developers' local credentials and environment.
        const string common = """
            {
              "Jwt": { "Issuer": "MyApi", "Audience": "MyApiClient", "ExpirationMinutes": 15, "RefreshTokenExpirationDays": 7 },
              "ApiKeyAuthentication": { "HeaderName": "ApiKey" }
            }
            """;
        const string development = """
            {
              "Jwt": { "Key": "use-a-long-secret-key-with-at-least-32-characters" },
              "ApiKeyAuthentication": { "Key": "YOUR-DEVELOPMENT-API-KEY" }
            }
            """;
        var json = new ConfigurationBuilder()
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(common)))
            .AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(development)))
            .Build();
        // The outer provider can reload without trying to reread consumed JSON streams.
        return (ConfigurationRoot)new ConfigurationBuilder()
            .AddConfiguration(json, shouldDisposeConfiguration: true)
            .AddInMemoryCollection(overrides ?? [])
            .Build();
    }
}
