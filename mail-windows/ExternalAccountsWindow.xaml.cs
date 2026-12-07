using System.Diagnostics;
using System.Net.Mail;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace NeutboMail;

public partial class ExternalAccountsWindow : Window
{
    private readonly MailApi api;
    private readonly MailAccount owner;
    private readonly ExternalCredentialStore vault;
    private readonly ExternalOAuth oauth;
    private readonly CancellationToken session;
    private CancellationTokenSource? operation;
    private bool closed;
    private ExternalMailboxConfig? selectedConfig;
    private bool UsesBrowserAuthorization => ProviderBox.SelectedValue is "outlook" ||
        (ProviderBox.SelectedValue is "gmail" && GmailMethodBox.SelectedValue is "oauth");
    private static string DefaultClientId(string provider) => ConfigValue(provider == "gmail"
        ? "NEUTBO_GMAIL_DESKTOP_CLIENT_ID" : "NEUTBO_OUTLOOK_CLIENT_ID");
    private static string ConfigValue(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? "";
    private static string DefaultGoogleSecret => ConfigValue("NEUTBO_GMAIL_DESKTOP_CLIENT_SECRET");
    private static bool HasDefaultAuthorization(string provider) => provider switch
    {
        "gmail" => DefaultClientId(provider).Length != 0 && DefaultGoogleSecret.Length != 0,
        "outlook" => Guid.TryParse(DefaultClientId(provider), out _),
        _ => false
    };
    private readonly HashSet<string> reconnected = new(StringComparer.Ordinal);
    internal IReadOnlySet<string> Reconnected => reconnected;

    private sealed record Entry(ExternalMailboxConfig Config, bool Authorized)
    {
        public string Details => Config.ProviderName + (Authorized ? " · 已在此电脑授权" : " · 待授权");
    }

    internal ExternalAccountsWindow(MailApi api, MailAccount owner, ExternalCredentialStore vault,
        ExternalOAuth oauth, CancellationToken session)
    {
        this.api = api;
        this.owner = owner;
        this.vault = vault;
        this.oauth = oauth;
        this.session = session;
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            await RunAsync(ct => ReloadAsync(null, ct));
            if (!closed && selectedConfig == null) ProviderBox.Focus();
        };
        Closed += (_, _) => { closed = true; operation?.Cancel(); };
    }

    private async Task ReloadAsync(string? selectId, CancellationToken ct)
    {
        var configs = await api.ListExternalMailboxesAsync(ct);
        if (closed) return;
        var entries = configs.Select(config => new Entry(config, ReadCredential(config) != null)).ToArray();
        Accounts.ItemsSource = entries;
        Accounts.SelectedItem = entries.FirstOrDefault(entry => entry.Config.Id == selectId);
        if (Accounts.SelectedItem == null) SetEditor(null);
    }

    private ExternalCredential? ReadCredential(ExternalMailboxConfig config)
    {
        try { return vault.Read(owner, config); }
        catch (Exception error) when (DraftStore.IsStorageError(error) || error is JsonException) { return null; }
    }

    private void SetEditor(Entry? entry)
    {
        selectedConfig = entry?.Config;
        var saved = selectedConfig != null ? ReadCredential(selectedConfig) : null;
        ProviderBox.SelectedValue = selectedConfig?.Provider ?? "qq";
        GmailMethodBox.SelectedValue = (selectedConfig != null && saved?.UsesOAuth(selectedConfig) == true) ||
            (saved == null && HasDefaultAuthorization("gmail")) ? "oauth" : "password";
        CodeInput.Clear();
        SecretInput.Clear();
        ClientInput.Text = saved?.ClientId ?? "";
        AddressInput.Text = selectedConfig?.Email ?? "";
        NameInput.Text = selectedConfig?.Name ?? "";
        ProviderBox.IsEnabled = selectedConfig == null;
        QuickConnect.Visibility = selectedConfig == null ? Visibility.Visible : Visibility.Collapsed;
        AddressInput.IsReadOnly = selectedConfig != null;
        RemoveButton.Visibility = selectedConfig == null ? Visibility.Collapsed : Visibility.Visible;
        TestConnectionButton.Visibility = saved == null ? Visibility.Collapsed : Visibility.Visible;
        AuthorizationStatus.Text = entry == null ? "" : entry.Authorized ? "已在此电脑授权。可在这里重新连接。" : "已保存云端配置。连接后可在此电脑收发邮件。";
        UpdateProvider();
    }

