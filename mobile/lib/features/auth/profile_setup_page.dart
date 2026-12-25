import 'dart:typed_data';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/routes.dart';
import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/auth/auth_repository.dart';
import '../../core/auth/session.dart';
import '../../core/validation/vn_validators.dart';
import '../../shared/status_labels.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';
import '../../shared/widgets/lifecycle_stepper.dart';
import '../../shared/widgets/vn_address_picker.dart';
import '../account/data/party_repository.dart';
import '../account/data/sites_repository.dart';
import '../investor/kyc/kyc_repository.dart';

/// Wizard hoàn thiện hồ sơ đồng bộ Web `ProfileSetup.tsx` (`origin/develop` PR #311):
/// - **Khách hàng mua sỉ B2B (2 bước):** Thông tin đơn vị (`Household`/`Company`, `customerType`, MST 10/12 số, ảnh giấy chứng nhận ĐKKD) → Địa chỉ & ghim giao hàng (`deliveryPinConfirmed: true`). Admin duyệt hồ sơ xong mới đặt mua được.
/// - **Nhà đầu tư cá nhân (3 bước):** Chỉ `Individual` → Xác minh CCCD eKYC → Tài khoản ngân hàng nhận tiền.
class ProfileSetupPage extends ConsumerStatefulWidget {
  const ProfileSetupPage({super.key});

  @override
  ConsumerState<ProfileSetupPage> createState() => _ProfileSetupPageState();
}

class _ProfileSetupPageState extends ConsumerState<ProfileSetupPage> {
  final _name = TextEditingController();
  final _regNo = TextEditingController();
  final _rep = TextEditingController();
  final _phone = TextEditingController();

  // Địa chỉ bước 2 của Khách hàng B2B
  final _siteName = TextEditingController(text: 'Điểm giao chính');
  final _streetLine = TextEditingController();
  final _lat = TextEditingController(text: '10.776889');
  final _lng = TextEditingController(text: '106.700806');
  String? _province;
  String? _ward;
  bool _pinConfirmed = true;

