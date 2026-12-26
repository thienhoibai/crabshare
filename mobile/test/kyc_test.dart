import 'dart:convert';

import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/investor/home/investor_home_page.dart';
import 'package:crabshare_mobile/features/investor/kyc/kyc_camera.dart';
import 'package:crabshare_mobile/features/investor/kyc/kyc_page.dart';
import 'package:crabshare_mobile/features/investor/kyc/kyc_repository.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/investor_fixtures.dart';

final _png = base64Decode(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jC9sAAAAASUVORK5CYII=',
);

class _Repository implements KycRepository {
  int submissions = 0;
  int reads = 0;
  final claimedHandoffs = <String>[];
  KycVerification value = const KycVerification(status: KycStatus.unverified);

  /// Lỗi máy chủ trả cho lần gửi ảnh tới; null là đạt.
  DioException? refusal;

  @override
  Future<void> claimHandoff(String token) async {
    claimedHandoffs.add(token);
  }

  @override
  Future<KycVerification> status() async {
    reads++;
    return value;
  }

  @override
  Future<KycVerification> verify({
    required List<KycImage> images,
    required bool consent,
  }) async {
    expect(consent, isTrue);
    expect(images, hasLength(3));
    expect(images.every((image) => image.contentType == 'image/png'), isTrue);
    submissions++;
    final refused = refusal;
    if (refused != null) throw refused;
    return value = const KycVerification(status: KycStatus.verified);
  }
}

class _Camera implements KycCamera {
  final List<bool> selfieRequests = [];
  bool deny = false;
  @override
  Future<KycImage?> capture({required bool selfie}) async {
    if (deny) throw PlatformException(code: 'camera_access_denied');
    selfieRequests.add(selfie);
    return KycImage.fromBytes(_png);
  }
}

class _Adapter implements HttpClientAdapter {
  final List<RequestOptions> requests = [];
  int responseStatus = 200;
  String payload =
      '{"verificationStatus":"Verified","verifiedAt":null,"lastCheck":null}';
  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    if (requestStream != null) await requestStream.drain<void>();
    return ResponseBody.fromString(
      payload,
      responseStatus,
      headers: {
        Headers.contentTypeHeader: ['application/json'],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));

  test('API repository sends all photos, consent and maps Verified', () async {
    final adapter = _Adapter();
    final dio = Dio(BaseOptions(baseUrl: 'http://test.local'))
      ..httpClientAdapter = adapter;
    final repository = ApiKycRepository(dio);
    final result = await repository.verify(
      images: List.filled(3, KycImage.fromBytes(_png)),
      consent: true,
    );
    expect(result.status, KycStatus.verified);
    final request = adapter.requests.single;
    expect(request.path, '/api/kyc/ekyc');
    final form = request.data as FormData;
    expect(form.fields.single.key, 'consent');
    expect(form.fields.single.value, 'true');
    expect(form.files.map((file) => file.key), [
      'idCardFront',
      'idCardBack',
      'selfie',
    ]);
    expect(
      form.files.every((file) => file.value.length == _png.length),
      isTrue,
    );
    expect((await repository.status()).status, KycStatus.verified);
    expect(adapter.requests.last.path, '/api/me/kyc');
  });

  test('status maps the failure reason and treats unknown codes as not verified', () {
    final rejected = KycVerification.fromJson({
      'verificationStatus': 'Rejected',
      'verifiedAt': null,
      'lastCheck': {'id': 1, 'result': 'Failed', 'failureReason': 'Ảnh khuôn mặt không khớp giấy tờ.'},
    });
    expect(rejected.status, KycStatus.rejected);
    expect(rejected.failureReason, 'Ảnh khuôn mặt không khớp giấy tờ.');
    expect(KycVerification.fromJson({'verificationStatus': 'Something'}).status, KycStatus.unverified);
    expect(KycVerification.fromJson({'verificationStatus': 'Pending'}).status, KycStatus.pending);
  });

  test('needsIdNumber comes from the API; an older server without it asks for nothing', () {
    expect(KycVerification.fromJson({'verificationStatus': 'Verified', 'needsIdNumber': true}).needsIdNumber, isTrue);
    expect(KycVerification.fromJson({'verificationStatus': 'Verified', 'needsIdNumber': false}).needsIdNumber, isFalse);
    expect(KycVerification.fromJson({'verificationStatus': 'Verified'}).needsIdNumber, isFalse);
  });

