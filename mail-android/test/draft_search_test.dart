// ignore_for_file: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:neutbo_mail/mail_api.dart';
import 'package:neutbo_mail/mail_store.dart';
import 'package:neutbo_mail/mailbox_screen.dart';

void main() {
  Future<List<Uri>> openDrafts(
    WidgetTester tester, {
    bool changeAliases = false,
  }) async {
    final requests = <Uri>[];
    var aliasRefreshes = 0;
    var linkRefreshes = 0;
    final api = MailApi(
      transport: (method, uri, auth, data) async {
        requests.add(uri);
        if (changeAliases &&
            uri.path == '/api/account/list' &&
            aliasRefreshes++ == 0) {
          return {
            'code': 200,
            'data': [
              {'accountId': 5, 'email': 'alias@example.test'},
            ],
          };
        }
        if (changeAliases &&
            uri.path == '/api/my/external-mailboxes' &&
            linkRefreshes++ == 0) {
          return {'code': 503, 'message': 'fixture'};
        }
        return switch (uri.path) {
          '/api/login' => {
            'code': 200,
            'data': {'token': 'fake-test-session'},
          },
          '/api/my/loginUserInfo' => {
            'code': 200,
            'data': {
              'account': {'accountId': 4, 'email': 'writer@example.test'},
            },
          },
          '/api/account/list' ||
          '/api/my/external-mailboxes' => {'code': 200, 'data': <Object>[]},
          '/api/email/list' => {
            'code': 200,
            'data': {'list': <Object>[]},
          },
          _ => throw StateError('Unexpected fixture request'),
        };
      },
    );
    final primary = await api.signIn('writer@example.test', 'test-only');
    final store = MailStore(MemoryMailDevice(), 'fixture:4');
    await store.saveDraft(
      MailDraft(
        mailbox: 'neutbo:4',
        subject: 'Quarterly',
        to: 'team@example.test',
        cc: 'copy@example.test',
        bcc: 'private@example.test',
        body: 'local-only',
        attachments: const [
          MailAttachment('opaque-file-id', '预算.PDF', 'application/pdf', 20),
        ],
      ),
    );
    await store.saveDraft(MailDraft(mailbox: 'neutbo:4', body: '备用'));
    await tester.pumpWidget(
      MaterialApp(
        home: MailboxScreen(
          api: api,
          primary: primary,
          store: store,
          onLogout: ({required expired}) async {},
        ),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('草稿'));
    await tester.pumpAndSettle();
    expect(find.text('Quarterly'), findsOneWidget);
    requests.clear();
    return requests;
  }

  Future<void> search(WidgetTester tester, String word) async {
    await tester.enterText(find.byType(TextField), word);
    await tester.testTextInput.receiveAction(TextInputAction.search);
    await tester.pumpAndSettle();
  }

  testWidgets('离开本机草稿时清空本地关键词，收件箱请求不含草稿查询', (tester) async {
    final requests = await openDrafts(tester);
    await search(tester, 'local-only');
    expect(requests, isEmpty);
    await tester.tap(find.text('收件箱'));
    await tester.pumpAndSettle();
    expect(requests.any((uri) => uri.path == '/api/email/list'), isTrue);
    expect(
      requests.any((uri) => uri.toString().contains('local-only')),
      isFalse,
    );
    expect(
      tester.widget<TextField>(find.byType(TextField)).controller!.text,
      isEmpty,
    );
  });

  testWidgets('草稿按地址、正文和附件名查找，可清除，不按附件标识查找', (tester) async {
    final requests = await openDrafts(tester);
    for (final word in [
      '预算.pdf',
      'COPY@',
      'private@',
      'team@',
      'local-only',
      '  quarterly  ',
    ]) {
      await search(tester, word);
      expect(find.text('Quarterly'), findsOneWidget, reason: word);
      expect(find.text('（无主题）'), findsNothing);
    }
    await search(tester, 'opaque-file-id');
    expect(find.text('没有匹配的草稿'), findsOneWidget);
    await search(tester, '无主题');
    expect(find.text('（无主题）'), findsOneWidget);
    expect(find.byTooltip('搜索范围'), findsNothing);
    await tester.tap(find.byTooltip('清除搜索'));
    await tester.pumpAndSettle();
    expect(find.text('（无主题）'), findsOneWidget);
    expect(find.text('Quarterly'), findsOneWidget);
    expect(requests, isEmpty);
  });

  testWidgets('切换账号时清空未提交的本地搜索，只显示所选邮箱的草稿', (tester) async {
    final requests = await openDrafts(tester, changeAliases: true);
    await tester.enterText(find.byType(TextField), 'local-only');
    await tester.pumpAndSettle();
    expect(find.text('（无主题）'), findsNothing);
    await tester.tap(find.text('全部账号'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('alias@example.test'));
    await tester.pumpAndSettle();
    expect(
      tester.widget<TextField>(find.byType(TextField)).controller!.text,
      isEmpty,
    );
    expect(find.text('Quarterly'), findsNothing);
    expect(find.text('暂无草稿'), findsOneWidget);
    expect(requests, isEmpty);
  });

  testWidgets('选中的别名消失时，原搜索词不会扩大到全部账号', (tester) async {
    final requests = await openDrafts(tester, changeAliases: true);
    await tester.tap(find.text('收件箱'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('全部账号'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('alias@example.test'));
    await tester.pumpAndSettle();
    await search(tester, 'only-for-alias');
    expect(requests.last.queryParameters['text'], 'only-for-alias');
    expect(requests.last.queryParameters['accountId'], '5');
    requests.clear();
    await tester.tap(find.textContaining('点此重试'));
    await tester.pumpAndSettle();
    expect(find.text('全部账号'), findsOneWidget);
    final inbox = requests.singleWhere((uri) => uri.path == '/api/email/list');
    expect(inbox.queryParameters['allReceive'], '1');
    expect(inbox.queryParameters.containsKey('text'), isFalse);
    expect(
      tester.widget<TextField>(find.byType(TextField)).controller!.text,
      isEmpty,
    );
  });
}
