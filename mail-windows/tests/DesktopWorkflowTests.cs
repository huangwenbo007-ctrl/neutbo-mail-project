using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using NeutboMail;

internal static class DesktopWorkflowTests
{
    public static void Run(bool checkReader)
    {
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            var root = Directory.CreateTempSubdirectory("NeutboWindows-");
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                app.InitializeComponent();
                var store = new DraftStore(root.FullName);
                var owner = new MailAccount(8, "writer@example.test", "Writer", 0);
                SaveWhileWriting(store, owner);
                Console.WriteLine("PASS Ctrl+S updates one local draft and keeps the editor open.");
                CheckFailedSave(owner, root.FullName);
                Console.WriteLine("PASS A failed save keeps the unsaved content and lets the writer retry.");
                CheckMailbox(app, store, owner, root.FullName);
                if (checkReader) CheckReader(app, root.FullName);
                app.Shutdown();
            }
            catch (Exception error) { failure = error; }
            finally
            {
                try { root.Delete(recursive: true); }
                catch (IOException error) { failure ??= error; }
            }
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        if (!ui.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("Desktop checks timed out.");
        if (failure != null) throw new InvalidOperationException("Desktop workflow failed.", failure);
    }

    private static void CheckMailbox(App app, DraftStore store, MailAccount owner, string root)
    {
        var server = new FixtureServer(owner);
        var window = new MailWindow(new MailApi(server), store, new MailboxLayoutStore(Path.Combine(root, "layout.json")))
            { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        app.MainWindow = window;
        window.Show();
        window.EmailInput.Text = owner.Email;
        window.PasswordInput.Password = "test-only";
        Click(window.LoginButton);
        WaitFor(() => window.Messages.Items.Count == 2 && window.LoginButton.IsEnabled);
        window.UpdateLayout();
        var row = (ListBoxItem)window.Messages.ItemContainerGenerator.ContainerFromIndex(0);
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
            { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = row });
        if (!row.IsSelected || server.ReadRequests != 0 || !((MailMessage)window.Messages.Items[0]).IsUnread)
            throw new InvalidOperationException($"Context selection must preserve unread state. Selected={row.IsSelected}, requests={server.ReadRequests}.");
        window.Messages.SelectedIndex = 1;
        WaitFor(() => server.ReadRequests == 1 && !((MailMessage)window.Messages.Items[1]).IsUnread);
        Console.WriteLine("PASS Right-click preserves unread mail and normal selection still marks the message read.");
        if (window.Correspondent.Text.Split("from@example.test").Length != 2)
            throw new InvalidOperationException("Do not repeat sender addresses when the display name is missing.");
        Console.WriteLine("PASS An unnamed sender appears once in the reading pane.");
        window.DraftTab.IsChecked = true;
        WaitFor(() => window.Messages.Items.Count == 1 && window.Messages.Items[0] is MailDraft);
        if (window.SearchFieldBox.Visibility != Visibility.Collapsed || !window.SearchHint.Text.Contains("正文"))
            throw new InvalidOperationException("Local draft search should advertise its actual scope.");
        window.SearchInput.Text = "第二次";
        Press(window.SearchInput, Key.Enter);
        WaitFor(() => window.Messages.Items.Count == 1 && window.Messages.Items[0] is MailDraft);
        window.Messages.SelectedIndex = 0;
        if (window.MessageBody.Text != "第二次") throw new InvalidOperationException("Wrong draft preview.");
        window.SearchInput.Text = "no matches";
        Press(window.SearchInput, Key.Enter);
        WaitFor(() => window.EmptyList.IsVisible && window.Messages.Items.Count == 0);
        Press(window.SearchInput, Key.Escape);
        WaitFor(() => window.SearchInput.Text == "" && window.Messages.Items.Count == 1);
        if (window.ClearSearchButton.IsVisible || server.ReadRequests != 1)
            throw new InvalidOperationException("Clearing a draft search must not mark other messages read.");
        Console.WriteLine("PASS Draft search uses the local body and Escape resets the list.");
        var hiddenEditor = new Style(typeof(ComposeWindow));
        hiddenEditor.Setters.Add(new Setter(UIElement.OpacityProperty, 0.0));
        hiddenEditor.Setters.Add(new Setter(Window.ShowActivatedProperty, false));
        app.Resources[typeof(ComposeWindow)] = hiddenEditor;
        window.Messages.SelectedIndex = 0;
        Click(window.OpenDraftButton);
        var editor = app.Windows.OfType<ComposeWindow>().Single();
        editor.BodyInput.Text = "已修改";
        ApplicationCommands.Save.Execute(null, editor.BodyInput);
        WaitFor(() => window.Messages.SelectedItem is MailDraft { Body: "已修改" } &&
            window.MessageBody.Text == "已修改" && window.Messages.Items.Count == 1);
        Click(window.OpenDraftButton);
        if (app.Windows.OfType<ComposeWindow>().Count() != 1)
            throw new InvalidOperationException("Do not open a second editor for the same draft.");
        Console.WriteLine("PASS Saving refreshes the selected draft without closing or duplicating its editor.");
        window.InboxTab.IsChecked = true;
        WaitFor(() => window.Messages.Items.Count == 2 && window.SearchFieldBox.IsVisible);
        editor.BodyInput.Text = "继续编辑";
        ApplicationCommands.Save.Execute(null, editor.BodyInput);
        Click(editor.SaveDraftButton);
        if (editor.IsVisible || store.List(owner).Single().Body != "继续编辑" || window.Messages.Items.Count != 2)
            throw new InvalidOperationException("An editor cannot replace the inbox with a draft list.");
        Console.WriteLine("PASS Saving from another folder does not replace the current mailbox and Save & Close still works.");
        var attached = store.List(owner).Single() with
        {
            Files = [new ComposeFile("invoice.pdf", @"C:\local-only\invoice.pdf", false, null)]
        };
        store.Save(owner, attached);
        window.DraftTab.IsChecked = true;
        window.InboxTab.IsChecked = true;
        window.DraftTab.IsChecked = true;
        window.SearchInput.Text = "invoice";
        Press(window.SearchInput, Key.Enter);
        WaitFor(() => window.Messages.Items.Count == 1 && window.Messages.Items[0] is MailDraft);
        window.Messages.SelectedIndex = 0;
        if (!window.DraftAttachments.IsVisible || !window.DraftAttachments.Text.Contains("invoice.pdf") ||
            window.DraftAttachments.Text.Contains("local-only"))
            throw new InvalidOperationException("Attachment results should show filenames without local paths.");
        window.InboxTab.IsChecked = true;
        WaitFor(() => window.Messages.Items.Count == 2 && !window.DraftAttachments.IsVisible);
        Console.WriteLine("PASS Fast navigation keeps the latest search, with attachment names confined to draft previews.");
        window.Close();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Press(TextBox input, Key key) =>
        input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input), Environment.TickCount, key)
            { RoutedEvent = Keyboard.KeyDownEvent });

    private static void CheckReader(App app, string root)
    {
        var profile = Path.Combine(root, "renderer");
        File.WriteAllText(profile, "simulate a temporary profile error");
        var area = new Grid();
        var body = new TextBox { Text = "Always readable" };
        var actions = new StackPanel();
        area.Children.Add(body);
        var container = new DockPanel();
        DockPanel.SetDock(actions, Dock.Top);
        container.Children.Add(actions);
        container.Children.Add(area);
        var host = new Window { Content = container, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        app.MainWindow = host;
        host.Show();
        var reader = new RichMailReader(area, body, actions, profile);
        var message = new MailMessage { Text = "Always readable", Content =
            """<table><tr><td><img src="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="></td></tr></table>""" };
        reader.Show(message);
        WaitFor(() => actions.Children.OfType<Button>().Any(b => Equals(b.Content, "重试图文")));
        if (!body.IsVisible) throw new InvalidOperationException("Keep the text available during a renderer outage.");
        File.Move(profile, profile + ".old");
        Click(actions.Children.OfType<Button>().Single());
        var web = area.Children.OfType<WebView2>().Single();
        WaitFor(() => web.IsVisible && !body.IsVisible, 15000);
        var loaded = web.CoreWebView2.ExecuteScriptAsync("document.images.length === 1 && document.images[0].naturalWidth === 1");
        WaitFor(() => loaded.IsCompleted);
        if (loaded.GetAwaiter().GetResult() != "true")
            throw new InvalidOperationException("The HTML reader did not decode the embedded picture.");
        Console.WriteLine("PASS WebView2 recovers after a temporary profile error and decodes a local inline image.");
        var toggle = actions.Children.OfType<Button>().Single();
        if (!Equals(toggle.Content, "隐藏外部图片")) throw new InvalidOperationException("Images should start enabled.");
        Click(toggle);
        WaitFor(() => web.IsVisible && Equals(toggle.Content, "加载外部图片"));
        reader.ShowTextOnly();
        reader.ShowOriginal();
        WaitFor(() => web.IsVisible);
        if (!Equals(toggle.Content, "加载外部图片")) throw new InvalidOperationException("Restoring the original must respect hidden images.");
        reader.Show(new MailMessage { Text = "See https://example.test/verify" });
        reader.ShowTextOnly();
        if (!body.IsVisible || !actions.IsVisible || actions.Children.Count == 0)
            throw new InvalidOperationException("Translated mail must retain the original link toolbar.");
        Console.WriteLine("PASS Toggling translation keeps message links and the user's image choice.");
        bool exited = false;
        web.CoreWebView2.Environment.BrowserProcessExited += (_, _) => exited = true;
        reader.Dispose();
        host.Close();
        WaitFor(() => exited, 10000);
    }

    private static void WaitFor(Func<bool> ready, int timeoutMs = 4000)
    {
        if (ready()) return;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        long deadline = Environment.TickCount64 + timeoutMs;
        timer.Tick += (_, _) => { if (ready() || Environment.TickCount64 >= deadline) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        if (!ready()) throw new TimeoutException("Mailbox UI did not reach the expected state.");
    }

    private sealed class FixtureServer(MailAccount owner) : HttpMessageHandler
    {
        public int ReadRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            object data = request.RequestUri!.AbsolutePath switch
            {
                "/api/login" => new { token = "fixture" },
                "/api/my/loginUserInfo" => new { account = owner },
                "/api/my/external-mailboxes" => Array.Empty<object>(),
                "/api/email/list" => new { list = new[] { 8, 7 }.Select(id => new
                    { emailId = id, type = 0, unread = 0, text = "body", subject = "Test", sendEmail = "from@example.test" }) },
                "/api/email/read" => new { count = ++ReadRequests },
                _ => throw new InvalidOperationException("Unexpected request in desktop test.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { code = 200, data }), Encoding.UTF8, "application/json")
            });
        }
    }

    private static void SaveWhileWriting(DraftStore store, MailAccount owner)
    {
        var draft = MailDraft.Blank();
        var editor = new ComposeWindow((_, _, _, _, _, _) => throw new InvalidOperationException("Unexpected send"),
            owner, store, draft, default) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        editor.Show();
        editor.SubjectInput.Text = "进度";
        editor.BodyInput.Text = "第一次";
        if (!ApplicationCommands.Save.InputGestures.OfType<KeyGesture>().Any(g => g.Key == Key.S && g.Modifiers == ModifierKeys.Control) ||
            !ApplicationCommands.Save.CanExecute(null, editor.BodyInput))
            throw new InvalidOperationException("No Save command from the message body.");
        ApplicationCommands.Save.Execute(null, editor.BodyInput);
        if (!editor.IsVisible || store.List(owner).Single().Body != "第一次")
            throw new InvalidOperationException("Saving must leave the editor open.");
        editor.BodyInput.Text = "第二次";
        if (!editor.SendStatus.Text.Contains("未保存")) throw new InvalidOperationException("Typing must clear stale save confirmations.");
        ApplicationCommands.Save.Execute(null, editor.SubjectInput);
        var saved = store.List(owner).Single();
        if (!editor.IsVisible || saved.Id != draft.Id || saved.Body != "第二次" || !editor.DraftSaved)
            throw new InvalidOperationException("The same draft must be updated in place.");
        editor.Close();
    }

    private static void CheckFailedSave(MailAccount owner, string root)
    {
        var location = Path.Combine(root, "blocked");
        File.WriteAllText(location, "Temporary directory blocker");
        var store = new DraftStore(location);
        var editor = new ComposeWindow((_, _, _, _, _, _) => throw new InvalidOperationException("Unexpected send"),
            owner, store, MailDraft.Blank(), default) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        editor.Show();
        editor.BodyInput.Text = "retain across error";
        Click(editor.SaveDraftButton);
        if (!editor.IsVisible || editor.DraftSaved || editor.BodyInput.Text != "retain across error" ||
            !editor.SendStatus.Text.Contains("无法"))
            throw new InvalidOperationException("Failed storage must leave edits untouched.");
        File.Move(location, location + ".old");
        editor.SuspendSending("登录已结束");
        ApplicationCommands.Save.Execute(null, editor.BodyInput);
        if (!editor.DraftSaved || !editor.SendStatus.Text.Contains("登录已结束") || editor.SendButton.IsEnabled)
            throw new InvalidOperationException("Saving a suspended draft must not re-enable sending.");
        editor.Close();
    }
}
