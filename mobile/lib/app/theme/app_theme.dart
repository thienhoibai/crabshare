import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:material_ui/material_ui.dart';

/// Hai bộ giao diện tích hợp sẵn:
/// - [warmPaper]: Mặc định — Giấy ấm & Mực Espresso (#F4F1EA / #15130F) đồng bộ 100% Web `origin/develop`.
/// - [fintechClean]: Tuỳ chọn phụ — nền sáng sạch #F8FAFC, viền sắc nét.
enum AppThemePreset { warmPaper, fintechClean }

/// Bảng màu tĩnh giữ tương thích cho các biểu thức `const` trong toàn app — đồng bộ Web `.rd--light`.
/// Các widget cần đổi theo preset dùng `AppPalette.of(context)`.
abstract final class AppColors {
  static const background = Color(0xFFF4F1EA);
  static const backgroundMix = Color(0xFFEEEBE4);
  static const surface = Color(0xFFFFFFFF);
  static const surfaceMuted = Color(0xFFEBE6DB);
  static const border = Color(0xFFE2DDD2);
  static const inputFill = Color(0xFFF7F5F0);
  static const accent = Color(0xFFEC5A1F);
  static const accentBright = Color(0xFFFF5B24);
  static const accentSoft = Color(0xFFFCEAD9);
  static const accentText = Color(0xFFA43514);
  static const onAccent = Color(0xFF1A0A04);
  static const ink = Color(0xFF15130F);
  static const inkMuted = Color(0xFF6B655A);
  static const faint = Color(0xFF9A9385);
  static const nav = Color(0xFF15130F);
  static const onDark = Color(0xFFF3EFE7);
  static const authStage = Color(0xFF10191C);
  static const authCard = Color(0xFFFCF7EE);
  static const authEdge = Color(0xFFD5C7B7);
  static const success = Color(0xFF1D8A5A);
  static const successBright = Color(0xFF3FCF8E);
  static const danger = Color(0xFFC2262C);
  static const dangerBright = Color(0xFFE5484D);
  static const warning = Color(0xFF9A5B00);
  static const warningBright = Color(0xFFE29A17);
  static const info = Color(0xFF1F6AAE);
  static const held = Color(0xFF3B8FD9);

  /// Gradient cam thương hiệu chuẩn `.rd { --grad }` trên Web.
  static const brandGradient = LinearGradient(
    begin: Alignment(-0.85, -0.5),
    end: Alignment(0.85, 0.5),
    colors: [Color(0xFFFFAE3A), Color(0xFFFF5B24), Color(0xFFFF2F4E)],
    stops: [0.0, 0.48, 1.0],
  );
}

abstract final class AppRadius {
  static const card = 24.0;
  static const sheet = 28.0;
  static const media = 18.0;
  static const tab = 16.0;
  static const chip = 14.0;
  static const pill = 999.0;
}

/// Token màu động cho Dual-Preset (`AppThemePreset.warmPaper` mặc định & `AppThemePreset.fintechClean` tuỳ chọn phụ).
class AppPalette extends ThemeExtension<AppPalette> {
  const AppPalette({
    required this.preset,
    required this.background,
    required this.surface,
    required this.surfaceMuted,
    required this.border,
    required this.inputFill,
    required this.accent,
    required this.accentSoft,
    required this.accentText,
    required this.ink,
    required this.inkMuted,
    required this.nav,
    required this.navMuted,
    required this.success,
    required this.danger,
    required this.warning,
    required this.info,
  });

  final AppThemePreset preset;
  final Color background;
  final Color surface;
  final Color surfaceMuted;
  final Color border;
  final Color inputFill;
  final Color accent;
  final Color accentSoft;
  final Color accentText;
  final Color ink;
  final Color inkMuted;
  final Color nav;
  final Color navMuted;
  final Color success;
  final Color danger;
  final Color warning;
  final Color info;

  static const warmPaper = AppPalette(
    preset: AppThemePreset.warmPaper,
    background: Color(0xFFF4F1EA),
    surface: Color(0xFFFFFFFF),
    surfaceMuted: Color(0xFFEBE6DB),
    border: Color(0xFFE2DDD2),
    inputFill: Color(0xFFF7F5F0),
    accent: Color(0xFFEC5A1F),
    accentSoft: Color(0xFFFCEAD9),
    accentText: Color(0xFFA43514),
    ink: Color(0xFF15130F),
    inkMuted: Color(0xFF6B655A),
    nav: Color(0xFF15130F),
    navMuted: Color(0x99F3EFE7),
    success: Color(0xFF1D8A5A),
    danger: Color(0xFFC2262C),
    warning: Color(0xFF9A5B00),
    info: Color(0xFF3B8FD9),
  );

