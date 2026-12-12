import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:crypto/crypto.dart';

import 'mail_api.dart';

const outlookDefaultClientId = String.fromEnvironment(
  'NEUTBO_OUTLOOK_CLIENT_ID',
);

class OutlookDeviceCode {
  const OutlookDeviceCode(
    this.code,
    this.deviceCode,
    this.expires,
    this.interval,
  );
  final String code, deviceCode;
  final DateTime expires;
  final Duration interval;

  static final page = Uri.https('microsoft.com', '/devicelogin');
}

class OutlookToken {
  const OutlookToken(this.access, this.refresh, this.expiresIn);
  final String access, refresh;
  final int expiresIn;
}

class OutlookMailboxGrant {
  const OutlookMailboxGrant(this.address, this.token);
  final String address;
  final OutlookToken token;
}

class OutlookAuth {
  OutlookAuth(String value) : clientId = value.trim() {
    if (!RegExp(r'^[a-fA-F0-9]{8}(?:-[a-fA-F0-9]{4}){3}-[a-fA-F0-9]{12}$')
        .hasMatch(clientId)) {
      throw const MailError('请输入 Microsoft 应用的客户端 ID。');
    }
  }

  final String clientId;
  static const scope =
      'offline_access https://outlook.office.com/IMAP.AccessAsUser.All '
      'https://outlook.office.com/SMTP.Send';

  static const redirectUri = 'com.neutbo.mail://oauth/outlook';
  static const _authorizationScope = '$scope openid email profile';

  Future<OutlookMailboxGrant> authorize(Future<Uri?> Function(Uri) open) async {
    final random = Random.secure();
    String randomValue() => base64Url
        .encode(List.generate(32, (_) => random.nextInt(256)))
        .replaceAll('=', '');
    final verifier = randomValue();
    final state = randomValue();
    final nonce = randomValue();
    final challenge = base64Url
        .encode(sha256.convert(ascii.encode(verifier)).bytes)
        .replaceAll('=', '');
    final callback =
        await open(
          Uri.https(
            'login.microsoftonline.com',
            '/consumers/oauth2/v2.0/authorize',
            {
              'client_id': clientId,
              'redirect_uri': redirectUri,
              'response_type': 'code',
              'response_mode': 'query',
              'scope': _authorizationScope,
              'state': state,
              'nonce': nonce,
              'prompt': 'select_account',
              'code_challenge': challenge,
              'code_challenge_method': 'S256',
            },
          ),
        ).timeout(
          const Duration(minutes: 3),
          onTimeout: () => throw const MailError('Outlook 授权已超时，请重新连接。'),
        );
    final code = callbackCode(callback, state);
    final response = await _post('token', {
      'client_id': clientId,
      'grant_type': 'authorization_code',
      'redirect_uri': redirectUri,
      'scope': _authorizationScope,
      'code': code,
      'code_verifier': verifier,
    });
    final token = _token(response);
    final address = mailboxAddress(response['id_token'], clientId, nonce);
    if (address == null) throw const MailError('无法识别已授权的 Outlook 邮箱。');
    return OutlookMailboxGrant(address, token);
  }

  static String callbackCode(Uri? callback, String state) {
    if (callback == null) throw const MailError('已取消 Outlook 授权。');
    final fields = callback.queryParametersAll;
    final codes = fields['code'];
    if (callback.scheme != 'com.neutbo.mail' ||
        callback.authority != 'oauth' ||
        callback.path != '/outlook' ||
        callback.hasFragment ||
        fields['state']?.length != 1 ||
        fields['state']?.single != state ||
        fields.containsKey('error') ||
        codes?.length != 1 ||
        codes!.single.isEmpty ||
        codes.single.length > 4096) {
      throw const MailError('Outlook 授权未完成，请重新连接。');
    }
    return codes.single;
  }

  // The ID token is received directly from Microsoft's token endpoint over TLS.
  static String? mailboxAddress(Object? token, String clientId, String nonce) {
    if (token is! String || token.length > 32768) return null;
    final parts = token.split('.');
    if (parts.length != 3) return null;
    try {
      final claims = jsonDecode(
        utf8.decode(base64Url.decode(base64Url.normalize(parts[1]))),
      );
      if (claims is! Map<String, dynamic> ||
          claims['iss'] !=
              'https://login.microsoftonline.com/9188040d-6c67-4c5b-b112-36a304b66dad/v2.0' ||
          claims['aud'] != clientId ||
          claims['nonce'] != nonce ||
          claims['exp'] is! int ||
          (claims['exp'] as int) <=
              DateTime.now().millisecondsSinceEpoch ~/ 1000) {
        return null;
      }
      final address = claims['email'] ?? claims['preferred_username'];
      return address is String ? address.trim().toLowerCase() : null;
    } on FormatException {
      return null;
    }
  }