  test('API validation failure propagates, never maps to Verified', () async {
    final adapter = _Adapter()
      ..responseStatus = 400
      ..payload = '{"errors":{"Consent":["Consent required"]}}';
    final dio = Dio(BaseOptions(baseUrl: 'http://test.local'))
      ..httpClientAdapter = adapter;
    await expectLater(
      ApiKycRepository(dio).verify(
        images: List.filled(3, KycImage.fromBytes(_png)),
        consent: false,
      ),
      throwsA(isA<DioException>()),
    );
    expect(
      (adapter.requests.single.data as FormData).fields.single.value,
      'false',
    );
  });

  test('claim handoff sends the QR token to the account-bound endpoint', () async {
    final adapter = _Adapter();
    final dio = Dio(BaseOptions(baseUrl: 'http://test.local'))
      ..httpClientAdapter = adapter;

    await ApiKycRepository(dio).claimHandoff('qr-token-123');

    expect(adapter.requests.single.path, '/api/me/kyc/handoffs/claim');
    expect(adapter.requests.single.data, {'token': 'qr-token-123'});
  });

  test('status refreshes after changing accounts', () async {
    final repository = _Repository()
      ..value = const KycVerification(status: KycStatus.verified);
    final session = TestSession();
    final container = ProviderContainer(
      overrides: [
        sessionProvider.overrideWith(() => session),
        kycRepositoryProvider.overrideWithValue(repository),
      ],
    );
    addTearDown(container.dispose);
    expect(
      (await container.read(kycDetailsProvider.future)).status,
      KycStatus.verified,
    );
    repository.value = const KycVerification(status: KycStatus.unverified);
    session.change(2);
    expect(
      (await container.read(kycDetailsProvider.future)).status,
      KycStatus.unverified,
    );
    expect(repository.reads, 2);
  });