  static const fintechClean = AppPalette(
    preset: AppThemePreset.fintechClean,
    background: Color(0xFFF8FAFC),
    surface: Color(0xFFFFFFFF),
    surfaceMuted: Color(0xFFF1F5F9),
    border: Color(0xFFE2E8F0),
    inputFill: Color(0xFFF8FAFC),
    accent: Color(0xFFEC5A1F),
    accentSoft: Color(0xFFFFF1EB),
    accentText: Color(0xFFC84511),
    ink: Color(0xFF0F172A),
    inkMuted: Color(0xFF475569),
    nav: Color(0xFF0F172A),
    navMuted: Color(0xFF94A3B8),
    success: Color(0xFF16804B),
    danger: Color(0xFFDC2626),
    warning: Color(0xFFB45309),
    info: Color(0xFF3B8FD9),
  );

  static AppPalette of(BuildContext context) =>
      Theme.of(context).extension<AppPalette>() ?? warmPaper;

  @override
  AppPalette copyWith({
    AppThemePreset? preset,
    Color? background,
    Color? surface,
    Color? surfaceMuted,
    Color? border,
    Color? inputFill,
    Color? accent,
    Color? accentSoft,
    Color? accentText,
    Color? ink,
    Color? inkMuted,
    Color? nav,
    Color? navMuted,
    Color? success,
    Color? danger,
    Color? warning,
    Color? info,
  }) {
    return AppPalette(
      preset: preset ?? this.preset,
      background: background ?? this.background,
      surface: surface ?? this.surface,
      surfaceMuted: surfaceMuted ?? this.surfaceMuted,
      border: border ?? this.border,
      inputFill: inputFill ?? this.inputFill,
      accent: accent ?? this.accent,
      accentSoft: accentSoft ?? this.accentSoft,
      accentText: accentText ?? this.accentText,
      ink: ink ?? this.ink,
      inkMuted: inkMuted ?? this.inkMuted,
      nav: nav ?? this.nav,
      navMuted: navMuted ?? this.navMuted,
      success: success ?? this.success,
      danger: danger ?? this.danger,
      warning: warning ?? this.warning,
      info: info ?? this.info,
    );
  }

  @override
  AppPalette lerp(ThemeExtension<AppPalette>? other, double t) {
    if (other is! AppPalette) return this;
    return AppPalette(
      preset: t < 0.5 ? preset : other.preset,
      background: Color.lerp(background, other.background, t)!,
      surface: Color.lerp(surface, other.surface, t)!,
      surfaceMuted: Color.lerp(surfaceMuted, other.surfaceMuted, t)!,
      border: Color.lerp(border, other.border, t)!,
      inputFill: Color.lerp(inputFill, other.inputFill, t)!,
      accent: Color.lerp(accent, other.accent, t)!,
      accentSoft: Color.lerp(accentSoft, other.accentSoft, t)!,
      accentText: Color.lerp(accentText, other.accentText, t)!,
      ink: Color.lerp(ink, other.ink, t)!,
      inkMuted: Color.lerp(inkMuted, other.inkMuted, t)!,
      nav: Color.lerp(nav, other.nav, t)!,
      navMuted: Color.lerp(navMuted, other.navMuted, t)!,
      success: Color.lerp(success, other.success, t)!,
      danger: Color.lerp(danger, other.danger, t)!,
      warning: Color.lerp(warning, other.warning, t)!,
      info: Color.lerp(info, other.info, t)!,
    );
  }
}

/// Quản lý chế độ giao diện hiện hành, mặc định đồng bộ Web (`warmPaper`), lưu bền trong Secure Storage.
class ThemePresetController extends Notifier<AppThemePreset> {
  static const _storage = FlutterSecureStorage();
  static const _key = 'crabshare.theme_preset_v2';

  @override
  AppThemePreset build() {
    Future.microtask(_restore);
    return AppThemePreset.warmPaper;
  }

  Future<void> _restore() async {
    try {
      final saved = await _storage.read(key: _key);
      if (!ref.mounted) return;
      if (saved == AppThemePreset.fintechClean.name) {
        state = AppThemePreset.fintechClean;
      }
    } catch (_) {
      /* Giữ mặc định Warm Paper đồng bộ Web nếu thiết bị chưa sẵn sàng storage. */
    }
  }

  Future<void> setPreset(AppThemePreset preset) async {
    state = preset;
    try {
      await _storage.write(key: _key, value: preset.name);
    } catch (_) {
      /* Bỏ qua lỗi ghi nếu đang chạy trong test không có channel storage. */
    }
  }
}

final themePresetProvider =
    NotifierProvider<ThemePresetController, AppThemePreset>(
      ThemePresetController.new,
    );

