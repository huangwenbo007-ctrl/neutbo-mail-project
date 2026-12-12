using System.IO;
using System.Net;
using System.Net.Http;
using NeutboMail;

internal static class MailboxQueryTests
{
    public static async Task VerifyScopes()
    {
        var handler = new ListServer();
        using var api = new MailApi(handler);
        var account = new MailAccount(4, "local@example.test", "Owner", 0);
        var primary = new MailboxSource(account);
        var cursor = new MailMessage { EmailId = 45 };
        var query = new MailboxQuery(MailFolder.Inbox, "a+b", MailSearchField.Body);
        await query.ReadAsync(api, primary, cursor, default);
        if (handler.Requests.Count != 2 || !handler.Requests.Any(r => r.Contains("&type=1&")) ||
            !handler.Requests.Any(r => r.Contains("&type=0&")))
            throw new InvalidOperationException("A full mailbox search must include sent mail.");
        handler.Requests.Clear();
        var unified = query with { Folder = MailFolder.AllInboxes };
        await unified.ReadAsync(api, primary, cursor, default);
        if (!handler.Requests.Single().Contains("&type=0&") || !handler.Requests.Single().Contains("&full=1"))
            throw new InvalidOperationException("Unified results include inbox messages only.");
        handler.Requests.Clear();
        var unread = query with { UnreadOnly = true };
        await unread.ReadAsync(api, primary, cursor, default);
        if (!handler.Requests.Single().Contains("&type=0&") || !handler.Requests.Single().Contains("&full=0"))
            throw new InvalidOperationException("Unread search must scan compact inbox pages only.");
        var external = new ExternalList();
        await (unified with { UnreadOnly = true }).ReadAsync(api, new MailboxSource(account, external), cursor, default);
        if (!external.Called || handler.Requests.Count != 1)
            throw new InvalidOperationException("External search must not query the Neutbo mailbox.");
    }

    private sealed class ListServer : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (!path.StartsWith("/api/email/list?accountId=4&") || !path.Contains("&emailId=45&") ||
                !path.Contains("&searchType=content&text=a%2Bb"))
                throw new InvalidOperationException("Incorrect mailbox, cursor or search parameters.");
            Requests.Add(path);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":200,"data":{"list":[]}}""")
            });
        }
    }

    private sealed class ExternalList : IExternalMailbox
    {
        public bool Called { get; private set; }
        public Task<MailPage> ListAsync(MailFolder current, MailMessage? before, string search, MailSearchField field,
            CancellationToken ct, bool unreadOnly = false)
        {
            Called = current == MailFolder.Inbox && before?.EmailId == 45 && search == "a+b" &&
                field == MailSearchField.Body && unreadOnly;
            return Task.FromResult(new MailPage([]));
        }
        public Task<MailMessage> ReadAsync(MailMessage message, CancellationToken ct) => throw new NotSupportedException();
        public Task MarkReadAsync(MailMessage message, CancellationToken ct) => throw new NotSupportedException();
        public Task MarkReadBatchAsync(IReadOnlyList<MailMessage> messages, CancellationToken ct) => throw new NotSupportedException();
        public Task SetStarAsync(MailMessage message, bool starred, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string key, Stream output, CancellationToken ct, long? remaining = null) => throw new NotSupportedException();
        public Task<string?> SendAsync(MailAccount account, string[] to, string[] cc, string[] bcc, MailDraft draft,
            CancellationToken ct) => throw new NotSupportedException();
    }
}
