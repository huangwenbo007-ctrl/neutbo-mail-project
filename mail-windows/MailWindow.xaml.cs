using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Net.Mail;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace NeutboMail;

public partial class MailWindow : Window
{
    private readonly MailApi api;
    private readonly DraftStore draftStore;
    private readonly ExternalCredentialStore credentials = new();
    private readonly ExternalOAuth externalOAuth = new();
    private readonly Func<ExternalMailboxConfig, ExternalAuthorization, IExternalMailbox> openExternalMailbox;
    private readonly ObservableCollection<MailMessage> messages = [];
    private CancellationTokenSource session = new();
    private CancellationTokenSource? googleSignIn;
    private CancellationTokenSource? listLoad;
    private CancellationTokenSource? messageLoad;
    private MailAccount? account;
    private ExternalMailboxConfig? externalConfig;
    private IExternalMailbox? external;
    private Dictionary<string, LinkedMailbox> linkedMailboxes = new(StringComparer.Ordinal);
    private UnifiedInbox? unifiedInbox;
    private readonly RichMailReader richReader;
    private readonly MailTranslationView translationView;
    private MailMessage? openedMessage;
    private bool settingMailboxPicker;
    private int mailboxRequest;
    private readonly record struct MailboxChoice(string Label, ExternalMailboxConfig? Config);
    private sealed record LinkedMailbox(ExternalMailboxConfig Config, MailboxSource Source);
    private MailAccount? ActiveAccount => account is { } owner && externalConfig is { } config
        ? new MailAccount(owner.AccountId, config.Email, config.Name, 0) : account;
    private MailFolder folder;
    private string search = "";
    private MailSearchField searchField;
    private int listRequest;
    private bool hasMore;
    private bool downloading;
    private bool updatingStar;
    private bool closed;

    public MailWindow() : this(new MailApi()) { }

    public MailWindow(MailApi api, DraftStore? draftStore = null)
        : this(api, draftStore, new MailboxLayoutStore()) { }

    internal MailWindow(MailApi api, DraftStore? draftStore, MailboxLayoutStore layoutStore)
        : this(api, draftStore, layoutStore, (config, authorize) => new ExternalMailbox(config, authorize)) { }