/// Phông chữ của app: Be Vietnam Pro đồng bộ 100% Web `origin/develop`.
abstract final class AppFonts {
  static const text = 'Be Vietnam Pro';
  static const display = 'Be Vietnam Pro';

  static TextStyle heading(double size) => TextStyle(
    fontFamily: display,
    fontSize: size,
    fontWeight: FontWeight.w700,
    letterSpacing: -0.025 * size,
    height: 1.14,
  );

  static TextStyle figure(double size, {Color? color}) => TextStyle(
    fontFamily: display,
    fontSize: size,
    fontWeight: FontWeight.w700,
    fontFeatures: const [FontFeature.tabularFigures()],
    letterSpacing: -0.015 * size,
    color: color,
  );
}

/// Tạo `ThemeData` chuẩn mực đồng bộ Web (`warmPaper` mặc định, `fintechClean` tuỳ chọn phụ).
ThemeData buildAppTheme([AppThemePreset preset = AppThemePreset.warmPaper]) {
  final palette = preset == AppThemePreset.fintechClean
      ? AppPalette.fintechClean
      : AppPalette.warmPaper;
  final base = ThemeData(
    useMaterial3: true,
    fontFamily: AppFonts.text,
    colorScheme: ColorScheme.fromSeed(
      seedColor: palette.accent,
      primary: palette.accent,
      onPrimary: AppColors.onAccent,
      surface: palette.surface,
      onSurface: palette.ink,
      error: palette.danger,
    ),
    scaffoldBackgroundColor: palette.background,
    dividerColor: palette.border,
    extensions: [palette],
  );
  final text = base.textTheme.apply(
    bodyColor: palette.ink,
    displayColor: palette.ink,
  );
  const buttonText = TextStyle(
    fontFamily: AppFonts.text,
    fontSize: 15,
    fontWeight: FontWeight.w600,
  );

  return base.copyWith(
    textTheme: text.copyWith(
      displaySmall: text.displaySmall?.merge(AppFonts.heading(32)),
      headlineMedium: text.headlineMedium?.merge(AppFonts.heading(26)),
      headlineSmall: text.headlineSmall?.merge(AppFonts.heading(21)),
      titleLarge: text.titleLarge?.copyWith(
        fontWeight: FontWeight.w700,
        fontSize: 19,
        letterSpacing: -0.35,
      ),
      titleMedium: text.titleMedium?.copyWith(
        fontWeight: FontWeight.w600,
        fontSize: 15.5,
      ),
      bodyMedium: text.bodyMedium?.copyWith(fontSize: 14.5, height: 1.48),
      bodySmall: text.bodySmall?.copyWith(
        color: palette.inkMuted,
        fontSize: 13,
        height: 1.42,
      ),
    ),
    appBarTheme: AppBarTheme(
      backgroundColor: Colors.transparent,
      elevation: 0,
      scrolledUnderElevation: 0,
      foregroundColor: palette.ink,
    ),
    dividerTheme: DividerThemeData(color: palette.border, thickness: 1),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: palette.inputFill,
      hintStyle: TextStyle(color: palette.inkMuted.withValues(alpha: 0.72)),
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(AppRadius.chip),
        borderSide: BorderSide(color: palette.border),
      ),
      enabledBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(AppRadius.chip),
        borderSide: BorderSide(color: palette.border),
      ),
      focusedBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(AppRadius.chip),
        borderSide: BorderSide(color: palette.accent, width: 1.6),
      ),
      errorBorder: OutlineInputBorder(
        borderRadius: BorderRadius.circular(AppRadius.chip),
        borderSide: BorderSide(color: palette.danger),
      ),
      contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        backgroundColor: palette.ink,
        foregroundColor: AppColors.onDark,
        minimumSize: const Size(48, 50),
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(AppRadius.pill),
        ),
        textStyle: buttonText,
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        foregroundColor: palette.ink,
        backgroundColor: palette.inputFill,
        minimumSize: const Size(48, 46),
        side: BorderSide(color: palette.border),
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(AppRadius.pill),
        ),
        textStyle: buttonText,
      ),
    ),
    textButtonTheme: TextButtonThemeData(
      style: TextButton.styleFrom(
        foregroundColor: palette.accentText,
        minimumSize: const Size(44, 44),
        textStyle: const TextStyle(
          fontFamily: AppFonts.text,
          fontSize: 14.5,
          fontWeight: FontWeight.w600,
        ),
      ),
    ),
    bottomSheetTheme: BottomSheetThemeData(
      backgroundColor: palette.surface,
      surfaceTintColor: Colors.transparent,
      shape: const RoundedRectangleBorder(
        borderRadius: BorderRadius.vertical(top: Radius.circular(AppRadius.sheet)),
      ),
    ),
  );
}
