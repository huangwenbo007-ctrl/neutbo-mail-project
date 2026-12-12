using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace NeutboMail;

internal static class BundledTranslation
{
    internal static Task<string> ResolveAsync(CancellationToken ct) => Task.Run(() => Extract(ct), ct);

    private static string Extract(CancellationToken ct)
    {
        using var bundle = typeof(BundledTranslation).Assembly.GetManifestResourceStream("NeutboMail.Translation.zip")
            ?? throw new FileNotFoundException("The local translation bundle is missing.");
        var version = Convert.ToHexString(SHA256.HashData(bundle));
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NeutboMail", "translation");
        var destination = Path.Combine(cache, version);
        if (Directory.Exists(destination)) return destination;

        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(cache);
        var temporary = Path.Combine(cache, Guid.NewGuid().ToString("N"));
        try
        {
            bundle.Position = 0;
            using var archive = new ZipArchive(bundle, ZipArchiveMode.Read);
            archive.ExtractToDirectory(temporary);
            ct.ThrowIfCancellationRequested();
            try { Directory.Move(temporary, destination); }
            catch (IOException) when (Directory.Exists(destination))
            {
                // Another window finished unpacking the same bundle first.
            }
            return destination;
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }
}
