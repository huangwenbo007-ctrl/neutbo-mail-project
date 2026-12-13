# Neutbo Mail 客户端架构与发版检查

## 从哪里开始

用户下载请看[官网](https://mail.neutbo.com/#downloads)。README 的版本号表示当前公开下载。开发分支可以包含尚未发布的版本。

```mermaid
flowchart LR
    Web[Vue 网页] --> API[Neutbo Mail Worker]
    Win[Windows WPF] --> API
    Android[Android Flutter] --> API
    API --> D1[(D1)]
    API --> Storage[KV 或对象存储]
    Win --> WDraft[Windows 用户的本机草稿]
    Android --> ADraft[Android 本机草稿]
    Win --> Provider[外部邮箱 IMAP / SMTP]
    Android --> Provider
```

- [官网与实际部署的 Worker](https://github.com/huangwenbo007-ctrl/neutbo-mail) 和[客户端源码与安装包](https://github.com/huangwenbo007-ctrl/neutbo-mail-project) 分开维护。客户端仓库也保留了网页和服务端快照。做兼容性测试前先确认目标 Worker 的提交和部署。
- Google 登录用于进入 Neutbo Mail。添加 Gmail 是另一项授权。客户端联系相应服务商收发外部邮件，Neutbo 同步外部邮箱的类型、地址和显示名。各设备分别授权。
- 本地草稿按账号隔离。搜索草稿时仅使用设备上的数据，切换到联网邮箱时清空关键词。Windows 使用当前系统用户的 DPAPI 保护草稿，Android 使用由 Keystore 保护的密钥。两台设备上的草稿不会自动同步。

## 代码入口和范围

| 场景 | Windows | Android | 配套服务 |
| --- | --- | --- | --- |
| 收件箱、未读及统一收件箱 | [MailboxQuery](../mail-windows/MailboxQuery.cs) 决定范围，[UnifiedInbox](../mail-windows/UnifiedInbox.cs) 合并各来源 | [邮箱界面](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/ccf0770fe0a3208962c48677b76c2ad2e679ae95/mail-android/lib/mailbox_screen.dart) 按来源保留分页状态 | Neutbo 使用 `GET /api/email/list` |
| 星标 | [MailApi](../mail-windows/MailApi.cs) 优先使用服务端筛选，旧服务的完整分页结果在本机过滤 | 按邮箱或关键词查看需要服务端确认筛选范围 | `GET /api/star/list` 返回 `data.scoped`，旧版还能请求全部星标 |
| 草稿 | [DraftStore](../mail-windows/DraftStore.cs) 搜索标题、地址、正文与附件名，Ctrl+S 保存后继续编辑 | [MailStore](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/ccf0770fe0a3208962c48677b76c2ad2e679ae95/mail-android/lib/mail_store.dart) 在设备上过滤并按邮件账号限制结果 | 无联网搜索请求 |
| 图文邮件 | [RichMailReader](../mail-windows/RichMailReader.cs) 使用 WebView2，保留重试和文字回退 | 清理 HTML，禁用网页脚本，自动显示图文，保留截图 | 远端图片请求可能让图片提供方得知打开时间 |
| 未读和附件 | 保留桌面端的批量已读和附件接口 | 标未读按最多 50 个编号分批，文件通过归属检查后下载 | `PUT /api/email/unread` 和 `GET /api/email/attachment`，见[服务端配套修改](https://github.com/huangwenbo007-ctrl/neutbo-mail/pull/26) |

### 下一步优先级

1. **统一接口验收。** 每次修改账号、分页或附件接口，都用旧客户端和新客户端验证同一组匿名示例。重点检查切换账号、星标搜索、未读批处理和附件归属。先发布可兼容旧客户端的服务，再更新安装包。
2. **减小一次改动的影响。** 在现有 Worker 内逐步把邮件查询、发信和清理从 `email-service.js` 分开。先把列表和星标共用的范围、游标和搜索字段写成独立测试，再移动查询逻辑。保留现有域名、数据库和附件存储。收信与定时清理分开验收。
3. **让发布可追溯。** 新版本从同一份已测试提交构建，保留构建编号、资源包摘要、证书指纹、安装包大小和 SHA-256。分别检查 Windows 代码签名和 Android 签名连续性。签名材料只留在签名环境。

## 本地验收

### Windows

在仓库根目录使用 Windows 和 .NET 10 SDK。普通工作流测试使用合成邮件。图文测试需要 WebView2。完整翻译测试和发布需要另外准备受信任的翻译资源 ZIP，该资源未放入 Git。可用环境变量 `NEUTBO_TRANSLATION_BUNDLE` 指向文件。

```powershell
dotnet run -c Release --project mail-windows/tests/NeutboMail.Tests.csproj -- --check-desktop --check-reader
$bundle = (Resolve-Path -LiteralPath $env:NEUTBO_TRANSLATION_BUNDLE).Path
dotnet run -c Release --project mail-windows/tests/NeutboMail.Tests.csproj "-p:TranslationBundle=$bundle" -- --check-desktop --check-reader --check-bundled-translation
dotnet publish mail-windows/NeutboMail.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true "-p:TranslationBundle=$bundle"
```

当前使用的翻译资源 SHA-256 为 `8f279aed6e7caec21652a8eeca1699206b2908129b404b824bf7b50b9e524b82`。资源升级时单独验证来源、许可和翻译结果。

### Android 与服务端

按[Android 构建说明](https://github.com/huangwenbo007-ctrl/neutbo-mail-project/blob/ccf0770fe0a3208962c48677b76c2ad2e679ae95/mail-android/README.md)执行静态分析和测试。先安装上一正式版，再用新版覆盖升级，检查签名、冷启动、草稿和外部邮箱。Google 登录和真实收发在独立测试账号下验证。

在对应的官网仓库 `mail-worker` 目录运行 `pnpm test`，本地 D1 和 KV 测试通过后，再到隔离环境核对实际的附件存储后端。不需要通过线上账号调试。

### 下载核对与回退

在客户端仓库根目录使用 PowerShell 7 和 curl。以下命令只读取中英文说明、两个官网入口、公开的 GitHub Release 元数据和可选的本地安装包。

```powershell
./tools/Test-PublishedClients.ps1
./tools/Test-PublishedClients.ps1 -WindowsFile ./Neutbo_Mail_Windows_0.8.5_x64.exe -AndroidFile ./Neutbo_Mail_0.2.11_ARM64.apk
```

不提供本地文件时，只核对链接和 Release 元数据。正式发布时还应从公开地址下载文件后传入脚本，确认两条 `LocalFileVerified` 都为 `True`。校验值不能替代代码签名。

回退时可先把官网下载链接恢复到上一对已验证文件，保留已发布的标签和安装包。已安装的 Android 应用需要用相同签名和更高构建号发布修正版，避免卸载造成草稿丢失。服务端单独回退到兼容版本。
