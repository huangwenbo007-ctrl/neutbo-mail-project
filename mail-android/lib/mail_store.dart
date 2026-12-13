import 'dart:async';
import 'dart:convert';
import 'dart:math';

import 'package:crypto/crypto.dart';
import 'package:flutter/services.dart';

import 'mail_models.dart';

abstract interface class MailDevice {
  Future<Uint8List?> read(String key);
  Future<void> write(String key, Uint8List bytes);
  Future<void> remove(String key);
  Future<MailAttachment?> pick(String key, int limit);
  Future<bool> save(String name, Uint8List bytes);
  Future<void> openBrowser(Uri uri);
}

class AndroidMailDevice implements MailDevice {
  const AndroidMailDevice();
  static const _channel = MethodChannel('com.neutbo.mail/device');
  String _slot(String key) => sha256.convert(utf8.encode(key)).toString();

  @override
  Future<Uint8List?> read(String key) =>
      _channel.invokeMethod<Uint8List>('read', {'slot': _slot(key)});

  @override
  Future<void> write(String key, Uint8List bytes) => _channel
      .invokeMethod<void>('write', {'slot': _slot(key), 'bytes': bytes});

  @override
  Future<void> remove(String key) =>
      _channel.invokeMethod<void>('remove', {'slot': _slot(key)});

  @override
  Future<MailAttachment?> pick(String key, int limit) async {
    final file = await _channel.invokeMapMethod<String, Object?>(
      'pickDocument',
      {'slot': _slot(key), 'limit': limit},
    );
    if (file == null) return null;
    return MailAttachment(
      key,
      attachmentName(nonempty(file['name'], '附件')),
      attachmentType(nonempty(file['type'], '')),
      file['size']! as int,
    );
  }

  @override
  Future<bool> save(String name, Uint8List bytes) async {
    return await _channel.invokeMethod<bool>('saveDocument', {
          'name': attachmentName(name),
          'bytes': bytes,
        }) ??
        false;
  }

  @override
  Future<void> openBrowser(Uri uri) =>
      _channel.invokeMethod<void>('openBrowser', {'url': uri.toString()});

  Future<String?> translateMail(String text) =>
      _channel.invokeMethod<String>('translateMail', {'text': text});

  Future<Uri?> authorizeOutlook(Uri uri) async {
    final callback = await _channel.invokeMethod<String>('authorizeOutlook', {
      'url': uri.toString(),
    });
    return callback == null ? null : Uri.tryParse(callback);
  }

  Future<void> cancelOutlook() => _channel.invokeMethod<void>('cancelOutlook');

  Future<String> gmailAccessToken({
    String? address,
    bool interactive = false,
  }) async {
    try {
      final token = await _channel.invokeMethod<String>('authorizeGmail', {
        'address': address,
        'interactive': interactive,
      });
      if (token != null &&
          token.isNotEmpty &&
          token.length <= 16384 &&
          !RegExp(r'[\x00-\x20\x7f]').hasMatch(token)) {
        return token;
      }
    } on PlatformException {
      // Provider and device failures have the same recovery action.
    }
    throw const MailError('无法完成 Google 授权。请检查 Google Play 服务或选择应用专用密码。');
  }
}

class MemoryMailDevice implements MailDevice {
  final Map<String, Uint8List> _data = {};
  @override
  Future<Uint8List?> read(String key) async => _data[key];
  @override
  Future<void> write(String key, Uint8List bytes) async => _data[key] = bytes;
  @override
  Future<void> remove(String key) async => _data.remove(key);
  @override
  Future<MailAttachment?> pick(String key, int limit) async => null;
  @override
  Future<bool> save(String name, Uint8List bytes) async => false;
  @override
  Future<void> openBrowser(Uri uri) async {
    throw const MailError('此环境无法打开系统浏览器。');
  }
}

