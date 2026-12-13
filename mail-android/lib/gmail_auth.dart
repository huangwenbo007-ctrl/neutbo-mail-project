import 'dart:io';

import 'mail_api.dart';

const gmailScope = 'https://mail.google.com/';

Future<String> gmailAuthorizedAddress(String accessToken) async {
  final client = HttpClient()
    ..connectionTimeout = const Duration(seconds: 10)
    ..findProxy = (_) => 'DIRECT';

  Future<String> fetch() async {
    final request = await client.getUrl(
      Uri.https('www.googleapis.com', '/oauth2/v3/userinfo'),
    );
    request.followRedirects = false;
    request.headers.set(HttpHeaders.authorizationHeader, 'Bearer $accessToken');
    final response = await request.close();
    if (response.statusCode != 200) {
      throw const MailError('Google 未返回可验证的邮箱地址。');
    }
    final profile = await readMailEnvelope(
      response,
      declaredLength: response.contentLength,
      maxBytes: 16384,
    );
    final email = profile['email'];
    if (profile['email_verified'] != true || email is! String) {
      throw const MailError('Google 未返回可验证的邮箱地址。');
    }
    return email.trim().toLowerCase();
  }

  try {
    return await fetch().timeout(
      const Duration(seconds: 18),
      onTimeout: () => throw const MailError('读取 Gmail 地址超时，请重试。'),
    );
  } on IOException {
    throw const MailError('无法安全连接 Google。');
  } finally {
    client.close(force: true);
  }
}