    internal MailWindow(MailApi api, DraftStore? draftStore, MailboxLayoutStore layoutStore,
        Func<ExternalMailboxConfig, ExternalAuthorization, IExternalMailbox> openExternalMailbox)
    {
        this.api = api;
        this.draftStore = draftStore ?? new DraftStore();
        this.layoutStore = layoutStore;
        this.openExternalMailbox = openExternalMailbox;
        layout = layoutStore.Load();
        InitializeComponent();
        richReader = new RichMailReader(MessageRenderHost, MessageBody, MessageLinkPanel);
        translationView = new MailTranslationView(TranslateButton, MessageBody, richReader, value => MailboxStatus.Text = value);
        Closed += (_, _) => { translationView.SetMessage(null); richReader.Dispose(); };
        if (MailApi.IsPreview)
        {
            Title = "Neutbo Mail 测试版";
            LoginEdition.Text = "Windows 邮箱测试版";
        }
        Messages.ItemsSource = messages;
        ApplyLayout();
        UpdateStarButton();
        Closing += MainWindow_Closing;
        Loaded += (_, _) => LoginHeading.Focus();
        Closed += (_, _) =>
        {
            closed = true;
            session.Cancel();
            session.Dispose();
            api.Dispose();
        };
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        if (!LoginButton.IsEnabled) return;
        var email = EmailInput.Text.Trim();
        if (email.Length > 0 && !email.Contains('@')) email += "@neutbo.com";
        var password = PasswordInput.Password;
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || password.Length == 0)
        {
            SetLoginStatus("请输入有效的邮箱地址和密码。");
            return;
        }
        await CompleteSignInAsync(ct => api.SignInAsync(email, password, ct), session.Token);
    }

    private async void GoogleSignIn_Click(object sender, RoutedEventArgs e)
    {
        if (googleSignIn != null)
        {
            googleSignIn.Cancel();
            return;
        }
        if (!LoginButton.IsEnabled) return;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        googleSignIn = attempt;
        try { await CompleteSignInAsync(ct => api.SignInWithGoogleAsync(ct), attempt.Token, google: true); }
        finally { googleSignIn = null; }
    }

    private async Task CompleteSignInAsync(Func<CancellationToken, Task<MailAccount>> authenticate,
        CancellationToken cancellationToken, bool google = false)
    {
        LoginButton.IsEnabled = false;
        GoogleSignInButton.IsEnabled = google;
        if (google) GoogleSignInButton.Content = "取消 Google 登录";
        else LoginButton.Content = "登录中…";
        SetLoginStatus(google ? "请在浏览器中完成 Google 登录，然后返回这里。" : "", error: false);
        try
        {
            account = await authenticate(cancellationToken);
            if (closed) return;
            EmailInput.Text = account.Email;
            PasswordInput.Clear();
            SetActiveMailbox(null);
            LoginView.Visibility = Visibility.Collapsed;
            MailboxView.Visibility = Visibility.Visible;
            await LoadMessagesAsync(append: false);
            if (!closed && account != null) await RefreshMailboxPickerAsync(account, initial: true);
        }
        catch (OperationCanceledException) when (google && cancellationToken.IsCancellationRequested)
        {
            if (!closed) SetLoginStatus("已取消 Google 登录。", error: false);
        }
        catch (Exception error) when (IsRequestError(error))
        {
            if (!closed) SetLoginStatus(Describe(error));
        }
        finally
        {
            if (!closed)
            {
                LoginButton.IsEnabled = true;
                LoginButton.Content = "登录";
                GoogleSignInButton.IsEnabled = true;
                GoogleSignInButton.Content = "使用 Google 登录";
            }
        }
    }

    private void SetLoginStatus(string message, bool error = true)
    {
        LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "Error" : "Muted");
        LoginStatus.Text = message;
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (signingOut || !CloseWorkWindows()) return;
        signingOut = true;
        SignOutButton.IsEnabled = false;
        try { await api.SignOutAsync(session.Token); }
        catch (Exception error) when (IsRequestError(error)) { }
        finally
        {
            signingOut = false;
            if (!closed)
            {
                ShowLogin("");
                SignOutButton.IsEnabled = true;
            }
        }
    }

    private void ShowLogin(string message)
    {
        account = null;
        externalConfig = null;
        external = null;
        linkedMailboxes.Clear();
        unifiedInbox = null;
        ShowInboxRetry(null);
        MailboxPicker.ItemsSource = null;
        StarTab.Visibility = Visibility.Visible;
        AllInboxesTab.Visibility = Visibility.Collapsed;
        listRequest++;
        session.Cancel();
        EndWorkSession();
        session.Dispose();
        session = new CancellationTokenSource();
        api.ClearSession();
        messages.Clear();
        Messages.ItemsSource = messages;
        search = "";
        hasMore = false;
        unreadOnly = false;
        AllFilter.IsChecked = true;
        SearchInput.Clear();
        InboxTab.IsChecked = true;
        folder = MailFolder.Inbox;
        MailboxView.Visibility = Visibility.Collapsed;
        LoginView.Visibility = Visibility.Visible;
        SetLoginStatus(message);
        PasswordInput.Clear();
        LoginHeading.Focus();
    }

    private async Task RefreshMailboxPickerAsync(MailAccount owner, bool initial = false, IReadOnlySet<string>? reconnected = null)
    {
        int request = ++mailboxRequest;
        if (initial) SetMailboxChoices(owner, []);
        try
        {
            var configs = await api.ListExternalMailboxesAsync(session.Token);
            if (closed || request != mailboxRequest || !ReferenceEquals(account, owner)) return;
            var previous = linkedMailboxes;
            var next = new Dictionary<string, LinkedMailbox>(StringComparer.Ordinal);
            foreach (var config in configs)
            {
                if (previous.TryGetValue(config.Id, out var existing) && existing.Config == config &&
                    reconnected?.Contains(config.Id) != true)
                {
                    next[config.Id] = existing;
                }
                else if (TryConnectMailbox(owner, config) is { } connected)
                {
                    next[config.Id] = connected;
                }
            }

            linkedMailboxes = next;
            foreach (var pair in previous)
            {
                if (!next.ContainsKey(pair.Key) || reconnected?.Contains(pair.Key) == true)
                    SuspendMailboxWindows(pair.Value.Config.Email);
            }
            AllInboxesTab.Visibility = next.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            bool activeChanged = false;
            bool activeRemoved = false;
            if (externalConfig is { } selected)
            {
                next.TryGetValue(selected.Id, out var current);
                activeRemoved = current == null;
                activeChanged = !ReferenceEquals(previous.GetValueOrDefault(selected.Id), current);
                if (activeRemoved || activeChanged) SetActiveMailbox(current);
            }
            SetMailboxChoices(owner, configs);
            if (folder == MailFolder.AllInboxes)
            {
                if (next.Count == 0) await LoadFolderAsync(MailFolder.Inbox);
                else if (previous.Count != next.Count || next.Any(pair => !ReferenceEquals(previous.GetValueOrDefault(pair.Key), pair.Value)))
                    await LoadMessagesAsync(append: false);
            }
            else if (activeRemoved) await LoadFolderAsync(MailFolder.Inbox);
            else if (activeChanged) await LoadMessagesAsync(append: false);
        }
        catch (Exception error) when (IsRequestError(error))
        {
            if (closed || request != mailboxRequest || !ReferenceEquals(account, owner)) return;
            if (error is MailApiException { Code: 401 }) ShowRequestError(error);
            else if (!initial)
                MailboxStatus.Text = "暂时无法刷新云端邮箱配置。";
        }
    }

    private void SetMailboxChoices(MailAccount owner, ExternalMailboxConfig[] configs)
    {
        var choices = new List<MailboxChoice> { new(owner.Email, null) };
        choices.AddRange(configs.Select(config => new MailboxChoice(config.Label, config)));
        settingMailboxPicker = true;
        try
        {
            MailboxPicker.ItemsSource = choices;
            MailboxPicker.SelectedIndex = Math.Max(0, choices.FindIndex(choice => choice.Config?.Id == externalConfig?.Id));
        }
        finally { settingMailboxPicker = false; }
    }

    private async void AddExternalMailbox_Click(object sender, RoutedEventArgs e)
    {
        if (account is not { } owner) return;
        var manager = new ExternalAccountsWindow(api, owner, credentials, externalOAuth, session.Token) { Owner = this };
        manager.ShowDialog();
        if (!closed && ReferenceEquals(account, owner)) await RefreshMailboxPickerAsync(owner, reconnected: manager.Reconnected);
    }

    private async void Mailbox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (settingMailboxPicker || account == null || MailboxPicker.SelectedItem is not MailboxChoice choice) return;
        await SwitchMailboxAsync(choice.Config);
    }

    private LinkedMailbox? TryConnectMailbox(MailAccount owner, ExternalMailboxConfig config)
    {
        ExternalCredential? saved;
        try { saved = credentials.Read(owner, config); }
        catch (Exception error) when (DraftStore.IsStorageError(error) || error is JsonException) { return null; }
        if (saved == null) return null;
        var authorization = new ExternalAuthorization(externalOAuth, config, saved,
            updated => credentials.Save(owner, config, updated));
        var profile = new MailAccount(owner.AccountId, config.Email, config.Name, 0);
        return new(config, new MailboxSource(profile, openExternalMailbox(config, authorization)));
    }

    private async Task SwitchMailboxAsync(ExternalMailboxConfig? config)
    {
        if (account is not { } owner) return;
        LinkedMailbox? selected = null;
        if (config != null && !linkedMailboxes.TryGetValue(config.Id, out selected))
        {
            SetMailboxChoices(owner, MailboxPicker.Items.Cast<MailboxChoice>().Select(choice => choice.Config).OfType<ExternalMailboxConfig>().ToArray());
            MailboxStatus.Text = "请打开「添加外部邮箱」，选择该账号并完成授权。";
            return;
        }
        SetActiveMailbox(selected);
        messageLoad?.Cancel();
        Messages.SelectedItem = null;
        await LoadFolderAsync(MailFolder.Inbox);
    }

    private void SetActiveMailbox(LinkedMailbox? selected)
    {
        external = selected?.Source.Connection;
        externalConfig = selected?.Config;
        StarTabLabel.Text = external == null ? "星标邮件" : "收件箱星标";
        AutomationProperties.SetName(StarTab, StarTabLabel.Text);
        var display = ActiveAccount!;
        MailboxName.Text = string.IsNullOrWhiteSpace(display.Name) ? display.Email : display.Name;
        MailboxAddress.Text = display.Email;
    }

    private async void Folder_Changed(object sender, RoutedEventArgs e)
    {
        if (account == null || settingMailboxPicker) return;
        await LoadFolderAsync(sender switch
        {
            RadioButton tab when tab == SentTab => MailFolder.Sent,
            RadioButton tab when tab == DraftTab => MailFolder.Drafts,
            RadioButton tab when tab == StarTab => MailFolder.Starred,
            RadioButton tab when tab == AllInboxesTab => MailFolder.AllInboxes,
            _ => MailFolder.Inbox
        });
    }

    private async Task LoadFolderAsync(MailFolder selected)
    {
        folder = selected;
        if (selected == MailFolder.Inbox && InboxTab.IsChecked != true)
        {
            settingMailboxPicker = true;
            try { InboxTab.IsChecked = true; }
            finally { settingMailboxPicker = false; }
        }
        SearchInput.Clear();
        search = "";
        await LoadMessagesAsync(append: false);
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void SearchInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || e.IsRepeat) return;
        e.Handled = true;
        if (e.Key == Key.Escape) await ClearSearchAsync();
        else await SearchAsync();
    }

    private void SearchInput_TextChanged(object sender, TextChangedEventArgs e) => UpdateClearSearch();

    private void UpdateClearSearch() => ClearSearchButton.Visibility =
        search.Length == 0 && SearchInput.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private async Task SearchAsync()
    {
        search = SearchInput.Text.Trim();
        searchField = SearchFieldBox.SelectedIndex < 0 ? MailSearchField.Subject : (MailSearchField)SearchFieldBox.SelectedIndex;
        await LoadMessagesAsync(append: false);
    }

    private async void ClearSearch_Click(object sender, RoutedEventArgs e) => await ClearSearchAsync();

    private async Task ClearSearchAsync()
    {
        bool reload = search.Length != 0;
        search = "";
        SearchInput.Clear();
        UpdateClearSearch();
        SearchInput.Focus();
        if (reload) await LoadMessagesAsync(append: false);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadMessagesAsync(append: false);
    private async void LoadMore_Click(object sender, RoutedEventArgs e) => await LoadMessagesAsync(append: true);
    private async void RetryInbox_Click(object sender, RoutedEventArgs e) => await LoadMessagesAsync(append: false, retryFailed: true);

    private async Task LoadMessagesAsync(bool append, bool retryFailed = false)
    {
        var selectedAccount = ActiveAccount;
        var selectedExternal = external;
        bool allInboxes = folder == MailFolder.AllInboxes;
        if (selectedAccount == null || (append && (!MoreButton.IsEnabled || messages.Count == 0))) return;
        if (retryFailed && (!allInboxes || unifiedInbox == null || listLoad != null)) return;
        bool keepLoaded = append || retryFailed;
        listLoad?.Cancel();
        int request = ++listRequest;
        SyncUnreadFilter();
        bool onlyUnread = unreadOnly;
        MailboxStatus.ToolTip = null;
        var query = new MailboxQuery(folder, search, searchField, onlyUnread);
        UpdateClearSearch();
        SearchFieldBox.Visibility = folder == MailFolder.Drafts ? Visibility.Collapsed : Visibility.Visible;
        SearchHint.Text = query.Hint(selectedExternal != null);
        SearchInput.ToolTip = SearchHint.Text + "（Ctrl+F，Esc 清除）";
        AutomationProperties.SetName(SearchInput, SearchHint.Text);
        OpenMessageButton.Content = folder == MailFolder.Drafts ? "继续编辑" : "新窗口打开";
        if (!keepLoaded)
        {
            ShowInboxRetry(null);
            unifiedInbox = allInboxes
                ? new UnifiedInbox(api, linkedMailboxes.Values.Select(linked => linked.Source)
                    .Prepend(new MailboxSource(account!)), query)
                : null;
        }
        var combined = unifiedInbox;
        if (folder == MailFolder.Drafts)
        {
            await LoadDraftsAsync(selectedAccount, query.Text, request);
            return;
        }
        using var loading = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        listLoad = loading;
        Messages.SelectionMode = SelectionMode.Extended;
        Messages.ItemsSource = messages;
        var previous = append ? messages[^1] : null;
        MoreButton.IsEnabled = false;
        RetryInboxButton.IsEnabled = false;
        if (!keepLoaded)
        {
            messages.Clear();
            hasMore = false;
            TotalLabel.Text = "";
            EmptyList.Visibility = Visibility.Collapsed;
        }
        bool isSearch = search.Length > 0;
        FolderTitle.Text = isSearch ? "搜索结果" : folder switch
        {
            MailFolder.Sent => "已发送", MailFolder.Starred => StarTabLabel.Text, MailFolder.AllInboxes => "所有收件箱", _ => "收件箱"
        };
        MailboxStatus.Text = retryFailed ? "正在重试暂不可用的邮箱…" : onlyUnread ? "正在查找未读邮件…" : "正在读取邮件…";
        try
        {
            var grouped = combined == null ? null : retryFailed
                ? await combined.RetryFailedAsync(loading.Token)
                : await combined.ReadPageAsync(loading.Token);
            var page = grouped?.Mail ?? await query.ReadAsync(api, new MailboxSource(selectedAccount, selectedExternal),
                previous, loading.Token);
            if (closed || listRequest != request) return;
            foreach (var message in page.List)
            {
                if (allInboxes) InsertUnifiedMessage(message);
                else messages.Add(message);
            }
            hasMore = page.HasMore ?? (page.Total is int total
                ? page.List.Length > 0 && messages.Count < total
                : page.List.Length == MailApi.PageSize);
            TotalLabel.Text = page.Total is int count ? $"{count} 封" : $"已加载 {messages.Count} 封";
            bool partial = grouped?.Errors.Length > 0;
            EmptyList.Text = partial ? "暂未读取到邮件，可刷新重试" :
                isSearch ? "没有匹配的邮件" : onlyUnread ? "没有未读邮件" :
                folder == MailFolder.Starred ? "还没有星标邮件" : "当前没有邮件";
            EmptyList.Visibility = messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            MailboxStatus.Text = isSearch ? $"已搜索「{search}」" : "邮件已加载";
            ShowInboxRetry(grouped?.Errors);
        }
        catch (Exception error) when (ExternalMailErrors.IsExpected(error))
        {
            if (!closed && listRequest == request)
            {
                if (combined != null || selectedExternal == null) ShowRequestError(error);
                else
                {
                    if (error is MailApiException { Code: 409 }) hasMore = false;
                    MailboxStatus.Text = ExternalMailErrors.Describe(error);
                }
            }
        }
        finally
        {
            if (ReferenceEquals(listLoad, loading)) listLoad = null;
            if (!closed && listRequest == request)
            {
                MoreButton.Visibility = hasMore ? Visibility.Visible : Visibility.Collapsed;
                MoreButton.IsEnabled = true;
                RetryInboxButton.IsEnabled = true;
            }
        }
    }

    private void InsertUnifiedMessage(MailMessage message)
    {
        var timestamp = message.TimestampUtc;
        int first = 0, last = messages.Count;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (messages[middle].TimestampUtc >= timestamp) first = middle + 1;
            else last = middle;
        }
        messages.Insert(first, message);
    }

    private void ShowInboxRetry(MailboxLoadError[]? issues)
    {
        if (issues is not { Length: > 0 })
        {
            RetryInboxButton.Visibility = Visibility.Collapsed;
            RetryInboxButton.ToolTip = null;
            AutomationProperties.SetHelpText(RetryInboxButton, "");
            return;
        }
        RetryInboxButton.Content = $"{issues.Length} 个邮箱暂不可用 · 重试";
        string details = string.Join(Environment.NewLine, issues.Select(issue => $"{issue.Address}  {issue.Reason}"));
        RetryInboxButton.ToolTip = details;
        AutomationProperties.SetHelpText(RetryInboxButton, details);
        RetryInboxButton.Visibility = Visibility.Visible;
    }

    private async Task LoadDraftsAsync(MailAccount selectedAccount, string keyword, int request)
    {
        using var loading = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        listLoad = loading;
        var selectedId = (SingleSelection as MailDraft)?.Id;
        FolderTitle.Text = "草稿箱";
        hasMore = false;
        MoreButton.Visibility = Visibility.Collapsed;
        Messages.ItemsSource = null;
        Messages.SelectionMode = SelectionMode.Single;
        TotalLabel.Text = "";
        EmptyList.Visibility = Visibility.Collapsed;
        MailboxStatus.Text = "正在读取本机草稿…";
        try
        {
            int unreadable = 0;
            var list = await Task.Run(() => draftStore.Search(selectedAccount, keyword, () => unreadable++, loading.Token),
                loading.Token);
            if (closed || loading.IsCancellationRequested || listRequest != request) return;
            Messages.ItemsSource = list;
            if (selectedId != null) Messages.SelectedItem = list.FirstOrDefault(draft => draft.Id == selectedId);
            TotalLabel.Text = $"{list.Count} 封";
            EmptyList.Text = keyword.Length == 0 ? "当前没有草稿" : "没有匹配的草稿";
            EmptyList.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            MailboxStatus.Text = unreadable > 0 ? $"有 {unreadable} 封草稿无法读取。" : "草稿保存在此电脑";
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
        catch (Exception error) when (DraftStore.IsStorageError(error))
        {
            if (!closed && listRequest == request) MailboxStatus.Text = "无法读取此电脑上的草稿。";
        }
        finally
        {
            if (ReferenceEquals(listLoad, loading)) listLoad = null;
        }
    }

    private async void Messages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        messageLoad?.Cancel();
        openedMessage = null;
        translationView?.SetMessage(null);
        var message = SingleSelection as MailMessage;
        UpdateStarButton();
        var draft = SingleSelection as MailDraft;
        bool multi = Messages.SelectedItems.Count > 1;
        bool hasSelection = message != null || draft != null;
        Reader.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        NoSelection.Visibility = hasSelection || multi ? Visibility.Collapsed : Visibility.Visible;
        BatchSelection.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
        BatchSelectionText.Text = multi ? $"已选择 {Messages.SelectedItems.Count} 封邮件" : "";
        richReader.Show(null);
        DraftActions.Visibility = draft == null ? Visibility.Collapsed : Visibility.Visible;
        DraftAttachments.Text = draft is { Files.Length: > 0 }
            ? $"附件（{draft.Files.Length}）  " + string.Join("、", draft.Files.Select(file => file.Filename)) : "";
        DraftAttachments.Visibility = DraftAttachments.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReaderMessageActions.Visibility = Visibility.Collapsed;
        if (draft != null)
        {
            Subject.Text = draft.SubjectLine;
            Correspondent.Text = draft.To.Length == 0 ? "尚未填写收件人" : "收件人 " + draft.To;
            MessageDate.Text = draft.DateLabel;
            SetReadingMailbox(null);
            MessageBody.Text = draft.Body;
            MessageBody.ScrollToHome();
            Attachments.ItemsSource = null;
            AttachmentArea.Visibility = Visibility.Collapsed;
            return;
        }
        if (message == null)
        {
            MessageBody.Clear();
            Attachments.ItemsSource = null;
            return;
        }

        var selectedExternal = ConnectionFor(message);
        bool markOnPreview = !unreadOnly && !choosingMailRows &&
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0;
        if (selectedExternal != null || message.IsSummary)
        {
            using var read = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
            read.CancelAfter(TimeSpan.FromSeconds(35));
            messageLoad = read;
            var summary = message;
            Subject.Text = summary.SubjectLine;
            Correspondent.Text = summary.AddressLine;
            MessageDate.Text = summary.DateLabel;
            SetReadingMailbox(summary);
            MessageBody.Text = "正在读取正文…";
            AttachmentArea.Visibility = Visibility.Collapsed;
            Attachments.ItemsSource = null;
            try
            {
                message = selectedExternal != null
                    ? await selectedExternal.ReadAsync(summary, read.Token)
                    : await api.ReadSummaryAsync(CaptureSource(summary)!.Account, summary, read.Token);
                if (closed || !ReferenceEquals(messageLoad, read) || !ReferenceEquals(SingleSelection, summary)) return;
                message.Source = summary.Source;
                openedMessage = message;
                DisplayMessage(message);
                if (markOnPreview && summary.IsUnread)
                {
                    if (selectedExternal != null) await selectedExternal.MarkReadAsync(summary, read.Token);
                    else await api.MarkReadAsync(summary.EmailId, read.Token);
                    summary.Unread = message.Unread = 1;
                    UpdateTriageCommands();
                }
            }
            catch (Exception error) when (ExternalMailErrors.IsExpected(error))
            {
                if (!closed && ReferenceEquals(messageLoad, read) && ReferenceEquals(SingleSelection, summary))
                {
                    if (selectedExternal == null && error is MailApiException { Code: 401 }) ShowRequestError(error);
                    else if (openedMessage == null) MessageBody.Text = ExternalMailErrors.Describe(error);
                    else MailboxStatus.Text = ExternalMailErrors.Describe(error);
                }
            }
            finally
            {
                if (ReferenceEquals(messageLoad, read)) messageLoad = null;
            }
            return;
        }
        openedMessage = message;
        DisplayMessage(message);
        if (!markOnPreview || !message.IsUnread) return;
        var previousAccount = account;
        try
        {
            await api.MarkReadAsync(message.EmailId, session.Token);
            message.Unread = 1;
            if (!closed) UpdateTriageCommands();
        }
        catch (Exception error) when (IsRequestError(error))
        {
            if (!closed && ReferenceEquals(account, previousAccount) &&
                (error is MailApiException { Code: 401 } || ReferenceEquals(SingleSelection, message)))
                ShowRequestError(error);
        }
    }

    private void DisplayMessage(MailMessage message)
    {
        ReaderMessageActions.Visibility = Visibility.Visible;
        CopySenderButton.Visibility = message.Type == 0 && !string.IsNullOrWhiteSpace(message.SendEmail)
            ? Visibility.Visible : Visibility.Collapsed;
        Subject.Text = message.SubjectLine;
        Correspondent.Text = message.AddressLine;
        MessageDate.Text = search.Length > 0 || folder == MailFolder.Starred
            ? $"{message.DateLabel}  ·  {message.FolderLabel}" : message.DateLabel;
        SetReadingMailbox(message);
        richReader.Show(message);
        translationView.SetMessage(message);
        MessageBody.Text = string.IsNullOrWhiteSpace(message.Body) ? "这封邮件没有可显示的文本正文。" : message.Body;
        MessageBody.ScrollToHome();
        var attachments = message.AttList?.Where(file => file.Type == 0).ToArray() ?? [];
        Attachments.ItemsSource = attachments;
        AttachmentArea.IsExpanded = false;
        AttachmentArea.Header = $"附件（{attachments.Length}）";
        AttachmentArea.Visibility = attachments.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateDesktopCommands();
    }

    private async void TranslateMail_Click(object sender, RoutedEventArgs e) => await translationView.ToggleAsync();

    private void SetReadingMailbox(MailMessage? message)
    {
        var address = message?.Source?.Account.Email;
        ReadingMailbox.Visibility = address == null ? Visibility.Collapsed : Visibility.Visible;
        ReadingMailbox.Text = address == null ? "" : "收件邮箱  " + address;
    }

    private IExternalMailbox? ConnectionFor(MailMessage? message) =>
        message?.Source is { } source ? source.Connection : external;

    private void UpdateStarButton()
    {
        var message = SingleSelection as MailMessage;
        StarButton.Content = message?.IsStarred == true ? "取消星标" : "加星标";
        StarButton.IsEnabled = message != null && !updatingStar;
        UpdateDesktopCommands();
    }

    private async void Star_Click(object sender, RoutedEventArgs e)
    {
        if (account == null || updatingStar || SingleSelection is not MailMessage message) return;
        var activeAccount = account;
        var connection = ConnectionFor(message);
        bool starred = !message.IsStarred;
        updatingStar = true;
        UpdateStarButton();
        try
        {
            if (connection == null) await api.SetStarAsync(message.EmailId, starred, session.Token);
            else await connection.SetStarAsync(message, starred, session.Token);
            if (closed || !ReferenceEquals(account, activeAccount)) return;
            message.IsStar = starred ? 1 : 0;
            var current = messages.FirstOrDefault(row => row.EmailId == message.EmailId &&
                ReferenceEquals(ConnectionFor(row), connection) && row.ExternalFolder == message.ExternalFolder &&
                row.ExternalUidValidity == message.ExternalUidValidity);
            if (current != null) current.IsStar = message.IsStar;
            if (ShowsConnection() && (listLoad != null ||
                (folder == MailFolder.Starred && (connection != null || search.Length == 0))))
                await LoadMessagesAsync(append: false);
            if (!closed && ReferenceEquals(account, activeAccount) && ShowsConnection())
                MailboxStatus.Text = starred ? "邮件已加星标" : "已取消星标";
        }
        catch (Exception error) when (ExternalMailErrors.IsExpected(error))
        {
            if (!closed && ReferenceEquals(account, activeAccount))
            {
                if (connection == null && (error is MailApiException { Code: 401 } || ShowsConnection())) ShowRequestError(error);
                else if (ShowsConnection()) MailboxStatus.Text = ExternalMailErrors.Describe(error);
            }
        }
        finally
        {
            updatingStar = false;
            if (!closed) UpdateStarButton();
        }

        bool ShowsConnection() => ReferenceEquals(external, connection) || folder == MailFolder.AllInboxes;
    }

    private void Attachments_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SaveAttachmentButton != null) SaveAttachmentButton.IsEnabled = !downloading && Attachments.SelectedItem != null;
    }

    private async void SaveAttachment_Click(object sender, RoutedEventArgs e)
    {
        if (Attachments.SelectedItem is not MailAttachment attachment || openedMessage is not { } message || downloading) return;
        var selectedExternal = ConnectionFor(message);
        var token = session.Token;
        downloading = true;
        SaveAttachmentButton.IsEnabled = false;
        try
        {
            if (await DesktopMailActions.SaveAttachmentAsync(this, attachment, api, selectedExternal, token) && !closed && !token.IsCancellationRequested)
                MailboxStatus.Text = "附件已保存";
        }
        catch (Exception error) when (ExternalMailErrors.IsExpected(error))
        {
            if (!closed && !token.IsCancellationRequested)
                MailboxStatus.Text = error is UnauthorizedAccessException ? "无法写入所选位置。" : ExternalMailErrors.Describe(error);
        }
        finally
        {
            downloading = false;
            if (!closed) SaveAttachmentButton.IsEnabled = Attachments.SelectedItem != null;
        }
    }

    private void Compose_Click(object sender, RoutedEventArgs e) => OpenComposer(MailDraft.Blank());

    private void CopySender_Click(object sender, RoutedEventArgs e)
    {
        if (openedMessage?.SendEmail is not { Length: > 0 } address) return;
        MailboxStatus.Text = DesktopMailActions.CopyAddress(address);
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (account == null) return;
        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None && !e.IsRepeat)
        {
            e.Handled = true;
            await LoadMessagesAsync(append: false);
            return;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && !e.IsRepeat)
        {
            if (e.Key == Key.A && AllInboxesTab.IsVisible)
            {
                e.Handled = true;
                AllInboxesTab.IsChecked = true;
            }
            else if (e.Key == Key.F && openedMessage != null)
            {
                e.Handled = true;
                ComposeFromMessage(forward: true);
            }
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Q && !e.IsRepeat)
        {
            e.Handled = true;
            await MarkSelectedReadAsync();
            return;
        }
        if (e.Key == Key.F)
        {
            e.Handled = true;
            SearchInput.Focus();
            SearchInput.SelectAll();
        }
        else if (e.Key == Key.N && !e.IsRepeat)
        {
            e.Handled = true;
            OpenComposer(MailDraft.Blank());
        }
        else if (e.Key == Key.R && !e.IsRepeat && DesktopMailActions.CanReply(openedMessage))
        {
            e.Handled = true;
            ComposeFromMessage(forward: false);
        }
    }

    private void Reply_Click(object sender, RoutedEventArgs e) => ComposeFromMessage(forward: false);
    private void Forward_Click(object sender, RoutedEventArgs e) => ComposeFromMessage(forward: true);

    private void ComposeFromMessage(bool forward)
    {
        if (openedMessage is { } message && (forward || DesktopMailActions.CanReply(message)))
            OpenComposer(MailDraft.FromMessage(message, forward), CaptureSource(message));
    }

    private void OpenDraft_Click(object sender, RoutedEventArgs e)
    {
        if (SingleSelection is MailDraft draft) OpenComposer(draft);
    }

    private async void DeleteDraft_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveAccount is not { } draftAccount || SingleSelection is not MailDraft draft) return;
        if (editors.TryGetValue(draft.Id, out var openDraft))
        {
            MailboxStatus.Text = "这封草稿正在编辑。关闭写信窗口后可删除。";
            ActivateWorkWindow(openDraft);
            return;
        }
        if (MessageBox.Show(this, "删除这封本机草稿？", "删除草稿", MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            draftStore.Delete(draftAccount, draft.Id);
            await LoadMessagesAsync(append: false);
        }
        catch (Exception error) when (DraftStore.IsStorageError(error))
        {
            MailboxStatus.Text = "无法删除这封草稿。";
        }
    }

    private void ShowRequestError(Exception error)
    {
        if (error is MailApiException { Code: 401 }) ShowLogin("登录已过期，请重新登录。");
        else MailboxStatus.Text = Describe(error);
    }

    internal static bool IsRequestError(Exception error) =>
        error is MailApiException or HttpRequestException or OperationCanceledException or IOException;

    internal static string Describe(Exception error) => error switch
    {
        MailApiException { Code: 428 } => "此次登录需要人机验证，请稍后重试。",
        MailApiException apiError => apiError.Message,
        OperationCanceledException => "等待邮箱服务响应超时。",
        _ => "暂时无法连接邮箱服务，请检查网络后重试。"
    };
}
