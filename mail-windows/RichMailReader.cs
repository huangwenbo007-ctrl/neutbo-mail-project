using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NeutboMail;

internal sealed class RichMailReader : IDisposable
{
    private readonly Grid content;
    private readonly TextBox plainBody;
    private readonly Panel actions;
    private readonly Button pictures = new() { Content = "加载外部图片" };
    private readonly Button retry = new() { Content = "重试图文", ToolTip = "暂时无法显示图文，点击重试" };
    private readonly string profileFolder;
    private readonly WebView2 view = new() { Visibility = Visibility.Collapsed };
    private MailMessage? current;
    private Task? initialization;
    private readonly HashSet<string> inlineImages = new(StringComparer.Ordinal);
    private bool allowImages;
    private bool preferImages;
    private bool disposed;
    private bool loadingDocument;
    private long selectionVersion;
    private ulong? documentNavigationId;

    internal RichMailReader(Grid content, TextBox plainBody, Panel actions, string? profileFolder = null)
    {
        this.content = content;
        this.plainBody = plainBody;
        this.actions = actions;
        this.profileFolder = profileFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            MailApi.LocalStorageFolder, "mail-renderer");
        pictures.Style = (Style)content.FindResource("CommandButton");
        retry.Style = pictures.Style;
        retry.HorizontalAlignment = HorizontalAlignment.Left;
        retry.Click += (_, _) => ShowOriginal();
        pictures.HorizontalAlignment = HorizontalAlignment.Left;
        pictures.Margin = new Thickness(4, 0, 0, 0);
        pictures.ToolTip = "邮件中的外部图片可能向发件人报告打开状态";
        pictures.Click += (_, _) =>
        {
            if (current == null || view.CoreWebView2 == null) return;
            preferImages = allowImages = !allowImages;
            Render(current);
        };
        content.Children.Add(view);
    }

    internal void Show(MailMessage? message)
    {
        current = message;
        preferImages = true;
        ShowOriginal();
    }

    internal void ShowTextOnly() => Present(formatted: false);
    internal void ShowOriginal() => Present(formatted: true);

    private async void Present(bool formatted)
    {
        var message = current;
        var version = ++selectionVersion;
        loadingDocument = false;
        documentNavigationId = null;
        allowImages = false;
        inlineImages.Clear();
        if (disposed) return;
        view.Visibility = Visibility.Collapsed;
        plainBody.Visibility = Visibility.Visible;
        MessageLinks.Show(actions, message);
        try
        {
            view.CoreWebView2?.Stop();
            if (!formatted || string.IsNullOrWhiteSpace(message?.Content) || message.Content.Length > 1_500_000) return;
            initialization ??= InitializeAsync();
            await initialization;
            if (disposed || version != selectionVersion) return;
            allowImages = preferImages;
            Render(message);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException
            or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or WebView2RuntimeNotFoundException)
        {
            if (initialization is { IsFaulted: true } or { IsCanceled: true }) initialization = null;
            if (!disposed && version == selectionVersion && formatted && message != null) ShowFallback(message);
        }
    }

    private void ShowFallback(MailMessage message)
    {
        loadingDocument = false;
        allowImages = false;
        plainBody.Visibility = Visibility.Visible;
        view.Visibility = Visibility.Collapsed;
        MessageLinks.Show(actions, message, retry);
    }

    private async Task InitializeAsync()
    {
        Directory.CreateDirectory(profileFolder);
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profileFolder);
        if (disposed) return;
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await view.EnsureCoreWebView2Async(environment, options);
        if (disposed) return;

        var core = view.CoreWebView2;
        core.Settings.IsScriptEnabled = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) =>
        {
            if (args.ResourceContext == CoreWebView2WebResourceContext.Image)
            {
                if (inlineImages.Contains(args.Request.Uri)) return;
                if (allowImages && Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var uri) &&
                    uri.Scheme == Uri.UriSchemeHttps && uri.HostNameType == UriHostNameType.Dns &&
                    !uri.IsLoopback && uri.Host.Contains('.') && uri.UserInfo.Length == 0 &&
                    uri.GetLeftPart(UriPartial.Authority) != MailApi.ReaderOrigin) return;
            }
            args.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", "Cache-Control: no-store");
        };
        core.NavigationStarting += (_, args) =>
        {
            if (loadingDocument && !args.IsUserInitiated && !args.IsRedirected &&
                (args.Uri == "about:blank" || args.Uri.StartsWith("data:text/html", StringComparison.Ordinal)))
            {
                loadingDocument = false;
                documentNavigationId = args.NavigationId;
                return;
            }
            args.Cancel = true;
            if (args.IsUserInitiated) OpenLink(args.Uri);
        };
        core.NavigationCompleted += (_, args) =>
        {
            if (disposed || args.NavigationId != documentNavigationId || current is not { } message) return;
            documentNavigationId = null;
            if (!args.IsSuccess)
            {
                ShowFallback(message);
                return;
            }

            MessageLinks.Show(actions, message, pictures);
            plainBody.Visibility = Visibility.Collapsed;
            view.Visibility = Visibility.Visible;
        };
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (args.IsUserInitiated) OpenLink(args.Uri);
        };
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
    }

    private void Render(MailMessage message)
    {
        pictures.Content = allowImages ? "隐藏外部图片" : "加载外部图片";
        inlineImages.Clear();
        var html = MailText.PrepareReaderImages(message, MailApi.ReaderOrigin, inlineImages);
        var inlineSource = inlineImages.Count == 0 ? null : MailApi.ReaderOrigin + "/attachments/";
        view.Visibility = Visibility.Collapsed;
        plainBody.Visibility = Visibility.Visible;
        documentNavigationId = null;
        loadingDocument = true;
        try
        {
            view.NavigateToString(BuildDocument(html, allowImages, inlineSource));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            ShowFallback(message);
        }
    }

    internal static string BuildDocument(string html, bool images, string? inlineSource = null)
    {
        var imageSources = images ? "data: https:" : "data:";
        if (!images && inlineSource != null) imageSources += " " + inlineSource;
        return "<!doctype html><meta charset='utf-8'>" +
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src {imageSources}; " +
            "style-src 'unsafe-inline'; script-src 'none'; base-uri 'none'; form-action 'none'; frame-src 'none'\">" +
            "<meta name='referrer' content='no-referrer'>" +
            "<style>body{margin:12px;font:15px 'Segoe UI',sans-serif;color:#182339}img{max-width:100%;height:auto}</style>" + html;
    }

    private void OpenLink(string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var address) ||
            address.Scheme is not ("https" or "http") || address.UserInfo.Length != 0) return;
        if (!MailText.GetLinks(current?.Content).Any(link => link.Address == address)) return;
        try { LoopbackAuthorization.OpenBrowser(address); }
        catch (MailApiException error)
        {
            MessageBox.Show(Window.GetWindow(content), error.Message, "Neutbo Mail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void Dispose()
    {
        disposed = true;
        current = null;
        view.Dispose();
    }
}
