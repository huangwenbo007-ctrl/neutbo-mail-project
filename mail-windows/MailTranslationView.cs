using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Controls;

namespace NeutboMail;

internal sealed class MailTranslationView(Button button, TextBox body, RichMailReader reader, Action<string> status)
{
    private MailMessage? current;
    private CancellationTokenSource? work;
    private string? translation;
    private bool showingTranslation;

    internal void SetMessage(MailMessage? message)
    {
        work?.Cancel();
        work = null;
        current = message;
        translation = null;
        showingTranslation = false;
        button.Content = "翻译成中文";
        button.IsEnabled = !string.IsNullOrWhiteSpace(message?.Body);
    }

    internal async Task ToggleAsync()
    {
        if (work != null || current is not { } message || string.IsNullOrWhiteSpace(message.Body)) return;
        if (showingTranslation)
        {
            showingTranslation = false;
            reader.ShowOriginal();
            body.Text = message.Body;
            button.Content = "翻译成中文";
            status("");
            return;
        }

        if (message.Body.Length > 24_000) { status("正文超过 24,000 字，暂时无法整封翻译。"); return; }

        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        work = request;
        button.IsEnabled = false;
        status("正在本地翻译…");
        try
        {
            var result = translation ?? await TranslateAsync(message.Body, request.Token);
            if (!ReferenceEquals(work, request)) return;
            translation = result;
            reader.ShowTextOnly();
            body.Text = translation;
            body.ScrollToHome();
            showingTranslation = true;
            button.Content = "查看原文";
            status("中文译文");
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(work, request)) status("翻译超时，请重试。");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (ReferenceEquals(work, request))
                status(error is FileNotFoundException ? "当前应用缺少内置翻译组件，请使用带翻译功能的版本。" : "暂时无法翻译这封邮件。");
        }
        finally
        {
            if (ReferenceEquals(work, request))
            {
                work = null;
                button.IsEnabled = true;
            }
        }
    }

    internal static async Task<string> TranslateAsync(string text, CancellationToken ct)
    {
        if (text.Length > 24_000) throw new InvalidOperationException("Message exceeds translation limit.");
        var directory = await BundledTranslation.ResolveAsync(ct);
        var executable = Path.Combine(directory, "runtime", "python.exe");
        var script = Path.Combine(directory, "translate.py");
        if (!File.Exists(executable) || !File.Exists(script))
            throw new FileNotFoundException("Missing local translation component.");

        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add(script);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start translation.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var errors = process.StandardError.ReadToEndAsync(ct);
            await process.StandardInput.WriteAsync(text.AsMemory(), ct);
            process.StandardInput.Close();
            await process.WaitForExitAsync(ct);
            await errors;
            var result = await output;
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(result))
                throw new InvalidOperationException("Local translation failed.");
            return result;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
    }
}
