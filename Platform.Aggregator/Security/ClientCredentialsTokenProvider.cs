using System.Text.Json;

namespace Platform.Aggregator.Security;

/// <summary>
/// Лаб. 9, Ч.2: Aggregator - сервіс без користувача, тож автентифікується в IdentityServer потоком Client Credentials:
/// POST /connect/token (grant_type=client_credentials, client_id, client_secret, scope). Токен містить лише ідентичність
/// сервісу та scopes (*.read), без sub користувача. Токен кешується до закінчення терміну, а не береться на кожен виклик.
/// </summary>
public sealed class ClientCredentialsTokenProvider(
    IHttpClientFactory httpFactory, IConfiguration config, ILogger<ClientCredentialsTokenProvider> logger)
{
    public const string HttpClientName = "identityserver-token";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTime _expiresUtc;

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTime.UtcNow < _expiresUtc) return _token;

        await _gate.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _expiresUtc) return _token;

            var authority = config["IdentityServer:Authority"]
                ?? throw new InvalidOperationException("Не задано IdentityServer:Authority");

            using var http = httpFactory.CreateClient(HttpClientName);
            using var response = await http.PostAsync($"{authority.TrimEnd('/')}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = config["ClientCredentials:ClientId"] ?? "aggregator_service",
                ["client_secret"] = config["ClientCredentials:ClientSecret"] ?? "aggregator_secret",
                ["scope"] = config["ClientCredentials:Scope"] ?? "deals.read catalog.read reviews.read",
            }), ct);
            response.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            _token = doc.RootElement.GetProperty("access_token").GetString()!;
            var lifetime = doc.RootElement.GetProperty("expires_in").GetInt32();
            _expiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(lifetime - 60, 10));   // оновлюємо трохи раніше за закінчення

            logger.LogInformation("Отримано токен Client Credentials від IdentityServer на {Seconds} с", lifetime);
            return _token;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Скидає кеш, якщо сервіс відповів 401 (токен міг бути відкликаний або ключі ротовані).</summary>
    public void Invalidate() => _token = null;
}

/// <summary>Додає Bearer-токен Aggregator до кожного виклику сервісів (і HTTP, і gRPC: це той самий HttpClient-конвеєр).</summary>
public sealed class BearerTokenHandler(ClientCredentialsTokenProvider tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new("Bearer", await tokens.GetTokenAsync(ct));
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) tokens.Invalidate();
        return response;
    }
}
