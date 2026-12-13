# Neutbo Mail

[English](README-en.md)

Neutbo Mail 是基于 Cloudflare 的自托管邮箱项目。你可以用自己的域名创建邮箱，通过网页、Windows 客户端或安卓客户端收发和整理邮件。

**[打开 Neutbo Mail](https://mail.neutbo.com/)** · **[查看全部发布版本](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases)**

## 选择客户端

| 平台 | 使用入口 | 功能与版本 |
| --- | --- | --- |
| 网页 | [登录邮箱](https://mail.neutbo.com/login) | 收发邮件、整理邮件和管理附件 |
| Windows | [下载 0.8.6 x64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/windows-v0.8.6/Neutbo_Mail_Windows_0.8.6_x64.exe) · [发布说明](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/tag/windows-v0.8.6) | WPF 桌面客户端，支持账号切换、统一收件箱和本地翻译。当前 EXE 未做 Windows 代码签名 |
| Android | [下载 0.2.12 ARM64](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/download/android-v0.2.12/Neutbo_Mail_0.2.12_ARM64.apk) · [发布说明](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/releases/tag/android-v0.2.12) | 适用于 Android 7.0 及以上的 ARM64 手机，支持统一收件箱、图文邮件、多选整理和附件 |

在安卓右上角打开「外部邮箱」，可添加 Gmail、Outlook.com、QQ 或 163 邮箱。Google 登录用于进入 Neutbo Mail 账号。要收发 Gmail 邮件，请单独[连接外部邮箱](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/e9d4de066a558c5316dc71b5dad1a22f19d51160/mail-android/README.md)。

## 源码与部署

| 目录 | 用途 |
| --- | --- |
| [mail-vue](mail-vue) | Vue 网页客户端 |
| [mail-worker](mail-worker) | Hono API 和 Cloudflare Worker |
| [mail-windows](mail-windows) | Windows WPF 客户端 |
| [mail-android](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/tree/e9d4de066a558c5316dc71b5dad1a22f19d51160/mail-android) | 安卓 0.2.12 的 Flutter 源码快照和构建输入 |

自托管时，先配置域名、Cloudflare 收信路由、数据库、附件存储和发信服务。参阅[官网 Worker 源码](https://github.com/huangwenbo007-ctrl/neutbo-mail/tree/main/mail-worker)、[外部邮箱验证说明](docs/email-verification.md)及[客户端架构与发版检查](docs/client-architecture.md)。本仓库内的 Worker 快照可能缺少较新的客户端接口。

## 许可证与致谢

本项目采用 [MIT 许可证](LICENSE)，基于 [Cloud Mail](https://github.com/maillab/cloud-mail) 开发。
