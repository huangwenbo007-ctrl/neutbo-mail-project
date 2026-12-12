namespace NeutboMail;

// One immutable request per list load. A unified inbox always queries each source's inbox,
// even when a primary-mailbox search would normally include sent messages.
internal sealed record MailboxQuery(MailFolder Folder, string Text, MailSearchField Field, bool UnreadOnly = false)
{
    public string Hint(bool external) => Folder switch
    {
        MailFolder.Drafts => "搜索本机草稿的主题、正文、地址或附件名",
        MailFolder.Starred => external ? "搜索收件箱星标" : "搜索星标邮件",
        MailFolder.AllInboxes => UnreadOnly ? "搜索所有收件箱的未读邮件" : "搜索所有收件箱",
        _ when UnreadOnly => "搜索收件箱的未读邮件",
        _ when external => "搜索当前邮箱文件夹",
        _ => "搜索收件箱和已发送"
    };

    public Task<MailPage> ReadAsync(MailApi api, MailboxSource source, MailMessage? before, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Folder == MailFolder.Drafts) throw new InvalidOperationException("Local drafts cannot be sent to a mailbox.");
        var target = Folder == MailFolder.AllInboxes ? MailFolder.Inbox : Folder;
        if (source.Connection is { } external)
            return external.ListAsync(target, before, Text, Field, ct, UnreadOnly);

        long cursor = before?.EmailId ?? 0;
        if (UnreadOnly) return api.ListUnreadAsync(source.Account, cursor, Text, Field, ct);
        if (Folder is MailFolder.Inbox or MailFolder.Sent && Text.Length != 0)
            return api.SearchAllAsync(source.Account, Text, Field, cursor, ct);
        return api.ListAsync(source.Account, target, cursor, ct, Text, Field);
    }
}
