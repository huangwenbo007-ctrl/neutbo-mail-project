# Neutbo Mail

[简体中文](README.md)

Neutbo Mail is a self-hosted email project built for Cloudflare. Create mailboxes on your own domain and manage messages from the web, Windows, or Android.

**[Open Neutbo Mail](https://mail.neutbo.com/)** · **[Browse releases](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases)**

## Clients

| Platform | Get started | Features and versions |
| --- | --- | --- |
| Web | [Sign in](https://mail.neutbo.com/login) | Send, receive, and organize mail and attachments |
| Windows | [Download 0.8.6 x64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/windows-v0.8.6/Neutbo_Mail_Windows_0.8.6_x64.exe) · [Release notes](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/tag/windows-v0.8.6) | WPF desktop app with account switching, a unified inbox and local translation. The EXE has no Windows code signature. |
| Android | [Download 0.2.12 ARM64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/android-v0.2.12/Neutbo_Mail_0.2.12_ARM64.apk) · [Release notes](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/tag/android-v0.2.12) | Android 7.0 or later on ARM64, with a unified inbox, formatted email, bulk actions and attachments |

On Android, open **External mailboxes** to add Gmail, Outlook.com, QQ Mail or 163 Mail. Google sign-in opens your Neutbo Mail account. [Connect Gmail separately](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/e9d4de066a558c5316dc71b5dad1a22f19d51160/mail-android/README.md) to send and receive Gmail messages.

## Source and deployment

| Directory | Purpose |
| --- | --- |
| [mail-vue](mail-vue) | Vue web client |
| [mail-worker](mail-worker) | Hono API and Cloudflare Worker |
| [mail-windows](mail-windows) | Windows WPF client |
| [mail-android](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/tree/e9d4de066a558c5316dc71b5dad1a22f19d51160/mail-android) | Flutter source snapshot and build inputs for Android 0.2.12 |

For self-hosting, configure the domain, Cloudflare Email Routing, database, attachment storage and outbound delivery. Check the [website Worker source](https://github.com/huangwenbo007-ctrl/neutbo-mail/tree/main/mail-worker), [registration email verification guide](docs/email-verification.md) and [client architecture and release checks](docs/client-architecture.md). The Worker snapshot here may lack newer client endpoints.

## License and credits

Released under the [MIT License](LICENSE). Based on [Cloud Mail](https://github.com/maillab/cloud-mail).