  Future<void> showPage(
    WidgetTester tester,
    _Repository repository,
    _Camera camera, {
    String? handoffRef,
  }) async {
    tester.view.physicalSize = const Size(360, 780);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(TestSession.new),
          kycRepositoryProvider.overrideWithValue(repository),
          kycCameraProvider.overrideWithValue(camera),
        ],
        child: MaterialApp(
          theme: buildAppTheme(),
          home: KycPage(handoffRef: handoffRef),
        ),
      ),
    );
    await tester.pumpAndSettle();
  }

  /// Đồng ý, chụp đủ 3 ảnh rồi gửi.
  Future<void> sendPhotos(WidgetTester tester) async {
    for (final key in ['kyc-consent', for (var i = 0; i < 3; i++) 'kyc-capture-$i', 'kyc-submit']) {
      final target = find.byKey(ValueKey(key));
      await tester.ensureVisible(target);
      await tester.pumpAndSettle();
      await tester.tap(target);
      await tester.pumpAndSettle();
    }
  }

  testWidgets(
    'camera flow requires consent and three photos, then displays success',
    (tester) async {
      final repository = _Repository();
      final camera = _Camera();
      await showPage(tester, repository, camera);
      expect(find.text('Chưa xác minh danh tính'), findsOneWidget);
      expect(
        tester
            .widget<FilledButton>(find.byKey(const ValueKey('kyc-submit')))
            .onPressed,
        isNull,
      );
      // Chưa đồng ý thì bấm ô chụp không mở camera.
      await tester.tap(find.byKey(const ValueKey('kyc-capture-0')));
      await tester.pumpAndSettle();
      expect(camera.selfieRequests, isEmpty);

      await tester.tap(find.byKey(const ValueKey('kyc-consent')));
      await tester.pumpAndSettle();
      for (var i = 0; i < 3; i++) {
        final tile = find.byKey(ValueKey('kyc-capture-$i'));
        await tester.ensureVisible(tile);
        await tester.pumpAndSettle();
        await tester.tap(tile);
        await tester.pumpAndSettle();
      }
      expect(camera.selfieRequests, [false, false, true]);
      final submit = find.byKey(const ValueKey('kyc-submit'));
      await tester.ensureVisible(submit);
      await tester.pumpAndSettle();
      await tester.tap(submit);
      await tester.pumpAndSettle();
      expect(repository.submissions, 1);
      expect(find.text('Đã xác minh danh tính'), findsOneWidget);
      expect(find.byType(Image), findsNothing);
      expect(find.byKey(const ValueKey('kyc-submit')), findsNothing);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('QR handoff is claimed before the verification form is shown', (
    tester,
  ) async {
    final repository = _Repository();
    await showPage(
      tester,
      repository,
      _Camera(),
      handoffRef: 'qr-token-123',
    );

    expect(repository.claimedHandoffs, ['qr-token-123']);
    expect(
      find.text('Phiên xác minh trên máy tính đã được kết nối với tài khoản này.'),
      findsOneWidget,
    );
    expect(find.byKey(const ValueKey('kyc-submit')), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('camera denial is displayed and does not submit', (tester) async {
    final repository = _Repository();
    await showPage(tester, repository, _Camera()..deny = true);
    await tester.tap(find.byKey(const ValueKey('kyc-consent')));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.byKey(const ValueKey('kyc-capture-0')));
    await tester.tap(find.byKey(const ValueKey('kyc-capture-0')));
    await tester.pumpAndSettle();
    expect(find.textContaining('Chưa có quyền camera'), findsOneWidget);
    expect(repository.submissions, 0);
    expect(
      tester
          .widget<FilledButton>(find.byKey(const ValueKey('kyc-submit')))
          .onPressed,
      isNull,
    );
  });

  testWidgets('a rejected check shows the reason and lets the investor try again', (tester) async {
    final repository = _Repository()
      ..value = const KycVerification(status: KycStatus.rejected, failureReason: 'Ảnh giấy tờ bị mờ.');
    await showPage(tester, repository, _Camera());
    expect(find.text('Xác minh chưa đạt, hãy thử lại'), findsOneWidget);
    expect(find.text('Ảnh giấy tờ bị mờ.'), findsOneWidget);
    expect(find.byKey(const ValueKey('kyc-submit')), findsOneWidget);
  });

  testWidgets('a verified investor without an ID number captures again once', (tester) async {
    final repository = _Repository()
      ..value = const KycVerification(status: KycStatus.verified, needsIdNumber: true);
    await showPage(tester, repository, _Camera());
    expect(find.text('Cần xác minh lại một lần để góp vốn vào Lô mới.'), findsOneWidget);
    expect(find.text('Đã xác minh danh tính'), findsNothing);
    expect(
      find.text(
        'Tôi đồng ý gửi ảnh cho nhà cung cấp eKYC để xác minh. Hệ thống không lưu ảnh, chỉ lưu kết quả, 4 số cuối và mã hóa một chiều của số CCCD để phát hiện tài khoản trùng.',
      ),
      findsOneWidget,
    );

    await sendPhotos(tester);
    expect(repository.submissions, 1);
    expect(find.text('Đã xác minh danh tính'), findsOneWidget);
    expect(find.byKey(const ValueKey('kyc-submit')), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets('the QR link from the computer also opens the capture form again', (tester) async {
    final repository = _Repository()
      ..value = const KycVerification(status: KycStatus.verified, needsIdNumber: true);
    await showPage(tester, repository, _Camera(), handoffRef: 'qr-token-123');
    expect(repository.claimedHandoffs, ['qr-token-123']);
    expect(find.text('Cần xác minh lại một lần để góp vốn vào Lô mới.'), findsOneWidget);
    expect(find.byKey(const ValueKey('kyc-submit')), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('an ID number of another account shows the reason once and the way to that account', (tester) async {
    const reason =
        'Giấy tờ này đã được dùng cho một tài khoản nhà đầu tư. Hãy đăng nhập tài khoản đó hoặc liên hệ hỗ trợ.';
    final request = RequestOptions(path: '/api/kyc/ekyc');
    final repository = _Repository()
      ..refusal = DioException.badResponse(
        statusCode: 409,
        requestOptions: request,
        response: Response<dynamic>(
          requestOptions: request,
          statusCode: 409,
          data: {'code': 'kyc.id_already_used', 'detail': reason},
        ),
      );
    await showPage(tester, repository, _Camera());
    expect(find.text('Đăng nhập tài khoản khác'), findsNothing);
    await sendPhotos(tester);
    await tester.scrollUntilVisible(find.text('Đăng nhập tài khoản khác'), 200);
    expect(find.text(reason), findsOneWidget);
    expect(find.text('Đăng nhập tài khoản khác'), findsOneWidget);
    expect(find.text('Đã xác minh danh tính'), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets('overview asks for identity verification only while the API says it is missing', (tester) async {
    Future<void> showHome(String status) => pumpInvestor(
      tester,
      FakeApi()
        ..get('/api/investor/portfolio', portfolioPage([]))
        ..get('/api/me/kyc', {'verificationStatus': status, 'verifiedAt': null, 'lastCheck': null}),
      home: const InvestorHomePage(),
    );
    await showHome('Unverified');
    expect(find.text('Xác minh danh tính'), findsOneWidget);
    expect(find.text('Cần có trước khi góp vốn'), findsOneWidget);

    await tester.pumpWidget(const SizedBox());
    await showHome('Verified');
    expect(find.text('Xác minh danh tính'), findsNothing);
    expect(tester.takeException(), isNull);
  });
}
