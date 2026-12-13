using System.IO;
using NeutboMail;

internal static class DraftTests
{
    public static void SearchSavedDrafts()
    {
        var root = Directory.CreateTempSubdirectory("NeutboDrafts-");
        try
        {
            var store = new DraftStore(root.FullName);
            var owner = new MailAccount(42, "owner@example.test", "", 0);
            var draft = MailDraft.Blank() with
            {
                Subject = "周报", Body = new string('文', 200) + "Quarterly",
                To = "first@example.test", Cc = "second@example.test", Bcc = "third@example.test",
                Files = [new ComposeFile("预算.PDF", @"C:\private-location\预算.PDF", false, null)]
            };
            store.Save(owner, draft);
            store.Save(owner with { AccountId = 43 }, draft with { Id = Guid.NewGuid() });
            store.Save(owner with { Email = "other@example.test" }, draft with { Id = Guid.NewGuid() });
            store.Save(owner, MailDraft.Blank());
            foreach (var keyword in new[] { "周报", "  QUARTERLY  ", "first@", "Second@", "third@", "预算.pdf" })
                if (store.Search(owner, keyword).Single().Id != draft.Id)
                    throw new InvalidOperationException("Wrong result for " + keyword);
            if (store.Search(owner, "  ").Count != 2 || store.Search(owner, "无主题").Count != 1 ||
                store.Search(owner, "private-location").Count != 0)
                throw new InvalidOperationException("Empty queries, untitled drafts and attachment paths must remain distinct.");
            store.Save(owner, draft with { Id = Guid.NewGuid(), Files = null! });
            var failed = 0;
            if (store.Search(owner, "预算", () => failed++).Count != 1 || failed != 1)
                throw new InvalidOperationException("One incomplete draft must not hide valid results.");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try
            {
                store.Search(owner, "", ct: cancellation.Token);
                throw new InvalidOperationException("Stale searches must stop.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Console.WriteLine("PASS A damaged draft is reported separately and stale searches cancel.");
        }
        finally { root.Delete(recursive: true); }
    }
}
