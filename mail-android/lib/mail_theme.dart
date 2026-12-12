import 'package:flutter/material.dart';

const _accent = Color(0xff254fa9);
const _ink = Color(0xff182339);
const _muted = Color(0xff52617a);
const _line = Color(0xffdce4f0);
const _panel = Color(0xffedf2f9);
const _chrome = Color(0xfff5f8fd);
const _fieldEdge = Color(0xff7f8fa8);
const _selection = Color(0xffe3edff);
const _brandPanel = Color(0xff19325b);
const _controlRadius = BorderRadius.all(Radius.circular(10));
const _paneRadius = BorderRadius.all(Radius.circular(16));

ThemeData mailTheme(Brightness brightness) {
  final isLight = brightness == Brightness.light;
  final base = ColorScheme.fromSeed(seedColor: _accent, brightness: brightness);
  final colors = isLight
      ? base.copyWith(
          primary: _accent,
          onPrimary: Colors.white,
          primaryContainer: _selection,
          onPrimaryContainer: _brandPanel,
          secondaryContainer: _selection,
          onSecondaryContainer: _brandPanel,
          surface: Colors.white,
          onSurface: _ink,
          onSurfaceVariant: _muted,
          surfaceContainerLow: _chrome,
          surfaceContainer: _panel,
          surfaceContainerHigh: _panel,
          outline: _fieldEdge,
          outlineVariant: _line,
          error: const Color(0xffa32530),
        )
      : base.copyWith(
          primary: const Color(0xffb4c9ff),
          onPrimary: const Color(0xff152d59),
          primaryContainer: const Color(0xff304663),
          onPrimaryContainer: const Color(0xffe5eeff),
          secondaryContainer: const Color(0xff304663),
          onSecondaryContainer: const Color(0xffe5eeff),
          surface: const Color(0xff1c2739),
          onSurface: const Color(0xffedf2ff),
          onSurfaceVariant: const Color(0xffc3cee3),
          surfaceContainerLow: const Color(0xff141c2a),
          surfaceContainer: const Color(0xff1c2739),
          surfaceContainerHigh: const Color(0xff26364e),
          outline: const Color(0xff899bb9),
          outlineVariant: const Color(0xff40516c),
        );
  final fieldBorder = OutlineInputBorder(
    borderRadius: _controlRadius,
    borderSide: BorderSide(color: colors.outline),
  );
  const buttonShape = RoundedRectangleBorder(borderRadius: _controlRadius);
  const buttonSize = Size(0, 48);
  const buttonText = TextStyle(fontWeight: FontWeight.w600);

  return ThemeData(
    useMaterial3: true,
    colorScheme: colors,
    scaffoldBackgroundColor: colors.surfaceContainerLow,
    appBarTheme: AppBarTheme(
      backgroundColor: colors.surface,
      foregroundColor: colors.onSurface,
      surfaceTintColor: Colors.transparent,
      scrolledUnderElevation: 0,
      titleTextStyle: TextStyle(
        color: colors.onSurface,
        fontSize: 20,
        fontWeight: FontWeight.w700,
      ),
      shape: Border(bottom: BorderSide(color: colors.outlineVariant)),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: buttonSize,
        shape: buttonShape,
        textStyle: buttonText,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: buttonSize,
        shape: buttonShape,
        textStyle: buttonText,
        side: BorderSide(color: colors.outline),
      ),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: colors.surface,
      border: fieldBorder,
      enabledBorder: fieldBorder,
      focusedBorder: fieldBorder.copyWith(
        borderSide: BorderSide(color: colors.primary, width: 2),
      ),
      contentPadding: const EdgeInsets.symmetric(vertical: 13, horizontal: 14),
    ),
    listTileTheme: ListTileThemeData(
      shape: buttonShape,
      selectedColor: colors.onPrimaryContainer,
      selectedTileColor: colors.primaryContainer,
    ),
    dividerTheme: DividerThemeData(color: colors.outlineVariant),
    navigationBarTheme: NavigationBarThemeData(
      height: 69,
      backgroundColor: colors.surface,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      indicatorColor: colors.secondaryContainer,
      indicatorShape: buttonShape,
    ),
  );
}

class MailPane extends StatelessWidget {
  const MailPane({super.key, required this.child});

  final Widget child;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Material(
      color: colors.surface,
      shape: RoundedRectangleBorder(
        borderRadius: _paneRadius,
        side: BorderSide(color: colors.outlineVariant),
      ),
      clipBehavior: Clip.antiAlias,
      child: child,
    );
  }
}

class MailBrandHeader extends StatelessWidget {
  const MailBrandHeader({super.key});

  @override
  Widget build(BuildContext context) {
    return ColoredBox(
      color: _brandPanel,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 18),
        child: Row(
          children: [
            const MailBrandMark(size: 48),
            const SizedBox(width: 14),
            const Expanded(
              child: Text(
                'Neutbo Mail',
                style: TextStyle(
                  color: Colors.white,
                  fontWeight: FontWeight.w700,
                  fontSize: 24,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class MailBrandMark extends StatelessWidget {
  const MailBrandMark({super.key, required this.size});
  final double size;

  @override
  Widget build(BuildContext context) => DecoratedBox(
    decoration: const BoxDecoration(
      color: Colors.white,
      borderRadius: _controlRadius,
    ),
    child: Image.asset(
      'assets/neutbo-brand.png',
      width: size,
      height: size,
      excludeFromSemantics: true,
    ),
  );
}
