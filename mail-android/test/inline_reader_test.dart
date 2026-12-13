import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:neutbo_mail/mail_models.dart';
import 'package:neutbo_mail/mail_store.dart';
import 'package:neutbo_mail/message_screen.dart';

void main() {
  testWidgets('opening an HTML email creates an inline reader automatically', (
    tester,
  ) async {
    final messenger = tester.binding.defaultBinaryMessenger;
    final calls = <MethodCall>[];
    messenger.setMockMethodCallHandler(SystemChannels.platform_views, (
      call,
    ) async {
      calls.add(call);
      return call.method == 'create' ? 0 : null;
    });
    messenger.setMockMethodCallHandler(
      const MethodChannel('com.neutbo.mail/reader/0'),
      (_) async => null,
    );
    final message = MailMessage.values(
      id: 7,
      subject: 'Verify your address',
      sender: 'Example Cloud',
      address: 'hello@example.com',
      time: '',
      body: 'Plain text version',
      htmlBody: '''
<table width="600"><tr><td><img src="https://images.example/banner.png">
<a href="https://signup.example/verify"><img src="https://images.example/button.png" alt="Verify email"></a>
</td></tr></table>''',
      unread: false,
    );
    await tester.pumpWidget(
      MaterialApp(
        home: MessageScreen(
          message: message,
          source: _FixtureMailbox(),
          senders: const [],
          store: MailStore(const AndroidMailDevice(), 'fixture'),
        ),
      ),
    );
    await tester.pumpAndSettle();
    final create = calls.singleWhere((call) => call.method == 'create');
    final document = const StandardMessageCodec().decodeMessage(
      ByteData.sublistView(create.arguments['params'] as Uint8List),
    ) as String;
    expect(document, contains('https://images.example/banner.png'));
    expect(document, contains('https://signup.example/verify'));
    expect(find.text('查看图文邮件'), findsNothing);
    expect(find.text('Plain text version'), findsNothing);
  }, variant: TargetPlatformVariant.only(TargetPlatform.android));
}

class _FixtureMailbox implements MailboxClient {
  @override
  Future<MailMessage> detail(MailMessage message) async => message;

  @override
  Future<List<MailAttachment>> attachments(MailMessage message) async => [];

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}
