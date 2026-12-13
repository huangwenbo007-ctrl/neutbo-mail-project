import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:neutbo_mail/mail_models.dart';
import 'package:neutbo_mail/outlook_auth.dart';

void main() {
  test('accepts only the active Outlook browser callback', () {
    final base = OutlookAuth.redirectUri;
    expect(
      OutlookAuth.callbackCode(
        Uri.parse('$base?state=active&code=example'),
        'active',
      ),
      'example',
    );
    for (final path in [
      '$base?state=other&code=example',
      '$base?state=active&state=active&code=example',
      '$base?state=active&code=example&code=duplicate',
      '$base?state=active&code=example&error=access_denied',
      'com.neutbo.mail://other/outlook?state=active&code=example',
    ]) {
      expect(
        () => OutlookAuth.callbackCode(Uri.parse(path), 'active'),
        throwsA(isA<MailError>()),
      );
    }
  });

  test('binds the mailbox claim to issuer, audience, nonce and validity', () {
    final claims = {
      'iss': 'https://login.microsoftonline.com/9188040d-6c67-4c5b-b112-36a304b66dad/v2.0',
      'aud': 'client',
      'nonce': 'nonce',
      'exp': DateTime.now().millisecondsSinceEpoch ~/ 1000 + 60,
      'preferred_username': 'Owner@outlook.com',
    };
    String fixture(Map<String, Object> data) {
      final payload = base64Url.encode(utf8.encode(jsonEncode(data)));
      return 'header.$payload.signature';
    }

    expect(
      OutlookAuth.mailboxAddress(fixture(claims), 'client', 'nonce'),
      'owner@outlook.com',
    );
    for (final update in [
      {'iss': 'https://wrong.example/'},
      {'aud': 'different'},
      {'nonce': 'old'},
      {'exp': 1},
    ]) {
      expect(
        OutlookAuth.mailboxAddress(
          fixture({...claims, ...update}),
          'client',
          'nonce',
        ),
        isNull,
      );
    }
  });
}
