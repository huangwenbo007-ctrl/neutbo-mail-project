using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using NeutboMail;

DraftTests.SearchSavedDrafts();
Console.WriteLine("PASS Local search covers draft fields and filenames without exposing paths or other accounts.");
await MailboxQueryTests.VerifyScopes();
await MailboxQueryTests.VerifyStarred();
Console.WriteLine("PASS Starred searches stay scoped, including paginated results on older servers.");
Console.WriteLine("PASS Primary, unread, unified and external queries retain their scopes and cursor.");
if (args.Contains("--check-desktop")) DesktopWorkflowTests.Run(args.Contains("--check-reader"));

if (args.Contains("--check-bundled-translation"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var result = await MailTranslationView.TranslateAsync("Your order has been shipped.", timeout.Token);
    if (!result.Contains("订单")) throw new InvalidOperationException("The bundled model did not produce Chinese.");
    Console.WriteLine("PASS Embedded translation: " + result);
}

var verificationMessage = new MailMessage
{
    Text = "Verify your email address by clicking below.",
    Content = """
        <script><a href="https://ignored.example/">Ignored</a></script>
        <a href="https://verify.example/confirm?a=1&amp;b=2"><img alt="Verify email"></a>
        <a HREF='https://verify.example/confirm?a=1&amp;b=2'>Duplicate</a>
        <a href="javascript:alert(1)">Unsafe</a>
        <a href="https://official.example@other.example/">Misleading</a>
        <a title=" href='https://ignored.example/' " href="file:///C:/example">Local</a>
        """
};
var links = MailText.GetLinks(verificationMessage.Content);
if (links.Count != 1 || links[0].Address.AbsoluteUri != "https://verify.example/confirm?a=1&b=2")
    throw new InvalidOperationException("Only the valid verification link should survive, with its query intact.");
Console.WriteLine("PASS A verification email retains its HTTPS link without enabling unsafe schemes.");

var plainLinks = MailText.GetLinks(null,
    "验证邮箱：https://verify.example/confirm?token=a%2Fb&mode=signup。\n" +
    "备选地址 <https://verify.example/other>\n" +
    "重复地址 https://verify.example/other\n" +
    "https://trusted.example@untrusted.example/path");
if (plainLinks.Count != 2 ||
    plainLinks[0].Address.AbsoluteUri != "https://verify.example/confirm?token=a%2Fb&mode=signup" ||
    plainLinks[1].Address.AbsoluteUri != "https://verify.example/other")
    throw new InvalidOperationException("Plain text verification links should preserve the token and exclude unsafe addresses.");
Console.WriteLine("PASS Plain-text links preserve verification tokens, skip duplicates and reject userinfo.");

var sampleHtml = "<table><tr><td><a style='background:#222' href='https://verify.example/confirm'>Verify email</a></td></tr></table>";
var privateView = RichMailReader.BuildDocument(sampleHtml, images: false);
var picturesView = RichMailReader.BuildDocument(sampleHtml, images: true);
if (!privateView.EndsWith(sampleHtml) ||
    !privateView.Contains("img-src data:;") ||
    !picturesView.Contains("img-src data: https:;") ||
    !picturesView.Contains("script-src 'none'; base-uri 'none'; form-action 'none'; frame-src 'none'"))
    throw new InvalidOperationException("The formatted reader must retain the email layout and restrict active content.");
Console.WriteLine("PASS Formatted mail retains table markup and restricts scripts, navigation and remote images.");

var pictures = new MailMessage
{
    Content = """
        <img src="{{domain}}attachments/banner.png" alt="Banner">
        <img src="/attachments/other.png">
        <a href="https://verify.example/confirm"><img src='//assets.example/button.png?a=1&amp;b=2'></a>
        <img src=http://assets.example/logo.png>
        """,
    AttList = [new("attachments/banner.png", "banner.png", 1, "image/png")]
};
var storedImages = new HashSet<string>(StringComparer.Ordinal);
var prepared = MailText.PrepareReaderImages(pictures, "https://mail.neutbo.com", storedImages);
if (!prepared.Contains("https://mail.neutbo.com/attachments/banner.png") ||
    !prepared.Contains("https://assets.example/button.png?a=1&amp;b=2") ||
    !prepared.Contains("https://assets.example/logo.png") ||
    !prepared.Contains("href=\"https://verify.example/confirm\"") ||
    !storedImages.SetEquals(["https://mail.neutbo.com/attachments/banner.png"]))
    throw new InvalidOperationException("The reader must resolve authorized inline images and normalize HTTPS image sources.");
Console.WriteLine("PASS The reader resolves stored inline images and normalizes external image URLs.");

var sentenceLinks = MailText.GetLinks(null, "Verify at https://verify.example/confirm?token=a%2Fb. Then close.");
if (sentenceLinks.Single().Address.AbsoluteUri != "https://verify.example/confirm?token=a%2Fb")
    throw new InvalidOperationException("Sentence punctuation must not change the verification token.");
Console.WriteLine("PASS Sentence punctuation is excluded from plain-text verification links.");

await RefreshRecoversFromTransientCredentialStoreErrorAsync();
Console.WriteLine("PASS OAuth refresh retries saving a rotated credential after a transient store error.");
CredentialDescriptionsOmitSecrets();
Console.WriteLine("PASS Credential descriptions omit passwords, client secrets and tokens.");
await UnifiedInboxTests.RetryResumesOnlyTheFailedMailboxAsync();
Console.WriteLine("PASS A unified inbox retry recovers only the failed mailbox at its previous cursor.");
AttachmentNamesFollowWindowsSaveRules();
Console.WriteLine("PASS The suggested attachment name follows Windows save rules.");
await DesktopLoginTests.GoogleSignInReturnsToTheAppAsync();
Console.WriteLine("PASS Google sign-in returns to the app and opens the cloud mailbox.");
await DesktopLoginTests.UnavailableServerDoesNotOpenBrowserAsync();
Console.WriteLine("PASS When the server cannot start Google sign-in, password login remains available.");
await DesktopLoginTests.CancellingGoogleSignInClosesTheListenerAsync();
Console.WriteLine("PASS Cancelling Google sign-in closes its loopback listener.");

MailboxIdentityMatchesProviderSession();
Console.WriteLine("PASS Browser mailbox identity is pinned to issuer, client, nonce and token validity.");

static void MailboxIdentityMatchesProviderSession()
{
    string Fixture(object claims) => "header." + Convert.ToBase64String(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".signature";
    var exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
    var google = Fixture(new { iss = "https://accounts.google.com", aud = "gmail-client", nonce = "current",
        email = "person@gmail.com", email_verified = true, exp });
    var outlook = Fixture(new { iss = "https://login.microsoftonline.com/9188040d-6c67-4c5b-b112-36a304b66dad/v2.0",
        aud = "outlook-client", nonce = "current", preferred_username = "person@outlook.com", exp });
    var unverified = Fixture(new { iss = "https://accounts.google.com", aud = "gmail-client", nonce = "current",
        email = "person@gmail.com", email_verified = false, exp });
    if (ExternalOAuth.ReadMailboxAddress(google, true, "gmail-client", "current") != "person@gmail.com" ||
        ExternalOAuth.ReadMailboxAddress(outlook, false, "outlook-client", "current") != "person@outlook.com" ||
        ExternalOAuth.ReadMailboxAddress(google, true, "gmail-client", "previous") != null ||
        ExternalOAuth.ReadMailboxAddress(outlook, false, "wrong-client", "current") != null ||
        ExternalOAuth.ReadMailboxAddress(unverified, true, "gmail-client", "current") != null)
        throw new InvalidOperationException("Unexpected external mailbox identity.");
}

static async Task RefreshRecoversFromTransientCredentialStoreErrorAsync()
{
    using var tokenProvider = new TokenProvider();
    using var http = new HttpClient(tokenProvider);
    using var timeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var mailbox = new ExternalMailboxConfig("fixture", "outlook", "reader@example.test", "");
    var saved = new ExternalCredential(null, "fixture-client", null, "fixture-previous-refresh");
    var storage = new CredentialStorage(saved);
    var authorization = new ExternalAuthorization(new ExternalOAuth(http), mailbox, saved, storage.Save);

    try
    {
        await authorization.GetAsync(timeLimit.Token);
        throw new InvalidOperationException("Expected the temporary credential store error.");
    }
    catch (IOException) { }

    var access = await authorization.GetAsync(timeLimit.Token);
    if (access != "fixture-access" || storage.Persisted.RefreshToken != "fixture-rotated-refresh" || tokenProvider.Requests != 1)
        throw new InvalidOperationException("The retry should use the valid grant and persist its new refresh token.");
}

static void CredentialDescriptionsOmitSecrets()
{
    const string appPassword = "fixture-app-password";
    const string clientSecret = "fixture-client-secret";
    const string refreshToken = "fixture-refresh-token";
    const string accessToken = "fixture-access-token";
    var stored = new ExternalCredential(appPassword, "fixture-client-id", clientSecret, refreshToken);
    var grant = new ExternalOAuthGrant(accessToken, refreshToken, DateTimeOffset.UtcNow);
    string description = $"{stored} {grant}";
    if (new[] { appPassword, clientSecret, refreshToken, accessToken }.Any(description.Contains))
        throw new InvalidOperationException("Credential descriptions must omit secret values.");
}

static void AttachmentNamesFollowWindowsSaveRules()
{
    var samples = new (string Original, string Expected)[]
    {
        ("AUX.txt", "_AUX.txt"),
        ("LPT².tar.gz", "_LPT².tar.gz"),
        ("年度报表.csv. ", "年度报表.csv"),
        ("计划表.xlsx", "计划表.xlsx"),
        ("只读\u202E说明.pdf", "只读说明.pdf"),
        (" . ", "附件")
    };
    if (samples.Any(sample => AttachmentFileName.Suggest(sample.Original) != sample.Expected))
        throw new InvalidOperationException("The attachment suggestion should keep usable names and normalize names Windows rejects.");
    var longName = AttachmentFileName.Suggest(new string('表', 260) + ".pdf");
    if (longName.Length > 255 || !longName.EndsWith(".pdf", StringComparison.Ordinal))
        throw new InvalidOperationException("A long attachment suggestion should keep the file extension.");
}

sealed class TokenProvider : HttpMessageHandler
{
    public int Requests { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"access_token":"fixture-access","refresh_token":"fixture-rotated-refresh","expires_in":3600}""",
                Encoding.UTF8, "application/json")
        });
    }
}

sealed class CredentialStorage(ExternalCredential original)
{
    public ExternalCredential Persisted { get; private set; } = original;
    private bool once;

    public void Save(ExternalCredential updated)
    {
        if (!once)
        {
            once = true;
            throw new IOException("Fixture: credential store temporarily unavailable.");
        }
        Persisted = updated;
    }
}