    private void Accounts_SelectionChanged(object sender, SelectionChangedEventArgs e) => SetEditor(Accounts.SelectedItem as Entry);

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Accounts.SelectedItem = null;
        SetEditor(null);
        if (QuickConnect.Children[0] is Button firstProvider) firstProvider.Focus();
    }

    private async void QuickConnect_Click(object sender, RoutedEventArgs e)
    {
        if (operation != null || selectedConfig != null || sender is not Button { Tag: string provider })
            return;
        ProviderBox.SelectedValue = provider;
        bool automatic = HasDefaultAuthorization(provider);
        if (provider == "gmail") GmailMethodBox.SelectedValue = automatic ? "oauth" : "password";
        if (automatic)
        {
            await ConnectAsync();
            return;
        }

        if (ProviderHelpLink.NavigateUri is { } setup && OpenProviderPage(setup))
            Notice.Text = provider == "outlook"
                ? "已打开 Outlook IMAP 设置。返回后可继续配置应用客户端 ID。"
                : "请在官方页面生成授权码或应用专用密码，再返回这里连接。";
    }

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count > 0)
        {
            CodeInput?.Clear();
            SecretInput?.Clear();
            ClientInput?.Clear();
        }
        UpdateProvider();
    }

    private void GmailMethod_Changed(object sender, SelectionChangedEventArgs e)
    {
        CodeInput?.Clear();
        SecretInput?.Clear();
        UpdateProvider();
    }

    private void UpdateProvider()
    {
        if (ConnectButton == null) return;
        string provider = ProviderBox.SelectedValue as string ?? "qq";
        bool google = provider == "gmail";
        bool delegated = UsesBrowserAuthorization;
        GmailMethodPanel.Visibility = google ? Visibility.Visible : Visibility.Collapsed;
        CodePanel.Visibility = delegated ? Visibility.Collapsed : Visibility.Visible;
        bool automatic = delegated && HasDefaultAuthorization(provider);
        OAuthPanel.Visibility = delegated && !automatic ? Visibility.Visible : Visibility.Collapsed;
        AddressLabel.Visibility = AddressInput.Visibility = automatic && selectedConfig == null ? Visibility.Collapsed : Visibility.Visible;
        SaveButton.Visibility = automatic && selectedConfig == null ? Visibility.Collapsed : Visibility.Visible;
        GmailSecretPanel.Visibility = google ? Visibility.Visible : Visibility.Collapsed;
        CodeLabel.Content = google ? "Google 应用专用密码" : "客户端授权码";
        CodeHint.Text = google
            ? "在 Google 帐号开启两步验证后生成 16 位应用专用密码。可以粘贴带空格的分组密码。"
            : "在邮箱服务商的 IMAP/SMTP 设置里生成授权码。";
        ClientLabel.Content = google ? "Google 桌面客户端 ID" : "Microsoft Entra 应用客户端 ID";
        OAuthHint.Text = google ? "使用 Google Cloud 的桌面应用客户端，并允许访问 Gmail 邮件。"
            : "在 Outlook 网页启用 IMAP。Entra 应用需支持个人 Microsoft 账号，桌面重定向地址为 http://localhost。";
        ProviderHelp.Visibility = Visibility.Visible;
        ProviderHelpLink.NavigateUri = provider switch
        {
            "gmail" when delegated => new Uri("https://developers.google.com/identity/protocols/oauth2/native-app"),
            "gmail" => new Uri("https://myaccount.google.com/apppasswords"),
            "outlook" => new Uri("https://outlook.live.com/mail/options/mail/accounts/popImap?prompt=select_account"),
            "qq" => new Uri("https://mail.qq.com/"),
            "netease" => new Uri("https://mail.163.com/"),
            _ => null
        };
        ProviderHelpText.Text = google ? (delegated ? "查看 Google 桌面授权要求" : "打开 Google 应用专用密码")
            : provider == "outlook" ? "打开 Outlook IMAP 设置" : "打开官方邮箱获取授权码";
        ConnectButton.Content = delegated ? (google ? "连接 Gmail" : "连接 Outlook") : "验证并连接";
    }

    private void ProviderHelp_Click(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        OpenProviderPage(e.Uri);
    }

    private bool OpenProviderPage(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Notice.Text = "无法打开默认浏览器。";
            return false;
        }
    }

    private ExternalMailboxConfig ReadForm(string? authorizedAddress = null)
    {
        var provider = ProviderBox.SelectedValue as string ?? "";
        var address = (authorizedAddress ?? AddressInput.Text).Trim().ToLowerInvariant();
        var suffix = address.Split('@').Last();
        if (!MailAddress.TryCreate(address, out var parsed) || parsed.Address != address || (provider switch
        {
            "qq" => suffix is not ("qq.com" or "foxmail.com"),
            "netease" => suffix != "163.com",
            "gmail" => suffix is not ("gmail.com" or "googlemail.com"),
            "outlook" => suffix is not ("outlook.com" or "hotmail.com" or "live.com" or "msn.com"),
            _ => true
        })) throw new MailApiException("请输入与所选邮箱服务相符的完整地址。", 400);
        return new ExternalMailboxConfig(selectedConfig?.Id ?? "", provider, address, NameInput.Text.Trim());
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await RunAsync(async ct =>
    {
        var row = ReadForm();
        var saved = await api.SaveExternalMailboxAsync(row.Provider, row.Email, row.Name, ct);
        await ReloadAsync(saved.Id, ct);
        Notice.Text = "配置已同步到云端。";
    });

    private async void Connect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    private Task ConnectAsync() => RunAsync(async ct =>
    {
        ExternalMailboxConfig row;
        ExternalCredential credential;
        ExternalOAuthGrant? grant = null;
        if (UsesBrowserAuthorization)
        {
            var provider = ProviderBox.SelectedValue as string ?? "";
            bool automatic = HasDefaultAuthorization(provider);
            var id = automatic ? DefaultClientId(provider) : ClientInput.Text.Trim();
            var secret = automatic && provider == "gmail" ? DefaultGoogleSecret : SecretInput.Password.Trim();
            if (provider == "gmail" && secret.Length == 0 && selectedConfig != null)
                secret = ReadCredential(selectedConfig)?.ClientSecret ?? "";
            if (provider == "gmail" && (id.Length == 0 || secret.Length == 0))
                throw new MailApiException("请填写 Google 桌面应用的客户端 ID 和密钥。也可以选择应用专用密码。", 400);
            if (provider == "outlook" && !Guid.TryParse(id, out _))
                throw new MailApiException("请输入支持个人 Microsoft 账号的 Entra 应用客户端 ID。", 400);
            Notice.Text = "请在浏览器中完成授权。";
            var emailHint = automatic && selectedConfig == null ? "" : AddressInput.Text.Trim();
            if (emailHint.Length != 0) ReadForm();
            grant = await oauth.AuthorizeAsync(provider, emailHint, id, secret, ct);
            if (emailHint.Length == 0 && grant.MailboxAddress == null)
                throw new MailApiException("未能从授权结果识别邮箱地址，请换用个人邮箱账号重试。", 422);
            row = ReadForm(emailHint.Length == 0 ? grant.MailboxAddress : emailHint);
            if (grant.MailboxAddress is { } grantedAddress &&
                !string.Equals(grantedAddress, row.Email, StringComparison.OrdinalIgnoreCase))
                throw new MailApiException("浏览器授权的邮箱与要连接的邮箱不同。请选择正确账号。", 422);
            credential = new ExternalCredential(null, id, string.IsNullOrEmpty(secret) ? null : secret, grant.RefreshToken);
        }
        else
        {
            row = ReadForm();
            var code = ExternalCredential.ReadAppPassword(row.Provider, CodeInput.Password);
            credential = new ExternalCredential(code, null, null, null);
        }

        Notice.Text = "正在检查收信和发信连接。";
        var authorizer = new ExternalAuthorization(oauth, row, credential, initialGrant: grant);
        var mailbox = new ExternalMailbox(row, authorizer);
        var check = await mailbox.VerifyAsync(ct);
        if (check.IncomingError != null)
        {
            Notice.Text = check.Details;
            return;
        }
        var saved = await api.SaveExternalMailboxAsync(row.Provider, row.Email, row.Name, ct);
        try { vault.Save(owner, saved, credential); }
        catch (Exception error) when (DraftStore.IsStorageError(error))
        { throw new MailApiException("云端配置已保存。此电脑保存授权失败，请检查磁盘权限后重试。", 500); }
        reconnected.Add(saved.Id);
        await ReloadAsync(saved.Id, ct);
        Notice.Text = check.Connected ? "收发信已连接，可在主窗口切换到这个邮箱。"
            : "已连接收信，可在主窗口查看邮件。\n发信：" + check.OutgoingError;
    });

    private async void TestConnection_Click(object sender, RoutedEventArgs e) => await RunAsync(async ct =>
    {
        if (selectedConfig is not { } row || ReadCredential(row) is not { } saved)
            throw new MailApiException("此电脑还没有保存该邮箱的授权。", 428);

        Notice.Text = "正在分别检查收信和发信连接。";
        var authorization = new ExternalAuthorization(oauth, row, saved, updated =>
        {
            vault.Save(owner, row, updated);
            reconnected.Add(row.Id);
        });
        Notice.Text = (await new ExternalMailbox(row, authorization).VerifyAsync(ct)).Details;
    });

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var row = selectedConfig;
        if (row == null || MessageBox.Show(this, $"从 Neutbo Mail 移除 {row.Email} 的账号配置？", "移除账号",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync(async ct =>
        {
            await api.RemoveExternalMailboxAsync(row.Id, ct);
            bool cleared = true;
            try { vault.Delete(owner, row); }
            catch (Exception error) when (DraftStore.IsStorageError(error)) { cleared = false; }
            await ReloadAsync(null, ct);
            Notice.Text = cleared ? "账号配置已移除。" : "云端配置已移除。本机凭证暂未清除。";
        });
    }

    private void CancelOperation_Click(object sender, RoutedEventArgs e) => operation?.Cancel();

    private async Task RunAsync(Func<CancellationToken,Task> action)
    {
        if (operation != null) return;
        using var running = CancellationTokenSource.CreateLinkedTokenSource(session);
        operation = running;
        Editor.IsEnabled = Accounts.IsEnabled = NewButton.IsEnabled = false;
        CancelOperation.Visibility = Visibility.Visible;
        Notice.Text = "正在处理…";
        try { await action(running.Token); }
        catch (Exception error) when (ExternalMailErrors.IsExpected(error))
        {
            if (!closed) Notice.Text = running.IsCancellationRequested ? "已取消。" : ExternalMailErrors.Describe(error);
        }
        finally
        {
            operation = null;
            if (!closed)
            {
                Editor.IsEnabled = Accounts.IsEnabled = NewButton.IsEnabled = true;
                CancelOperation.Visibility = Visibility.Collapsed;
            }
        }
    }
}
