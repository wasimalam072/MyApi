using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyApi.Presentation.RateLimiting;

namespace MyApi.Tests;

public sealed class RateLimitSettingsTests
{
    [Theory]
    [InlineData("Api:TokenLimit", "0")]
    [InlineData("Api:TokenLimit", "1000001")]
    [InlineData("Authentication:TokensPerPeriod", "0")]
    [InlineData("Authentication:TokensPerPeriod", "11")]
    [InlineData("TokenRenewal:ReplenishmentPeriodSeconds", "0")]
    [InlineData("TokenRenewal:ReplenishmentPeriodSeconds", "86401")]
    public void Invalid_configuration_is_rejected_with_the_configuration_key(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:" + key] = value
        }).Build();
        var services = new ServiceCollection();
        services.AddApiRateLimiting(configuration);
        using var provider = services.BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<RateLimitSettings>>().Value);
        Assert.Contains("RateLimiting:" + key, error.Message);
    }
}
