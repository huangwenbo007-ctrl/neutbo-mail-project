// ignore_for_file: deprecated_member_use
import 'dart:async';

import 'package:flutter/foundation.dart' show defaultTargetPlatform;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import 'compose_screen.dart';
import 'inline_mail_body.dart';
import 'mail_api.dart' show NeutboMailbox;
import 'mail_html.dart';
import 'mail_models.dart';
import 'mail_store.dart';
import 'mail_theme.dart';

class MessageScreen extends StatefulWidget {
  const MessageScreen({
    super.key,
    required this.message,
    required this.source,
    required this.senders,
    required this.store,
  });
  final MailMessage message;
  final MailboxClient source;
  final List<MailboxClient> senders;
  final MailStore store;

  @override
  State<MessageScreen> createState() => _MessageScreenState();
}

class _MessageScreenState extends State<MessageScreen> {
  MailMessage? mail;
  List<MailAttachment> attachments = [];
  String? error, attachmentError;
  String? translation, translatedSource;
  bool translating = false, showTranslation = false;

  String? get visibleTranslation =>
      showTranslation && translatedSource == current.plainBody
      ? translation
      : null;
  bool loading = true, actionBusy = false, markingRead = false;
  String? formattedDocument;
  bool formattedFailed = false;

  @override
  void initState() {
    super.initState();
    unawaited(_load());
  }

  MailMessage get current => mail ?? widget.message;
  bool attachmentsLoading = false;
  bool get canForward =>
      !actionBusy && !attachmentsLoading && attachmentError == null;

