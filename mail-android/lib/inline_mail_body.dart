import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

class InlineMailBody extends StatefulWidget {
  const InlineMailBody({
    super.key,
    required this.document,
    required this.onFailure,
  });

  final String document;
  final VoidCallback onFailure;

  @override
  State<InlineMailBody> createState() => _InlineMailBodyState();
}

class _InlineMailBodyState extends State<InlineMailBody> {
  MethodChannel? _channel;
  double _height = 80;

  Future<void> _created(int id) async {
    if (!mounted) return;
    final channel = MethodChannel('com.neutbo.mail/reader/$id');
    _channel = channel;
    channel.setMethodCallHandler((call) async {
      if (!mounted) return;
      if (call.method == 'height' && call.arguments is num) {
        final height = (call.arguments as num).toDouble();
        if (height.isFinite && height > 0 && height != _height) {
          setState(() => _height = height);
        }
      } else if (call.method == 'failed') {
        widget.onFailure();
      }
    });
    try {
      await channel.invokeMethod<void>('load');
    } on PlatformException {
      if (mounted) widget.onFailure();
    } on MissingPluginException {
      if (mounted) widget.onFailure();
    }
  }

  @override
  void dispose() {
    _channel?.setMethodCallHandler(null);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    // Limit the physical height of the embedded texture. Longer messages scroll
    // inside the reader, while ordinary messages scroll with the mail metadata.
    final limit = math.min(
      2200.0,
      3800 / MediaQuery.devicePixelRatioOf(context),
    );
    return SizedBox(
      height: _height.clamp(32, limit).toDouble(),
      child: AndroidView(
        viewType: 'com.neutbo.mail/reader',
        creationParams: widget.document,
        creationParamsCodec: const StandardMessageCodec(),
        onPlatformViewCreated: _created,
        gestureRecognizers: {
          if (_height > limit)
            Factory<VerticalDragGestureRecognizer>(
              VerticalDragGestureRecognizer.new,
            ),
        },
      ),
    );
  }
}
