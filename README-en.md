# Neutbo Mail

[简体中文](README.md)

Neutbo Mail is a self-hosted email project built for Cloudflare. Create mailboxes on your own domain and manage messages from the web, Windows, or Android.

**[Open Neutbo Mail](https://mail.neutbo.com/)** · **[Browse releases](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases)**

## Clients

| Platform | Get started | Features and versions |
| --- | --- | --- |
| Web | [Sign in](https://mail.neutbo.com/login) | Send, receive, and organize mail and attachments |
| Windows | [Download 0.8.5 x64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/windows-v0.8.5/Neutbo_Mail_Windows_0.8.5_x64.exe) · [Release notes](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/tag/windows-v0.8.5) | WPF desktop app with account switching, a unified inbox and local translation. The EXE has no Windows code signature. |
| Android | [Download 0.2.11 ARM64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/clients-2026-12-04-ui/Neutbo_Mail_0.2.11_ARM64.apk) | Android 7.0 or later on ARM64, with a unified inbox, formatted email, bulk actions and attachments |

On Android, open **External mailboxes** to add Gmail, Outlook.com, QQ Mail or 163 Mail. Google sign-in opens your Neutbo Mail account. [Connect Gmail separately](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/ccf0770fe0a3208962c48677b76c2ad2e679ae95/mail-android/README.md) to send and receive Gmail messages.

## Source and deployment

| Directory | Purpose |
| --- | --- |
| [mail-vue](mail-vue) | Vue web client |
| [mail-worker](mail-worker) | Hono API and Cloudflare Worker |
| [mail-windows](mail-windows) | Windows WPF client |
| [mail-android](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/tree/065663fbb105df0fbfa71227c8aa4f44462a721a/mail-android) | Flutter source snapshot and build inputs for Android 0.2.11 |

For self-hosting, configure the domain, Cloudflare Email Routing, database, attachment storage and outbound delivery. Check the [website Worker source](https://github.com/huangwenbo007-ctrl/neutbo-mail/tree/main/mail-worker), [registration email verification guide](docs/email-verification.md) and [client architecture and release checks](docs/client-architecture.md). The Worker snapshot here may lack newer client endpoints.

## License and credits

Released under the [MIT License](LICENSE). Based on [Cloud Mail](https://github.com/maillab/cloud-mail).
