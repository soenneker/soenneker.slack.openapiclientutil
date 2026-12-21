using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.Slack.OpenApiClientUtil.Abstract;
using Soenneker.Slack.OpenApiClientUtil.Registrars;

namespace Soenneker.Slack.OpenApiClientUtil.Tests;

public sealed class ClientReuseTests
{
    [Test]
    public async Task Credential_changes_preserve_client_isolation(CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Slack:ApiKey"] = "first";
        config["Slack:ClientBaseUrl"] = "https://example.invalid/api/";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddSlackOpenApiClientUtilAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var util = scope.ServiceProvider.GetRequiredService<ISlackOpenApiClientUtil>();

        var first = await util.Get(cancellationToken);
        config["Slack:ApiKey"] = "second";
        var second = await util.Get(cancellationToken);
        if (first == second || first != await util.Get("first", cancellationToken) || second != await util.Get("second", cancellationToken))
            throw new InvalidOperationException("Unexpected client after credential rotation.");

        await Parallel.ForAsync(0, 128, cancellationToken, async (index, token) =>
        {
            string url = $"https://example.invalid/api/{index % 8}";
            var client = await util.Get("first", url, token);
            if (client == first || client != await util.Get("first", url + "/", token) || client == await util.Get("second", url, token))
                throw new InvalidOperationException("Inconsistent endpoint normalization or credential isolation.");
        });
    }
}
