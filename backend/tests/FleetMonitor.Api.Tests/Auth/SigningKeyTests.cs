using FleetMonitor.Api.Modules.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Tests.Auth;

// The API refuses to start with the published placeholder key from .env.example
// (Program.cs runs these validations before anything else and exits with code 1).
public class SigningKeyTests
{
    private static JwtOptions Resolve(string signingKey)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = signingKey })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config);
        services.AddAuthModule();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IStartupValidator>().Validate(); // what Program.cs calls
        return provider.GetRequiredService<IOptions<JwtOptions>>().Value;
    }

    [Fact]
    public void The_env_example_placeholder_is_rejected_with_a_clear_message()
    {
        var ex = Assert.Throws<OptionsValidationException>(() => Resolve(JwtOptions.EnvExamplePlaceholder));
        Assert.Contains("placeholder from .env.example", ex.Message);
        Assert.Contains("./setup.sh", ex.Message);
        Assert.DoesNotContain(JwtOptions.EnvExamplePlaceholder, ex.Message); // names the setting, not the value
    }

    [Fact]
    public void A_random_key_is_accepted()
    {
        Assert.Equal(64, Resolve(Convert.ToHexString(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray())).SigningKey.Length);
    }

    [Fact]
    public void The_constant_matches_env_example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, ".env.example")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var line = File.ReadLines(Path.Combine(dir.FullName, ".env.example"))
            .Single(l => l.StartsWith("Jwt__SigningKey=", StringComparison.Ordinal));
        Assert.Equal($"Jwt__SigningKey={JwtOptions.EnvExamplePlaceholder}", line);
    }
}
