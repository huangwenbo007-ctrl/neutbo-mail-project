using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeutboMail;

internal sealed record ExternalOAuthGrant(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)
{
    public string? MailboxAddress { get; init; }
    public override string ToString() => nameof(ExternalOAuthGrant);
}

internal sealed class ExternalOAuth
{
    private sealed record Provider(string Authorize, string Token, string Scope, string RedirectHost, bool Google);
    private static readonly HttpClient DefaultHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(25) };
    private readonly HttpClient http;
    private readonly Action<Uri> openBrowser;

    internal ExternalOAuth(HttpClient? http = null, Action<Uri>? openBrowser = null)
    {
        this.http = http ?? DefaultHttp;
        this.openBrowser = openBrowser ?? LoopbackAuthorization.OpenBrowser;
    }

    private static Provider GetProvider(string provider) => provider switch
    {
        "gmail" => new("https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token",
            "https://mail.google.com/ openid email", "127.0.0.1", true),
        "outlook" => new("https://login.microsoftonline.com/consumers/oauth2/v2.0/authorize",
            "https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
            "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access",
            "localhost", false),
        _ => throw new MailApiException("此邮箱服务不支持浏览器授权。", 400)
    };

    private const string MicrosoftIdentityScope = "openid email profile";

    public async Task<ExternalOAuthGrant> AuthorizeAsync(string provider, string email, string clientId,
        string? clientSecret, CancellationToken ct)
    {
        var settings = GetProvider(provider);
        using var listener = new LoopbackAuthorization(settings.RedirectHost);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var redirect = listener.RedirectUri;
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        string state = Base64Url(RandomNumberGenerator.GetBytes(32));
        string nonce = Base64Url(RandomNumberGenerator.GetBytes(32));
        var parameters = new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["redirect_uri"] = redirect.AbsoluteUri, ["response_type"] = "code",
            ["scope"] = settings.Google ? settings.Scope : settings.Scope + " " + MicrosoftIdentityScope,
            ["state"] = state, ["nonce"] = nonce,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256", ["prompt"] = settings.Google ? "consent select_account" : "select_account"
        };
        if (!string.IsNullOrWhiteSpace(email)) parameters["login_hint"] = email;
        if (settings.Google) parameters["access_type"] = "offline";
        using var query = new FormUrlEncodedContent(parameters);
        openBrowser(new Uri(settings.Authorize + "?" + await query.ReadAsStringAsync(timeout.Token)));
        var callback = await listener.ReceiveAsync(state, timeout.Token);
        if (callback.Code == null)
            throw new MailApiException("邮箱授权未完成。请在浏览器中同意访问后重试。", 422);
        return await ExchangeAsync(settings, clientId, clientSecret, new()
        {
            ["grant_type"] = "authorization_code", ["code"] = callback.Code,
            ["code_verifier"] = verifier, ["redirect_uri"] = redirect.AbsoluteUri
        }, null, timeout.Token, nonce);
    }

    public Task<ExternalOAuthGrant> RefreshAsync(string provider, string clientId, string? clientSecret,
        string refreshToken, CancellationToken ct) => ExchangeAsync(GetProvider(provider), clientId, clientSecret, new()
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken
        }, refreshToken, ct);

    private async Task<ExternalOAuthGrant> ExchangeAsync(Provider settings, string clientId, string? clientSecret,
        Dictionary<string, string> fields, string? existingRefreshToken, CancellationToken ct, string? nonce = null)
    {
        fields["client_id"] = clientId;
        if (settings.Google && !string.IsNullOrEmpty(clientSecret)) fields["client_secret"] = clientSecret;
        if (!settings.Google) fields["scope"] = nonce == null ? settings.Scope : settings.Scope + " " + MicrosoftIdentityScope;
        using var form = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(settings.Token, form, ct);
        TokenResponse? token;
        try { token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct); }
        catch (JsonException) { token = null; }
        if (!response.IsSuccessStatusCode || token?.AccessToken is not { Length: > 0 } access || token.ExpiresIn <= 0)
        {
            string message = token?.Error switch
            {
                "invalid_client" or "unauthorized_client" => "邮箱平台未接受桌面应用凭证，请检查客户端设置。",
                "invalid_grant" => "邮箱授权已失效。请打开「添加外部邮箱」，选择该账号并重新授权。",
                _ => "暂时无法从邮箱平台取得授权，请检查平台设置后重试。"
            };
            throw new MailApiException(message, 422);
        }
        string? refresh = string.IsNullOrEmpty(token.RefreshToken) ? existingRefreshToken : token.RefreshToken;
        if (refresh == null) throw new MailApiException("邮箱平台未提供持续访问权限，请重新授权。", 422);
        return new(access, refresh, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn))
        {
            // The ID token comes directly from the fixed provider token endpoint over TLS.
            MailboxAddress = nonce == null ? null : ReadMailboxAddress(token.IdToken, settings.Google, clientId, nonce)
        };
    }

    internal static string? ReadMailboxAddress(string? idToken, bool google, string clientId, string nonce)
    {
        if (idToken is not { Length: > 0 and < 32768 }) return null;
        try
        {
            var parts = idToken.Split('.');
            if (parts.Length != 3) return null;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload.PadRight((payload.Length + 3) / 4 * 4, '=')));
            var claims = json.RootElement;
            string? Read(string key) => claims.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            var issuer = Read("iss");
            if (google ? issuer is not ("https://accounts.google.com" or "accounts.google.com")
                : issuer != "https://login.microsoftonline.com/9188040d-6c67-4c5b-b112-36a304b66dad/v2.0") return null;
            if (Read("aud") != clientId || Read("nonce") != nonce ||
                !claims.TryGetProperty("exp", out var expires) || !expires.TryGetInt64(out long expiry) ||
                expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            if (google && (!claims.TryGetProperty("email_verified", out var verified) || verified.ValueKind != JsonValueKind.True))
                return null;
            return Read("email") ?? (google ? null : Read("preferred_username"));
        }
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException) { return null; }
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("error")] string? Error,
        [property: JsonPropertyName("id_token")] string? IdToken);
}
