# Neutbo Mail 安卓

安卓端可以登录 Neutbo Mail，按账号切换或在统一收件箱阅读邮件。底部可切换收件箱、未读、已发送、星标和草稿。支持搜索、多选标记已读或未读、回复、回复全部、转发，以及添加和保存附件。

## 阅读图文邮件

打开邮件后会自动显示图文。断网时仍能阅读已经载入的正文，保持邮件打开，恢复网络后会自动加载外部图片。点击邮件链接时可以先核对域名，再决定是否打开。应用允许系统截图。

## 在本机查找草稿

打开「草稿」后输入关键词，可以查找主题、正文、收件人、抄送、密送和附件名。选择一个邮箱后，搜索范围限于这个邮箱。离开草稿、切换账号或所选别名不再可用时，应用会清空搜索词。草稿搜索在设备上完成。

## 添加外部邮箱

点击右上角的「外部邮箱」，选择服务。每台设备首次连接时单独授权。邮箱地址和显示名称通过 Neutbo Mail 服务同步。

- **Outlook.com** 在网页启用 IMAP 后，选择「连接 Outlook」，在 Microsoft 授权并返回此应用。发布者需注册支持个人 Microsoft 账号的公开客户端，在「移动和桌面应用」中配置 `com.neutbo.mail://oauth/outlook`，构建时传入 `--dart-define=NEUTBO_OUTLOOK_CLIENT_ID=应用客户端ID`。设备代码入口可用于手动授权。
- **Gmail** 在 Google 官方界面选择账号并允许访问邮件。发布者需创建 Android OAuth 客户端，填写应用 ID `com.neutbo.mail` 和正式签名的 SHA-1。手机需要 Google Play 服务，测试账号需加入授权应用的测试名单。还可以使用应用专用密码。
- **QQ 和 163** 使用「打开官方邮箱获取授权码」进入邮箱，在设置中开启 IMAP/SMTP 并生成授权码。回到 Neutbo Mail 输入邮箱地址和授权码。

「使用 Google 登录」用于登录已有的 Neutbo Mail 账号。首次绑定可在 Neutbo Mail 网页完成。要在应用里收发 Gmail 邮件，请另行添加 Gmail。

## 构建正式版

1. 配置 Flutter 3.47 或更新版本和 Android SDK。本项目最低使用 Dart 3.13.5。
2. 在 `mail-android` 目录执行 `flutter pub get`。
3. 执行 `flutter analyze` 和 `flutter test`，再使用测试设备执行 `flutter run`。
4. 使用 `flutter build apk --release --target-platform android-arm64` 生成待签名的 ARM64 APK，再用 Neutbo Mail 的正式密钥签名，并执行 `apksigner verify`。

正式应用 ID 为 `com.neutbo.mail`，首次安装可以和试用版并存。后续发布需要沿用正式签名，并递增版本号中的构建编号。

构建默认连接 `https://mail.neutbo.com`。测试可通过 `--dart-define=NEUTBO_MAIL_ORIGIN=https://你的独立测试域名` 选择服务。

### 配套服务检查

官网的 [Worker 源码](https://github.com/huangwenbo007-ctrl/neutbo-mail/tree/main/mail-worker) 单独维护。自托管前请核对实际部署的版本。本仓库中的 Worker 快照可能缺少以下接口。

| 功能 | 服务端需要提供 |
| --- | --- |
| Google 登录 | `/api/oauth/desktop/status`、`/api/oauth/desktop/google/start`、Google 回调及 `/api/oauth/desktop/exchange` |
| 保存附件 | `GET /api/email/attachment`，按当前用户、邮件和附件编号返回文件 |
| 标为未读 | `PUT /api/email/unread`，每次最多 50 个邮件编号 |
| 按账号查看星标 | `GET /api/star/list` 支持账号范围、关键词和游标，返回 `data.scoped=true` |

发布前在测试环境验证 Google 登录、外部邮箱收发、附件下载、未读和星标、进程重启后的草稿及退出登录。离线自动化测试覆盖草稿搜索，但无法代替真实邮箱授权。

检查断网恢复时，用包含外部 HTTPS 图片和链接的测试邮件。保留已经获取的邮件正文，在断网环境下创建阅读页，再连上 Wi-Fi。确认无需返回重进即可看到图片，正文和滚动位置保留，浏览器不会自行打开。再断网打开一封测试邮件，退出阅读页后恢复网络，确认退出的页面不会继续加载。

本地数据和权限设计见 [安全说明](SECURITY_NOTES.md)。
