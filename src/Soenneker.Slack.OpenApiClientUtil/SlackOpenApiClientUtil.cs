using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Soenneker.Dictionaries.Singletons;
using Soenneker.Extensions.Configuration;
using Soenneker.Extensions.ValueTask;
using Soenneker.Slack.HttpClients.Abstract;
using Soenneker.Slack.OpenApiClientUtil.Abstract;
using Soenneker.Slack.OpenApiClient;

namespace Soenneker.Slack.OpenApiClientUtil;

/// <inheritdoc cref="ISlackOpenApiClientUtil" />
public sealed class SlackOpenApiClientUtil : ISlackOpenApiClientUtil
{
    private volatile string? _lastConnectionKey;
    private readonly SingletonDictionary<SlackOpenApiClient> _clients;
    private readonly ISlackOpenApiHttpClient _httpClientUtil;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;

    public SlackOpenApiClientUtil(ISlackOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _httpClientUtil = httpClientUtil;
        _configuration = configuration;
        _baseUrl = configuration["Slack:ClientBaseUrl"] ?? "https://slack.com";
        _clients = new SingletonDictionary<SlackOpenApiClient>(CreateClient);
    }

    private async ValueTask<SlackOpenApiClient> CreateClient(string connectionKey, CancellationToken token)
    {
        (string apiKey, string baseUrl) = ParseConnectionKey(connectionKey);
        HttpClient httpClient = await _httpClientUtil.Get(apiKey, baseUrl, token).NoSync();

        var requestAdapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient)
        {
            BaseUrl = httpClient.BaseAddress!.ToString().TrimEnd('/')
        };

        return new SlackOpenApiClient(requestAdapter);
    }

    public ValueTask<SlackOpenApiClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("Slack:ApiKey"), _baseUrl, cancellationToken);
    }

    public ValueTask<SlackOpenApiClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, _baseUrl, cancellationToken);
    }

    public ValueTask<SlackOpenApiClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        if (apiKey.Contains('\0'))
            throw new ArgumentException("A credential cannot contain the connection key separator.", nameof(apiKey));

        // Compare against the existing dictionary key before allocating a URI and a new composite string.
        string? key = _lastConnectionKey;
        if (key is null || key.Length <= apiKey.Length || key[apiKey.Length] != '\0' ||
            !key.AsSpan(0, apiKey.Length).SequenceEqual(apiKey) ||
            !key.AsSpan(apiKey.Length + 1).SequenceEqual(baseUrl.AsSpan().TrimEnd('/')))
        {
            string normalizedBaseUrl = new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');
            key = CreateConnectionKey(apiKey, normalizedBaseUrl);
            _lastConnectionKey = key;
        }

        return _clients.Get(key, cancellationToken);
    }

    private static string CreateConnectionKey(string apiKey, string baseUrl) => string.Concat(apiKey, "\0", baseUrl);

    private static (string ApiKey, string BaseUrl) ParseConnectionKey(string connectionKey)
    {
        int separatorIndex = connectionKey.IndexOf('\0');

        return (connectionKey[..separatorIndex], connectionKey[(separatorIndex + 1)..]);
    }

    public void Dispose()
    {
        _lastConnectionKey = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _lastConnectionKey = null;
        return _clients.DisposeAsync();
    }
}
