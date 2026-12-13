using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Soenneker.Dictionaries.SingletonKeys;
using Soenneker.Extensions.Configuration;
using Soenneker.Extensions.ValueTask;
using Soenneker.Slack.HttpClients.Abstract;
using Soenneker.Slack.OpenApiClientUtil.Abstract;
using Soenneker.Slack.OpenApiClient;

namespace Soenneker.Slack.OpenApiClientUtil;

/// <inheritdoc cref="ISlackOpenApiClientUtil" />
public sealed class SlackOpenApiClientUtil : ISlackOpenApiClientUtil
{
    private volatile Tuple<string, string>? _lastBaseUrl;
    private readonly SingletonKeyDictionary<(string ApiKey, string BaseUrl), SlackOpenApiClient> _clients;
    private readonly ISlackOpenApiHttpClient _httpClientUtil;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;

    public SlackOpenApiClientUtil(ISlackOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _httpClientUtil = httpClientUtil;
        _configuration = configuration;
        _baseUrl = configuration["Slack:ClientBaseUrl"] ?? "https://slack.com";
        _clients = new SingletonKeyDictionary<(string ApiKey, string BaseUrl), SlackOpenApiClient>(CreateClient);
    }

    private async ValueTask<SlackOpenApiClient> CreateClient((string ApiKey, string BaseUrl) connectionKey, CancellationToken token)
    {
        (string apiKey, string baseUrl) = connectionKey;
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
            throw new ArgumentException("A credential cannot contain a null character.", nameof(apiKey));

        // Cache only URI normalization. Different credentials for the same endpoint share this work.
        Tuple<string, string>? url = _lastBaseUrl;
        if (url == null || url.Item1 != baseUrl)
        {
            string normalized = new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');
            _lastBaseUrl = url = Tuple.Create(baseUrl, normalized);
        }

        return _clients.Get((apiKey, url.Item2), cancellationToken);
    }

    public void Dispose()
    {
        _lastBaseUrl = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _lastBaseUrl = null;
        return _clients.DisposeAsync();
    }
}