  Future<OutlookDeviceCode> begin() async {
    final data = await _post('devicecode', {
      'client_id': clientId,
      'scope': scope,
    });
    final code = data['user_code'];
    final deviceCode = data['device_code'];
    final seconds = data['expires_in'];
    final interval = data['interval'];
    if (code is! String ||
        !RegExp(r'^[A-Z0-9-]{4,16}$').hasMatch(code) ||
        deviceCode is! String ||
        deviceCode.isEmpty ||
        seconds is! int ||
        seconds <= 0) {
      throw const MailError('无法启动 Outlook 授权。请检查客户端 ID 和应用设置。');
    }
    final duration = Duration(seconds: seconds.clamp(1, 900).toInt());
    return OutlookDeviceCode(
      code,
      deviceCode,
      DateTime.now().add(duration),
      Duration(seconds: interval is int ? interval.clamp(5, 30).toInt() : 5),
    );
  }

  Future<OutlookToken> wait(
    OutlookDeviceCode code,
    Future<void> cancelled,
  ) async {
    var interval = code.interval;
    while (DateTime.now().isBefore(code.expires)) {
      await _withCancel(Future<void>.delayed(interval), cancelled);
      if (DateTime.now().isAfter(code.expires)) break;
      final data = await _withCancel(
        _post('token', {
          'client_id': clientId,
          'grant_type': 'urn:ietf:params:oauth:grant-type:device_code',
          'device_code': code.deviceCode,
        }),
        cancelled,
      );
      switch (data['error']) {
        case 'authorization_pending':
          continue;
        case 'slow_down':
          interval += const Duration(seconds: 5);
          continue;
        case 'authorization_declined':
        case 'access_denied':
          throw const MailError('已取消 Outlook 授权。');
        default:
          return _token(data);
      }
    }
    throw const MailError('Outlook 授权码已过期，请重新连接。');
  }

  Future<OutlookToken> refresh(String token) async => _token(
    await _post('token', {
      'client_id': clientId,
      'grant_type': 'refresh_token',
      'refresh_token': token,
      'scope': scope,
    }),
    previous: token,
  );

  static OutlookToken _token(Map<String, dynamic> data, {String? previous}) {
    final access = data['access_token'];
    final refresh = data['refresh_token'] ?? previous;
    final expires = data['expires_in'];
    if (access is! String ||
        access.isEmpty ||
        access.length > 16384 ||
        refresh is! String ||
        refresh.isEmpty ||
        refresh.length > 16384 ||
        expires is! int ||
        expires <= 0 ||
        RegExp(r'[\x00-\x20\x7f]').hasMatch(access + refresh)) {
      throw const MailError('Outlook 授权未完成或已过期，请重新授权。');
    }
    return OutlookToken(access, refresh, expires);
  }

  static Future<T> _withCancel<T>(Future<T> work, Future<void> cancelled) =>
      Future.any<T>([
        work,
        cancelled.then<T>((_) => throw const MailError('已取消授权。')),
      ]);

  static Future<Map<String, dynamic>> _post(
    String endpoint,
    Map<String, String> fields,
  ) async {
    final client = HttpClient()
      ..connectionTimeout = const Duration(seconds: 10)
      ..findProxy = (_) => 'DIRECT';

    Future<Map<String, dynamic>> request() async {
      final uri = Uri.https(
        'login.microsoftonline.com',
        '/consumers/oauth2/v2.0/$endpoint',
      );
      final req = await client.postUrl(uri);
      req.followRedirects = false;
      req.headers.contentType = ContentType(
        'application',
        'x-www-form-urlencoded',
      );
      req.headers.set('Accept', 'application/json');
      req.write(Uri(queryParameters: fields).query);
      final response = await req.close();
      if (response.statusCode != 200 && response.statusCode != 400) {
        throw const MailError('Microsoft 授权服务暂时不可用。');
      }
      return readMailEnvelope(
        response,
        declaredLength: response.contentLength,
        maxBytes: 65536,
      );
    }

    try {
      return await request().timeout(
        const Duration(seconds: 18),
        onTimeout: () => throw const MailError('Microsoft 授权请求超时。'),
      );
    } on IOException {
      throw const MailError('无法安全连接 Microsoft 授权服务。');
    } finally {
      client.close(force: true);
    }
  }
}
