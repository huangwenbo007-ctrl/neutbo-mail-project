import 'package:flutter_test/flutter_test.dart';
import 'package:html/parser.dart' as html;
import 'package:neutbo_mail/mail_html.dart';

void main() {
  test('preserves a verification email layout and image link', () {
    final document = html.parse(prepareMailHtml('''
<table width="600"><tr><td>
<img src="http://images.example.org/banner.png" alt="Banner">
<a href="https://signup.example.org/verify"><img src="https://images.example.org/button.png" alt="Verify email"></a>
<img src="/attachments/logo.png">
<img src="{{domain}}attachments/banner.png">
</td></tr></table>
''', attachmentOrigin: Uri.parse('https://mail.example.org')));
    expect(document.querySelector('table')?.attributes['width'], '600');
    expect(document.querySelector('img')?.attributes['src'],
        'https://images.example.org/banner.png');
    expect(document.querySelector('a')?.attributes['href'],
        'https://signup.example.org/verify');
    expect(document.querySelector('a')?.text, 'Verify email');
    expect(document.querySelectorAll('img')[2].attributes['src'],
        'https://mail.example.org/attachments/logo.png');
    expect(document.querySelectorAll('img').last.attributes['src'],
        'https://mail.example.org/attachments/banner.png');
  });

  test('keeps raster data while stripping active content', () {
    final document = html.parse(prepareMailHtml('''
<img src="data:image/png;base64,YQ==" onerror="discard()">
<img src="data:image/svg+xml;base64,YQ==">
<a href="https://user@host.example/">Link</a>
<iframe src="https://example.org/"></iframe><script>discard()</script>
'''));
    expect(document.querySelector('img')?.attributes,
        {'src': 'data:image/png;base64,YQ=='});
    expect(document.querySelectorAll('img').last.attributes['src'], isNull);
    expect(document.querySelector('a')?.attributes['href'], isNull);
    expect(document.querySelector('iframe,script'), isNull);
  });
}