String mailLocalId() {
  final random = Random.secure();
  return List.generate(
    16,
    (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0'),
  ).join();
}

extension LocalDraftSearch on Iterable<MailDraft> {
  List<MailDraft> matchingDrafts({
    required String? mailbox,
    required String text,
  }) {
    final query = text.trim().toLowerCase();
    bool matches(String value) => value.toLowerCase().contains(query);
    return where((draft) {
      if (mailbox != null && draft.mailbox != mailbox) return false;
      return query.isEmpty ||
          matches(nonempty(draft.subject, '（无主题）')) ||
          matches(draft.to) ||
          matches(draft.cc) ||
          matches(draft.bcc) ||
          matches(draft.body) ||
          draft.attachments.any((file) => matches(file.name));
    }).toList();
  }
}

class MailDraft {
  MailDraft({
    String? id,
    required this.mailbox,
    this.to = '',
    this.cc = '',
    this.bcc = '',
    this.subject = '',
    this.body = '',
    this.replyId = 0,
    this.sendType = '',
    this.inReplyTo,
    this.attachments = const [],
    this.pendingSend = false,
    DateTime? updatedAt,
  }) : id = id ?? mailLocalId(),
       updatedAt = updatedAt ?? DateTime.now();

  final String id, mailbox, to, cc, bcc, subject, body, sendType;
  final int replyId;
  final String? inReplyTo;
  final List<MailAttachment> attachments;
  final bool pendingSend;
  final DateTime updatedAt;

  bool get hasContent =>
      [to, cc, bcc, subject, body].any((value) => value.trim().isNotEmpty) ||
      attachments.isNotEmpty;

  Map<String, Object?> toJson() => {
    'id': id,
    'mailbox': mailbox,
    'to': to,
    'cc': cc,
    'bcc': bcc,
    'subject': subject,
    'body': body,
    'replyId': replyId,
    'sendType': sendType,
    'inReplyTo': inReplyTo,
    'pendingSend': pendingSend,
    'updatedAt': updatedAt.toIso8601String(),
    'attachments': attachments
        .map(
          (file) => {
            'id': file.id,
            'name': file.name,
            'type': file.type,
            'size': file.size,
          },
        )
        .toList(),
  };

  factory MailDraft.fromJson(Map<String, dynamic> row) {
    return MailDraft(
      id: row['id'] as String,
      mailbox: row['mailbox'] as String,
      to: row['to'] as String,
      cc: row['cc'] as String,
      bcc: row['bcc'] as String,
      subject: row['subject'] as String,
      body: row['body'] as String,
      replyId: row['replyId'] as int,
      sendType: row['sendType'] as String,
      inReplyTo: row['inReplyTo'] as String?,
      pendingSend: row['pendingSend'] == true,
      updatedAt: DateTime.tryParse(nonempty(row['updatedAt'], '')),
      attachments: (row['attachments'] as List)
          .whereType<Map<String, dynamic>>()
          .map(
            (file) => MailAttachment(
              file['id'] as String,
              file['name'] as String,
              file['type'] as String,
              file['size'] as int,
            ),
          )
          .toList(),
    );
  }

  factory MailDraft.reply(
    String mailbox,
    String from,
    MailMessage message, {
    required bool all,
    required bool forward,
    Iterable<String> ownAddresses = const [],
  }) {
    final own = {
      from.toLowerCase(),
      ...ownAddresses.map((value) => value.toLowerCase()),
    };
    final targets = message.sent
        ? message.to
        : message.replyTo.isNotEmpty
        ? message.replyTo
        : [message.address];
    final alreadyIncluded = {...own};
    final to = targets
        .where(
          (address) =>
              validMailAddress(address) &&
              alreadyIncluded.add(address.toLowerCase()),
        )
        .toList();
    final cc = all
        ? [...message.to, ...message.cc]
              .where(
                (address) =>
                    validMailAddress(address) &&
                    alreadyIncluded.add(address.toLowerCase()),
              )
              .toList()
        : <String>[];
    final prefix = forward ? 'Fwd:' : 'Re:';
    final subject =
        message.subject.toLowerCase().startsWith(prefix.toLowerCase())
        ? message.subject
        : '$prefix ${message.subject}';
    final quote = message.plainBody
        .trim()
        .split('\n')
        .map((line) => '> $line')
        .join('\n');
    final quoted =
        '\n\n${message.time} ${message.sender} <${message.address}> 写道：\n$quote';
    return MailDraft(
      mailbox: mailbox,
      to: forward ? '' : to.join(', '),
      cc: forward ? '' : cc.join(', '),
      subject: String.fromCharCodes(subject.runes.take(200)),
      body: String.fromCharCodes(quoted.runes.take(maxDraftBodyLength ~/ 2)),
      replyId: message.external == null ? message.id : 0,
      sendType: forward ? 'forward' : 'reply',
      inReplyTo: forward ? null : message.messageId,
    );
  }
}

class MailStore {
  MailStore(this.device, this.namespace);
  final MailDevice device;
  final String namespace;
  Future<void> _writes = Future.value();

  String _key(String entry) => '$namespace:$entry';

  Future<Object?> json(String entry) async {
    final bytes = await device.read(_key(entry));
    return bytes == null ? null : jsonDecode(utf8.decode(bytes));
  }

  Future<void> put(String entry, Object? value) => device.write(
    _key(entry),
    Uint8List.fromList(utf8.encode(jsonEncode(value))),
  );

  Future<void> remove(String entry) => device.remove(_key(entry));

  Future<List<MailDraft>> drafts() async {
    final data = await json('drafts');
    if (data is! List) return [];
    return data
        .whereType<Map<String, dynamic>>()
        .map(MailDraft.fromJson)
        .toList()
      ..sort((a, b) => b.updatedAt.compareTo(a.updatedAt));
  }

  Future<void> saveDraft(MailDraft draft) => _serial(() async {
    final list = await drafts();
    final existing = list.where((item) => item.id == draft.id).firstOrNull;
    list.removeWhere((item) => item.id == draft.id);
    if (draft.hasContent || draft.pendingSend) list.insert(0, draft);
    if (list.length > 40) throw const MailError('草稿已满，请先删除一些旧草稿。');
    await put('drafts', list.map((item) => item.toJson()).toList());
    await _discardFiles(existing, draft.attachments);
  });

  Future<void> deleteDraft(MailDraft draft) => _serial(() async {
    final list = await drafts();
    final existing = list.where((item) => item.id == draft.id).firstOrNull;
    list.removeWhere((item) => item.id == draft.id);
    await put('drafts', list.map((item) => item.toJson()).toList());
    await _discardFiles(existing, const []);
  });

  Future<void> _discardFiles(
    MailDraft? previous,
    List<MailAttachment> keep,
  ) async {
    if (previous == null) return;
    final retained = keep.map((file) => file.id).toSet();
    for (final file in previous.attachments) {
      if (!retained.contains(file.id)) await device.remove(file.id);
    }
  }

  Future<void> _serial(Future<void> Function() write) {
    final work = _writes.then((_) => write());
    _writes = work.then<void>((_) {}, onError: (Object _) {});
    return work;
  }

  Future<MailAttachment?> pickFile(int remaining) =>
      device.pick(_key('file:${mailLocalId()}'), remaining);

  Future<MailAttachment> copyFile(MailAttachment file, Uint8List bytes) async {
    if (bytes.isEmpty || bytes.length > maxAttachmentBytes) {
      throw const MailError('附件为空或超过 18 MB。');
    }
    final key = _key('file:${mailLocalId()}');
    await device.write(key, bytes);
    return MailAttachment(key, file.name, file.type, bytes.length);
  }

  Future<OutgoingAttachment> readFile(MailAttachment file) async {
    if (!file.id.startsWith(_key('file:'))) throw const MailError('附件不属于当前账号。');
    final bytes = await device.read(file.id);
    if (bytes == null || bytes.length != file.size || bytes.isEmpty) {
      throw MailError('附件「${file.name}」已不可用，请重新添加。');
    }
    return OutgoingAttachment(file.name, file.type, bytes);
  }
}
