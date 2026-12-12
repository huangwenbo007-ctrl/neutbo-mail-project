import 'package:html/dom.dart' as dom;
import 'package:html/parser.dart' as html;

String prepareMailHtml(String source, {Uri? attachmentOrigin}) {
  final document = html.parse(source);
  final body = document.body!;
  const tags = {
    'a',
    'article',
    'b',
    'blockquote',
    'br',
    'caption',
    'center',
    'col',
    'colgroup',
    'dd',
    'div',
    'dl',
    'dt',
    'em',
    'font',
    'footer',
    'h1',
    'h2',
    'h3',
    'h4',
    'h5',
    'h6',
    'header',
    'hr',
    'i',
    'img',
    'li',
    'main',
    'ol',
    'p',
    'picture',
    'pre',
    's',
    'section',
    'small',
    'span',
    'strong',
    'sub',
    'sup',
    'table',
    'tbody',
    'td',
    'tfoot',
    'th',
    'thead',
    'tr',
    'u',
    'ul',
  };
  const attributes = {
    'align',
    'alt',
    'bgcolor',
    'border',
    'cellpadding',
    'cellspacing',
    'color',
    'colspan',
    'dir',
    'face',
    'height',
    'rowspan',
    'size',
    'style',
    'title',
    'valign',
    'width',
  };
  final raster = RegExp(
    r'^data:image/(png|jpeg|gif|webp);base64,[a-zA-Z0-9+/=]+$',
  );
  String? secureUrl(String value) {
    if (RegExp(r'[\x00-\x20\x7f\\]').hasMatch(value)) return null;
    final uri = Uri.tryParse(value.startsWith('//') ? 'https:$value' : value);
    return uri != null &&
            uri.scheme == 'https' &&
            uri.host.isNotEmpty &&
            uri.userInfo.isEmpty
        ? uri.toString()
        : null;
  }

  for (final element in body.querySelectorAll('*')) {
    final tag = element.localName;
    if (!tags.contains(tag) ||
        element.namespaceUri != 'http://www.w3.org/1999/xhtml') {
      element.remove();
      continue;
    }
    final href = element.attributes['href']?.trim() ?? '';
    var src = element.attributes['src']?.trim() ?? '';
    element.attributes.removeWhere((key, _) => !attributes.contains(key));
    if (tag == 'a') {
      final safe = secureUrl(href);
      if (safe != null) element.attributes['href'] = safe;
      if (safe != null &&
          element.text.trim().isEmpty &&
          element.querySelector('img') != null) {
        final alt = element.querySelector('img')?.attributes['alt']?.trim();
        element.append(
          dom.Element.tag('span')
            ..classes.add('mail-image-link')
            ..text = alt == null || alt.isEmpty ? '打开邮件链接' : alt,
        );
      }
    }
    if (tag == 'img') {
      final localPath = RegExp(r'^(?:{{domain}}|/)?((?:attachments|oss)/.+)$')
          .firstMatch(src)
          ?.group(1);
      if (attachmentOrigin != null && localPath != null) {
        src = attachmentOrigin.resolve('/$localPath').toString();
      }
      // Some older templates use HTTP for images still served over HTTPS.
      if (src.toLowerCase().startsWith('http://')) {
        src = 'https:${src.substring(5)}';
      }
      final safe = raster.hasMatch(src) ? src : secureUrl(src);
      if (safe != null) element.attributes['src'] = safe;
    }
  }
  return '''<!doctype html><html><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src https: data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<style>
html{color-scheme:light}
body{margin:0;padding:8px;color:#182339;background:#f8f8f8;overflow-wrap:anywhere}
table{max-width:100%!important}
img{max-width:100%!important;height:auto!important}
pre{white-space:pre-wrap}
.mail-image-link{display:inline-block;margin:4px;padding:6px 10px;border-radius:6px;background:#edf3fd;color:#254fa9}
</style></head><body>${body.innerHtml}</body></html>''';
}