  void _notice(String message) {
    if (mounted) {
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text(message)));
    }
  }

  Future<void> _translate(AndroidMailDevice device) async {
    final source = current.plainBody;
    if (translatedSource == source && translation != null) {
      setState(() => showTranslation = !showTranslation);
      return;
    }
    if (source.length > 24000) {
      _notice('正文超过 24,000 字，暂时无法整封翻译。');
      return;
    }
    setState(() => translating = true);
    try {
      final result = await device.translateMail(source.trim());
      if (!mounted || current.plainBody != source) return;
      if (result == null) {
        _notice('邮件正文已经是中文。');
        return;
      }
      setState(() {
        translation = result;
        translatedSource = source;
        showTranslation = true;
      });
    } on PlatformException catch (failure) {
      _notice(failure.message ?? '暂时无法翻译，请稍后重试。');
    } finally {
      if (mounted) setState(() => translating = false);
    }
  }

  Future<void> _load() async {
    setState(() {
      loading = true;
      error = null;
    });
    try {
      final item = await widget.source.detail(widget.message);
      if (!mounted) return;
      final source = widget.source;
      String? document;
      if (widget.store.device is AndroidMailDevice &&
          defaultTargetPlatform == TargetPlatform.android &&
          item.htmlBody.trim().isNotEmpty &&
          item.htmlBody.length <= 1500000) {
        final html = prepareMailHtml(
          item.htmlBody,
          attachmentOrigin: source is NeutboMailbox ? source.api.server : null,
        );
        if (html.length <= 1500000) document = html;
      }
      setState(() {
        mail = item;
        formattedDocument = document;
        formattedFailed = false;
        loading = false;
        markingRead = item.unread && !item.sent;
      });
      unawaited(_attachments());
      if (markingRead) unawaited(_markReadOnOpen(item));
    } catch (failure) {
      if (mounted) {
        setState(() {
          loading = false;
          error = failure is MailError ? failure.message : '无法读取邮件，请重试。';
        });
      }
    }
  }

  Future<void> _markReadOnOpen(MailMessage item) async {
    try {
      await widget.source.markRead(item, true);
      item.unread = false;
      widget.message.unread = false;
    } catch (_) {
      // A failed flag update must not block the body or attachments.
    } finally {
      if (mounted) setState(() => markingRead = false);
    }
  }

  Future<void> _attachments() async {
    if (attachmentsLoading) return;
    setState(() => attachmentsLoading = true);
    try {
      final items = await widget.source.attachments(current);
      if (mounted) {
        setState(() {
          attachments = items;
          attachmentError = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => attachmentError = '附件列表暂时不可用。');
    } finally {
      if (mounted) setState(() => attachmentsLoading = false);
    }
  }

  Future<void> _action(Future<void> Function() run) async {
    if (actionBusy) return;
    setState(() => actionBusy = true);
    try {
      await run();
    } catch (failure) {
      _notice(failure is MailError ? failure.message : '操作未完成，请重试。');
    } finally {
      if (mounted) setState(() => actionBusy = false);
    }
  }

  Future<void> _delete() async {
    final approved = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('删除这封邮件？'),
        content: const Text('删除会同步到此邮箱服务。'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('取消'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('删除'),
          ),
        ],
      ),
    );
    if (!mounted || approved != true) return;
    await _action(() async {
      await widget.source.delete(current);
      if (mounted) Navigator.of(context).pop(true);
    });
  }

  Future<void> _compose({bool all = false, bool forward = false}) async {
    if (actionBusy || mail == null || forward && !canForward) return;
    final accountKey = current.accountId > 0
        ? 'neutbo:${current.accountId}'
        : widget.source.key;
    final sender =
        widget.senders.where((item) => item.key == accountKey).firstOrNull ??
        widget.source;
    var draft = MailDraft.reply(
      sender.key,
      sender.address,
      current,
      all: all,
      forward: forward,
      ownAddresses: widget.senders
          .where(
            (item) =>
                item.key.startsWith('neutbo:') ==
                sender.key.startsWith('neutbo:'),
          )
          .map((item) => item.address),
    );
    if (forward && attachments.isNotEmpty) {
      await _action(() async {
        final copied = <MailAttachment>[];
        var remaining = maxAttachmentBytes;
        var skipped = false;
        for (final file in attachments) {
          if (copied.length >= maxAttachmentCount || file.size > remaining) {
            skipped = true;
            continue;
          }
          try {
            final bytes = await widget.source.download(current, file);
            if (bytes.isEmpty || bytes.length > remaining) {
              skipped = true;
              continue;
            }
            copied.add(await widget.store.copyFile(file, bytes));
            remaining -= bytes.length;
          } on Exception {
            skipped = true;
          }
        }
        draft = MailDraft(
          id: draft.id,
          mailbox: draft.mailbox,
          subject: draft.subject,
          body: draft.body,
          replyId: draft.replyId,
          sendType: draft.sendType,
          attachments: copied,
        );
        await widget.store.saveDraft(draft);
        if (skipped) _notice('部分附件未能转发，请在写信页重新添加。');
      });
    }
    if (!mounted) return;
    final result = await Navigator.of(context).push<ComposeResult>(
      MaterialPageRoute(
        builder: (_) => ComposeScreen(
          store: widget.store,
          mailboxes: widget.senders,
          draft: draft,
        ),
      ),
    );
    if (!mounted) return;
    if (result == ComposeResult.sent) _notice('邮件已提交发送');
    if (result == ComposeResult.expired) Navigator.of(context).pop(true);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final item = current;
    final device = widget.store.device;
    final translated = visibleTranslation;
    final document = formattedDocument;
    final showFormatted =
        document != null && !formattedFailed && translated == null;
    return Scaffold(
      appBar: AppBar(
        title: const Text('邮件'),
        actions: [
          if (device is AndroidMailDevice &&
              !loading &&
              error == null &&
              item.plainBody.trim().isNotEmpty)
            IconButton(
              tooltip: translated == null ? '翻译成中文' : '查看原文',
              icon: const Icon(Icons.translate),
              onPressed: translating ? null : () => _translate(device),
            ),
          IconButton(
            tooltip: item.starred ? '取消星标' : '加星标',
            icon: Icon(item.starred ? Icons.star : Icons.star_border),
            onPressed: actionBusy || loading
                ? null
                : () => _action(() async {
                    await widget.source.setStar(item, !item.starred);
                    item.starred = !item.starred;
                    widget.message.starred = item.starred;
                  }),
          ),
          PopupMenuButton<String>(
            tooltip: '邮件操作',
            enabled: !actionBusy && !loading,
            onSelected: (value) {
              if (value == 'delete') {
                unawaited(_delete());
              } else if (value == 'read') {
                unawaited(
                  _action(() async {
                    final read = item.unread;
                    await widget.source.markRead(item, read);
                    item.unread = !read;
                    widget.message.unread = !read;
                  }),
                );
              } else {
                unawaited(
                  _compose(all: value == 'all', forward: value == 'forward'),
                );
              }
            },
            itemBuilder: (_) => [
              if (!item.sent)
                PopupMenuItem(
                  value: 'read',
                  enabled: !markingRead,
                  child: Text(item.unread ? '标为已读' : '标为未读'),
                ),
              const PopupMenuItem(value: 'all', child: Text('回复全部')),
              PopupMenuItem(
                value: 'forward',
                enabled: canForward,
                child: const Text('转发'),
              ),
              const PopupMenuItem(value: 'delete', child: Text('删除')),
            ],
          ),
        ],
      ),
      body: loading
          ? const Center(child: CircularProgressIndicator())
          : error != null
          ? Center(
              child: Padding(
                padding: const EdgeInsets.all(24),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(error!),
                    TextButton(onPressed: _load, child: const Text('重试')),
                  ],
                ),
              ),
            )
          : SafeArea(
              top: false,
              child: Padding(
                padding: const EdgeInsets.fromLTRB(14, 10, 14, 8),
                child: MailPane(
                  child: ListView(
                    padding: const EdgeInsets.fromLTRB(18, 16, 18, 24),
                    children: [
                      Text(
                        item.subject,
                        style: theme.textTheme.headlineSmall?.copyWith(
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                      const SizedBox(height: 14),
                      Text(item.sender, style: theme.textTheme.titleMedium),
                      if (item.address.isNotEmpty &&
                          item.address != item.sender)
                        SelectableText(
                          item.address,
                          style: theme.textTheme.bodySmall,
                        ),
                      if (item.to.isNotEmpty)
                        Text(
                          '收件人  ${item.to.join(', ')}',
                          style: theme.textTheme.bodySmall,
                        ),
                      if (item.cc.isNotEmpty)
                        Text(
                          '抄送  ${item.cc.join(', ')}',
                          style: theme.textTheme.bodySmall,
                        ),
                      if (item.time.isNotEmpty)
                        Text(item.time, style: theme.textTheme.bodySmall),
                      const SizedBox(height: 12),
                      const Divider(),
                      const SizedBox(height: 12),
                      if (translating) ...[
                        const LinearProgressIndicator(),
                        const Text('正在翻译…首次使用需要下载语言包。'),
                      ],
                      if (translated != null)
                        Padding(
                          padding: const EdgeInsets.only(bottom: 8),
                          child: Text(
                            '中文译文',
                            style: theme.textTheme.labelLarge,
                          ),
                        ),
                      if (showFormatted)
                        InlineMailBody(
                          key: ObjectKey(document),
                          document: document,
                          onFailure: () =>
                              setState(() => formattedFailed = true),
                        )
                      else
                        SelectableText(
                          translated ??
                              nonempty(item.plainBody, '（这封邮件没有可显示的正文）'),
                          style: theme.textTheme.bodyLarge?.copyWith(
                            height: 1.55,
                          ),
                        ),
                      if (!showFormatted)
                        for (final link in item.links)
                          ListTile(
                            contentPadding: EdgeInsets.zero,
                            leading: const Icon(Icons.open_in_new),
                            title: Text(
                              link.label,
                              maxLines: 2,
                              overflow: TextOverflow.ellipsis,
                            ),
                            subtitle: Text(link.uri.host),
                            onTap: actionBusy
                                ? null
                                : () => unawaited(
                                    _action(
                                      () => widget.store.device.openBrowser(
                                        link.uri,
                                      ),
                                    ),
                                  ),
                          ),
                      if (attachmentsLoading) const LinearProgressIndicator(),
                      if (attachmentError != null)
                        TextButton(
                          onPressed: _attachments,
                          child: const Text('重新加载附件'),
                        ),
                      if (attachments.isNotEmpty) ...[
                        const SizedBox(height: 14),
                        Text(
                          '附件 · ${attachments.length}',
                          style: theme.textTheme.titleSmall,
                        ),
                        for (final file in attachments)
                          ListTile(
                            contentPadding: EdgeInsets.zero,
                            leading: const Icon(Icons.attach_file),
                            title: Text(
                              file.name,
                              maxLines: 2,
                              overflow: TextOverflow.ellipsis,
                            ),
                            subtitle: file.size > 0
                                ? Text('${(file.size / 1024).ceil()} KB')
                                : null,
                            trailing: IconButton(
                              tooltip: '保存附件',
                              icon: const Icon(Icons.download_outlined),
                              onPressed: actionBusy
                                  ? null
                                  : () => _action(() async {
                                      final data = await widget.source.download(
                                        item,
                                        file,
                                      );
                                      if (mounted &&
                                          await widget.store.device.save(
                                            file.name,
                                            data,
                                          )) {
                                        _notice('附件已保存');
                                      }
                                    }),
                            ),
                          ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
      bottomNavigationBar: mail == null
          ? null
          : SafeArea(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(16, 8, 16, 10),
                child: Wrap(
                  spacing: 8,
                  runSpacing: 6,
                  children: [
                    FilledButton.tonalIcon(
                      onPressed: actionBusy ? null : () => _compose(),
                      icon: const Icon(Icons.reply),
                      label: const Text('回复'),
                    ),
                    OutlinedButton.icon(
                      onPressed: actionBusy ? null : () => _compose(all: true),
                      icon: const Icon(Icons.reply_all),
                      label: const Text('回复全部'),
                    ),
                    OutlinedButton.icon(
                      onPressed: canForward
                          ? () => _compose(forward: true)
                          : null,
                      icon: const Icon(Icons.forward),
                      label: const Text('转发'),
                    ),
                  ],
                ),
              ),
            ),
    );
  }
}
