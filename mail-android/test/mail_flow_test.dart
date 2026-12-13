import 'dart:async';

// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:neutbo_mail/mail_api.dart';
import 'package:neutbo_mail/main.dart';
import 'package:neutbo_mail/mail_store.dart';

void main() {
  testWidgets('登录、获取收件箱、读信、取消发信、确认发信、退出', (tester) async {
    var sent = 0;
    var attachmentRequests = 0;
    final attachmentResponse = Completer<Map<String, dynamic>>();
    final readResponse = Completer<Map<String, dynamic>>();
    final device = _RecordingDevice();
    final api = MailApi(
      transport: (method, uri, auth, data) async {
        expect(uri.scheme, 'https');
        expect(uri.host, 'mail.neutbo.com');
        switch (uri.path) {
          case '/api/login':
            expect(method, 'POST');
            expect(auth, isNull);
            expect(data, {
              'email': 'demo@example.com',
              'password': 'test-only',
            });
            return {
              'code': 200,
              'data': {'token': 'example-session'},
            };
          case '/api/my/loginUserInfo':
            expect(auth, 'example-session');
            return {
              'code': 200,
              'data': {
                'account': {
                  'accountId': 7,
                  'email': 'demo@example.com',
                  'name': '演示',
                  'allReceive': 1,
                },
              },
            };
          case '/api/account/list':
          case '/api/my/external-mailboxes':
            return {'code': 200, 'data': <Object>[]};
          case '/api/email/attList':
            attachmentRequests++;
            return attachmentResponse.future;
          case '/api/email/read':
            return readResponse.future;
          case '/api/logout':
            return {'code': 200};
          case '/api/email/list':
            expect(auth, 'example-session');
            expect(uri.queryParameters['accountId'], '7');
            expect(
              uri.queryParameters['full'],
              uri.queryParameters['emailId'] == '0' ? '0' : '1',
            );
            return {
              'code': 200,
              'data': {
                'list': [
                  {
                    'emailId': 21,
                    'subject': '欢迎使用',
                    'sendEmail': 'hello@example.com',
                    'text': '这是一封测试邮件',
                    'listText': '欢迎',
                    'content':
                        '<a href="https://verify.example/confirm?a=1&amp;b=2">'
                        '<img alt="验证邮箱" src="https://images.example/button.png"></a>'
                        '<a href="javascript:alert(1)">危险链接</a>',
                    'unread': 0,
                  },
                ],
              },
            };
          case '/api/email/send':
            expect(method, 'POST');
            expect(auth, 'example-session');
            expect(data?['receiveEmail'], ['test@example.com']);
            expect(data?['text'], '测试 <内容>');
            expect(data?['content'], '<div>测试 &lt;内容&gt;</div>');
            sent++;
            return {'code': 200};
          default:
            throw StateError(uri.path);
        }
      },
    );
    await tester.pumpWidget(NeutboMailApp(api: api, device: device));
    await tester.pumpAndSettle();
    await tester.enterText(
      find.byType(TextFormField).at(0),
      'demo@example.com',
    );
    await tester.enterText(find.byType(TextFormField).at(1), 'test-only');
    await tester.tap(find.text('登录'));
    await tester.pumpAndSettle();
    expect(find.text('收件箱'), findsOneWidget);
    await tester.tap(find.byTooltip('外部邮箱'));
    await tester.pumpAndSettle();
    for (final (label, host) in [
      ('QQ 邮箱', 'mail.qq.com'),
      ('163 邮箱', 'mail.163.com'),
      ('Outlook.com', 'outlook.live.com'),
    ]) {
      device.opened = null;
      await tester.tap(find.widgetWithText(OutlinedButton, label));
      await tester.pumpAndSettle();
      expect(device.opened?.scheme, 'https');
      expect(device.opened?.host, host);
      await tester.pageBack();
      await tester.pumpAndSettle();
    }
    await tester.pageBack();
    await tester.pumpAndSettle();
    await tester.tap(find.text('欢迎使用'));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));
    expect(find.text('这是一封测试邮件'), findsOneWidget);
    expect(attachmentRequests, 1);
    final forward = find.widgetWithText(OutlinedButton, '转发');
    expect(tester.widget<OutlinedButton>(forward).onPressed, isNull);
    attachmentResponse.complete({'code': 200, 'data': <Object>[]});
    await tester.pumpAndSettle();
    expect(tester.widget<OutlinedButton>(forward).onPressed, isNotNull);
    expect(find.text('危险链接'), findsNothing);
    await tester.ensureVisible(find.text('验证邮箱'));
    await tester.tap(find.text('验证邮箱'));
    expect(device.opened?.toString(), 'https://verify.example/confirm?a=1&b=2');
    readResponse.complete({'code': 200});
    await tester.pumpAndSettle();
    await tester.pageBack();
    await tester.pumpAndSettle();
    await tester.tap(find.text('写邮件'));
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField).at(0), 'test@example.com');
    await tester.enterText(find.byType(TextField).at(1), '主题');
    await tester.enterText(find.byType(TextField).at(2), '测试 <内容>');
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await tester.ensureVisible(find.text('发送'));
    await tester.tap(find.text('发送'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('取消'));
    await tester.pumpAndSettle();
    expect(sent, 0);
    await tester.tap(find.text('发送'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('确认发送'));
    await tester.pumpAndSettle();
    expect(sent, 1);
    expect(find.text('邮件已提交发送'), findsOneWidget);
    await tester.tap(find.byTooltip('退出登录'));
    await tester.pumpAndSettle();
    expect(find.text('登录'), findsOneWidget);
  });

  test('拒绝无效收件人，且失效会话不会继续发送令牌', () async {
    final seen = <String?>[];
    final api = MailApi(
      transport: (method, uri, auth, data) async {
        seen.add(auth);
        if (uri.path == '/api/login') {
          return {
            'code': 200,
            'data': {'token': 'session'},
          };
        }
        if (uri.path == '/api/my/loginUserInfo') {
          return {
            'code': 200,
            'data': {
              'account': {'accountId': 1, 'email': 'demo@example.com'},
            },
          };
        }
        return {'code': 401, 'message': '登录已过期'};
      },
    );
    final account = await api.signIn('demo@example.com', 'test-only');
    await expectLater(
      api.send(account, 'a@example.com,b@example.com', '主题', '正文'),
      throwsA(isA<MailError>()),
    );
    expect(seen, [null, 'session']);
    await expectLater(api.inbox(account), throwsA(isA<MailError>()));
    await expectLater(api.inbox(account), throwsA(isA<MailError>()));
    expect(seen, [null, 'session', 'session']);
  });
}

class _RecordingDevice extends MemoryMailDevice {
  Uri? opened;

  @override
  Future<void> openBrowser(Uri uri) async {
    opened = uri;
  }
}