  int _step = 0;
  String _partyType = 'Household';
  String _customerType = 'Restaurant';
  /// Ảnh giấy chứng nhận vừa chọn, chưa tải lên.
  ({Uint8List bytes, String name})? _certificate;
  bool _seeded = false;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _name.dispose();
    _regNo.dispose();
    _rep.dispose();
    _phone.dispose();
    _siteName.dispose();
    _streetLine.dispose();
    _lat.dispose();
    _lng.dispose();
    super.dispose();
  }

  void _seed(PartyInfo p, AppUser user) {
    if (_seeded) return;
    _seeded = true;
    _partyType = user.isInvestor
        ? 'Individual'
        : (p.partyType == 'Company' ? 'Company' : 'Household');
    _customerType = p.customerType ?? 'Restaurant';
    _name.text = p.legalName.isEmpty ? user.fullName : p.legalName;
    _regNo.text = p.registrationNo ?? '';
    _rep.text = p.representative ?? user.fullName;
    _phone.text = p.phone ?? user.phone ?? '';
  }

  Future<void> _saveInvestorStep1(AppUser user) async {
    if (_busy) return;
    if (_name.text.trim().isEmpty) {
      setState(() => _error = 'Nhập họ và tên theo CCCD.');
      return;
    }
    if (!isValidVnPhone(_phone.text)) {
      setState(() => _error = 'Nhập số điện thoại Việt Nam hợp lệ.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(partyRepositoryProvider)
          .update(
            legalName: _name.text.trim(),
            partyType: 'Individual',
            phone: normalizeVnPhone(_phone.text),
          );
      ref.invalidate(myPartyProvider);
      if (mounted) setState(() => _step = 1);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _pickCertificate(ImageSource source) async {
    final picked = await ImagePicker().pickImage(
      source: source,
      maxWidth: 2000,
      imageQuality: 88,
    );
    if (picked == null) return;
    final bytes = await picked.readAsBytes();
    if (!mounted) return;
    if (bytes.length > 5 * 1024 * 1024) {
      setState(() => _error = 'Ảnh vượt quá giới hạn 5 MB.');
      return;
    }
    setState(() {
      _certificate = (
        bytes: bytes,
        name: picked.name.isEmpty ? 'dkkd.jpg' : picked.name,
      );
      _error = null;
    });
  }

  Future<void> _saveCustomerStep1({required bool hasCertificate}) async {
    if (_busy) return;
    if (_name.text.trim().isEmpty) {
      setState(() => _error = 'Vui lòng nhập tên hộ kinh doanh hoặc doanh nghiệp.');
      return;
    }
    if (_rep.text.trim().isEmpty) {
      setState(() => _error = 'Vui lòng nhập tên người đại diện.');
      return;
    }
    if (!isValidVnPhone(_phone.text)) {
      setState(() => _error = 'Số điện thoại Việt Nam chưa hợp lệ.');
      return;
    }
    final reg = _regNo.text.trim();
    if (!isValidTaxCode(reg, partyType: _partyType)) {
      setState(
        () => _error = _partyType == 'Company'
            ? 'Mã số thuế doanh nghiệp gồm đúng 10 chữ số.'
            : 'Hộ kinh doanh dùng 12 số CCCD của chủ hộ làm mã số thuế.',
      );
      return;
    }
    final certificate = _certificate;
    if (certificate == null && !hasCertificate) {
      setState(
        () => _error = 'Vui lòng chụp hoặc chọn ảnh giấy chứng nhận đăng ký kinh doanh.',
      );
      return;
    }

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(partyRepositoryProvider)
          .update(
            legalName: _name.text.trim(),
            partyType: _partyType,
            registrationNo: reg,
            representative: _rep.text.trim(),
            phone: normalizeVnPhone(_phone.text),
            customerType: _customerType,
          );
      // Máy chủ chỉ nhận giấy tờ của hộ kinh doanh, doanh nghiệp nên phải lưu loại đơn vị trước.
      if (certificate != null) {
        await ref
            .read(partyRepositoryProvider)
            .uploadDocument(
              docType: 'BusinessRegistration',
              bytes: certificate.bytes,
              fileName: certificate.name,
            );
        _certificate = null;
        ref.invalidate(myPartyDocumentsProvider);
      }
      ref.invalidate(myPartyProvider);
      if (mounted) setState(() => _step = 1);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _completeCustomer(AppUser user) async {
    if (_busy) return;
    final street = _streetLine.text.trim();
    final prov = (_province ?? '').trim();
    final ward = (_ward ?? '').trim();
    final lat = double.tryParse(_lat.text.trim().replaceAll(',', '.'));
    final lng = double.tryParse(_lng.text.trim().replaceAll(',', '.'));
    if (_siteName.text.trim().isEmpty || street.isEmpty || prov.isEmpty) {
      setState(() => _error = 'Nhập đủ tên điểm giao, tỉnh/thành và đường.');
      return;
    }
    if (!_pinConfirmed || lat == null || lng == null) {
      setState(
        () => _error = 'Vui lòng xác nhận toạ độ ghim giao hàng trên bản đồ.',
      );
      return;
    }

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final addressLine = [
        street,
        if (ward.isNotEmpty) ward,
      ].join(', ');
      final existingSites = await ref
          .read(sitesRepositoryProvider)
          .list(siteType: 'DeliveryAddress');
      if (existingSites.isEmpty) {
        await ref
            .read(sitesRepositoryProvider)
            .create(
              siteType: 'DeliveryAddress',
              name: _siteName.text.trim(),
              addressLine: addressLine,
              province: prov,
              latitude: double.parse(lat.toStringAsFixed(6)),
              longitude: double.parse(lng.toStringAsFixed(6)),
              contactName: _rep.text.trim().isEmpty
                  ? _name.text.trim()
                  : _rep.text.trim(),
              contactPhone: normalizeVnPhone(_phone.text),
              isDefault: true,
              deliveryPinConfirmed: true,
            );
      } else {
        await ref
            .read(sitesRepositoryProvider)
            .update(
              existingSites.first.siteId,
              siteType: 'DeliveryAddress',
              name: _siteName.text.trim(),
              addressLine: addressLine,
              province: prov,
              latitude: double.parse(lat.toStringAsFixed(6)),
              longitude: double.parse(lng.toStringAsFixed(6)),
              contactName: _rep.text.trim().isEmpty
                  ? _name.text.trim()
                  : _rep.text.trim(),
              contactPhone: normalizeVnPhone(_phone.text),
              isDefault: true,
              deliveryPinConfirmed: true,
            );
      }

      await ref
          .read(partyRepositoryProvider)
          .update(
            legalName: _name.text.trim(),
            partyType: _partyType,
            registrationNo: _regNo.text.trim(),
            representative: _rep.text.trim(),
            phone: normalizeVnPhone(_phone.text),
            customerType: _customerType,
            completeCustomerProfile: true,
          );
      final (newToken, refreshedUser) = await ref
          .read(authRepositoryProvider)
          .refreshSession();
      await ref.read(sessionProvider.notifier).signIn(newToken, refreshedUser);
      ref.invalidate(myPartyProvider);
      ref.invalidate(mySitesProvider(null));
      if (!mounted) return;
      showAppToast(context, 'Đã gửi hồ sơ mua sỉ. Admin sẽ kiểm tra và duyệt.');
      context.go(Routes.customerResales);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final user = ref.watch(sessionProvider).user;
    if (user == null) return const SizedBox.shrink();
    // Nhà đầu tư cũng có vai trò Khách hàng nhưng xác minh bằng eKYC, không gửi hồ sơ mua sỉ (giống Web).
    final isInvestorWizard = user.isInvestor;
    final partyAsync = ref.watch(myPartyProvider);
    final steps = isInvestorWizard
        ? const ['1. Cá nhân', '2. eKYC CCCD', '3. Ngân hàng']
        : const ['1. Đơn vị mua', '2. Điểm giao hàng'];

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<PartyInfo>(
          value: partyAsync,
          onRefresh: () => ref.refresh(myPartyProvider.future),
          header: Padding(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                SubPageHeader(
                  title: isInvestorWizard
                      ? 'Hồ sơ Nhà đầu tư'
                      : 'Hồ sơ Khách hàng B2B',
                  trailing: TextButton(
                    onPressed: () => ref.read(sessionProvider.notifier).signOut(),
                    child: const Text('Đăng xuất'),
                  ),
                ),
                const SizedBox(height: 10),
                WizardStepsBar(steps: steps, currentStep: _step),
              ],
            ),
          ),
          data: (party) {
            _seed(party, user);
            if (isInvestorWizard) {
              final kycAsync = ref.watch(kycDetailsProvider);
              final kycStatus = kycAsync.asData?.value.status;
              return ListView(
                padding: const EdgeInsets.fromLTRB(20, 14, 20, 32),
                children: [
                  if (_step == 0) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Thông tin Nhà đầu tư cá nhân',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 6),
                          Text(
                            'Từ bản Web mới, Nhà đầu tư tham gia dưới tư cách cá nhân và xác minh bằng CCCD.',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 12),
                          TextField(
                            controller: _name,
                            decoration: const InputDecoration(
                              labelText: 'Họ và tên theo CCCD *',
                            ),
                          ),
                          const SizedBox(height: 10),
                          KeyValueList(rows: [('Email tài khoản', user.email)]),
                          const SizedBox(height: 10),
                          TextField(
                            controller: _phone,
                            keyboardType: TextInputType.phone,
                            decoration: const InputDecoration(
                              labelText: 'Số điện thoại VN *',
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 16),
                    BrandPillButton(
                      label: 'Lưu & tiếp tục eKYC',
                      busy: _busy,
                      onPressed: () => _saveInvestorStep1(user),
                    ),
                  ] else if (_step == 1) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Row(
                            mainAxisAlignment: MainAxisAlignment.spaceBetween,
                            children: [
                              Text(
                                'Xác minh danh tính eKYC',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                              StatusPill(
                                kind: 'kyc',
                                value: switch (kycStatus) {
                                  KycStatus.verified => 'Verified',
                                  KycStatus.pending => 'Pending',
                                  KycStatus.rejected => 'Rejected',
                                  _ => 'Unverified',
                                },
                              ),
                            ],
                          ),
                          const SizedBox(height: 12),
                          FilledButton.icon(
                            onPressed: () => context.push(Routes.kyc),
                            icon: const Icon(Icons.verified_user_outlined),
                            label: const Text('Thực hiện eKYC ngay'),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 16),
                    Row(
                      children: [
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () => context.go(Routes.investorHome),
                            child: const Text('Làm sau, vào cổng'),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: BrandPillButton(
                            label: 'Tiếp tục',
                            onPressed: kycStatus == KycStatus.verified
                                ? () => setState(() => _step = 2)
                                : null,
                          ),
                        ),
                      ],
                    ),
                  ] else ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Tài khoản nhận tiền',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 8),
                          const Text(
                            'Khai báo tài khoản ngân hàng trùng họ tên CCCD để nhận tiền hoàn và chi trả quyết toán.',
                          ),
                          const SizedBox(height: 12),
                          OutlinedButton.icon(
                            onPressed: () => context.push(Routes.payoutAccount),
                            icon: const Icon(Icons.account_balance_outlined),
                            label: const Text('Mở thiết lập ngân hàng'),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 16),
                    BrandPillButton(
                      label: 'Vào cổng Nhà đầu tư',
                      onPressed: () => context.go(Routes.investorHome),
                    ),
                  ],
                  if (_error != null) ...[
                    const SizedBox(height: 12),
                    Text(
                      _error!,
                      style: TextStyle(
                        color: palette.danger,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ],
                ],
              );
            }

            final hasCertificate =
                ref
                    .watch(myPartyDocumentsProvider)
                    .asData
                    ?.value
                    .any((d) => d.docType == 'BusinessRegistration') ??
                false;
            return ListView(
              padding: const EdgeInsets.fromLTRB(20, 14, 20, 32),
              children: [
                if (party.verificationStatus == 'Rejected') ...[
                  Text(
                    'Hồ sơ bị từ chối: ${party.rejectReason ?? 'chưa ghi lý do'}. Sửa lại rồi gửi để Admin duyệt tiếp.',
                    style: TextStyle(color: palette.danger),
                  ),
                  const SizedBox(height: 12),
                ],
                if (_step == 0) ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text(
                          'Thông tin đơn vị mua',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'Điền đúng như trên giấy chứng nhận đăng ký. Admin duyệt hồ sơ xong thì bạn đặt mua được.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            for (final e in const {
                              'Household': 'Hộ kinh doanh',
                              'Company': 'Doanh nghiệp',
                            }.entries)
                              ChoiceChip(
                                label: Text(e.value),
                                selected: _partyType == e.key,
                                onSelected: (_) =>
                                    setState(() => _partyType = e.key),
                              ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _name,
                          maxLength: 200,
                          decoration: InputDecoration(
                            labelText: _partyType == 'Company'
                                ? 'Tên doanh nghiệp *'
                                : 'Tên hộ kinh doanh *',
                            counterText: '',
                          ),
                        ),
                        const SizedBox(height: 10),
                        DropdownButtonFormField<String>(
                          initialValue: _customerType,
                          decoration: const InputDecoration(
                            labelText: 'Loại hình khách B2B',
                          ),
                          items: [
                            for (final o in statusOptions('customerType'))
                              DropdownMenuItem(value: o.$1, child: Text(o.$2)),
                          ],
                          onChanged: (v) =>
                              setState(() => _customerType = v ?? 'Restaurant'),
                        ),
                        const SizedBox(height: 10),
                        TextField(
                          controller: _rep,
                          maxLength: 150,
                          decoration: const InputDecoration(
                            labelText: 'Chủ hộ / Người đại diện *',
                            counterText: '',
                          ),
                        ),
                        const SizedBox(height: 10),
                        TextField(
                          controller: _phone,
                          keyboardType: TextInputType.phone,
                          decoration: const InputDecoration(
                            labelText: 'Số điện thoại nhận hàng *',
                          ),
                        ),
                        const SizedBox(height: 10),
                        TextField(
                          controller: _regNo,
                          keyboardType: TextInputType.number,
                          decoration: InputDecoration(
                            labelText: _partyType == 'Company'
                                ? 'Mã số thuế 10 số *'
                                : 'Số CCCD chủ hộ 12 số *',
                          ),
                        ),
                        const SizedBox(height: 14),
                        Text(
                          'Giấy chứng nhận đăng ký kinh doanh *',
                          style: Theme.of(context).textTheme.titleSmall,
                        ),
                        const SizedBox(height: 6),
                        if (_certificate case final picked?)
                          Image.memory(
                            picked.bytes,
                            height: 160,
                            fit: BoxFit.contain,
                            semanticLabel: 'Giấy chứng nhận đã chọn',
                          )
                        else
                          Text(
                            hasCertificate
                                ? 'Đã tải lên. Chọn ảnh khác nếu cần thay.'
                                : 'Chụp đủ bốn góc giấy, rõ chữ, tránh lóa.',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        const SizedBox(height: 8),
                        Row(
                          children: [
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: _busy
                                    ? null
                                    : () => _pickCertificate(ImageSource.camera),
                                icon: const Icon(Icons.photo_camera_outlined),
                                label: const Text('Chụp ảnh'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: _busy
                                    ? null
                                    : () => _pickCertificate(ImageSource.gallery),
                                icon: const Icon(Icons.photo_library_outlined),
                                label: const Text('Chọn ảnh'),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 16),
                  BrandPillButton(
                    label: 'Tiếp tục chọn điểm giao hàng',
                    busy: _busy,
                    onPressed: () =>
                        _saveCustomerStep1(hasCertificate: hasCertificate),
                  ),
                ] else ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text(
                          'Địa chỉ & ghim giao hàng mặc định',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 10),
                        TextField(
                          controller: _siteName,
                          decoration: const InputDecoration(
                            labelText: 'Tên điểm giao *',
                          ),
                        ),
                        const SizedBox(height: 10),
                        VnAddressPickerField(
                          value: VnAddressValue(
                            provinceName: _province ?? '',
                            wardName: _ward ?? '',
                            streetLine: _streetLine.text,
                          ),
                          streetController: _streetLine,
                          streetLabel: 'Số nhà, tên đường *',
                          onChanged: (v) => setState(() {
                            _province = v.provinceName;
                            _ward = v.wardName;
                          }),
                        ),
                        const SizedBox(height: 10),
                        Row(
                          children: [
                            Expanded(
                              child: TextField(
                                controller: _lat,
                                keyboardType: TextInputType.number,
                                decoration: const InputDecoration(
                                  labelText: 'Vĩ độ (Lat)',
                                ),
                              ),
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              child: TextField(
                                controller: _lng,
                                keyboardType: TextInputType.number,
                                decoration: const InputDecoration(
                                  labelText: 'Kinh độ (Lng)',
                                ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        CheckboxListTile(
                          contentPadding: EdgeInsets.zero,
                          value: _pinConfirmed,
                          onChanged: (v) =>
                              setState(() => _pinConfirmed = v ?? false),
                          title: const Text(
                            'Xác nhận ghim toạ độ giao hàng chính xác',
                            style: TextStyle(fontSize: 13.5),
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 16),
                  Row(
                    children: [
                      Expanded(
                        child: OutlinedButton(
                          onPressed: _busy ? null : () => setState(() => _step = 0),
                          child: const Text('Quay lại'),
                        ),
                      ),
                      const SizedBox(width: 10),
                      Expanded(
                        flex: 2,
                        child: BrandPillButton(
                          label: 'Gửi hồ sơ duyệt',
                          busy: _busy,
                          onPressed: () => _completeCustomer(user),
                        ),
                      ),
                    ],
                  ),
                ],
                if (_error != null) ...[
                  const SizedBox(height: 12),
                  Text(
                    _error!,
                    style: TextStyle(
                      color: palette.danger,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}
