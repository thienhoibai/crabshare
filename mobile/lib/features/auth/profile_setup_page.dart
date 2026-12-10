import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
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
/// - **Khách hàng mua sỉ B2B (2 bước):** Thông tin đơn vị (`Individual`/`Household`/`Company`, `customerType`, MST 10/12 số tuỳ chọn) → Địa chỉ & ghim giao hàng (`deliveryPinConfirmed: true`). Không cần eKYC hay ĐKKD.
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
    final isInvestorOnly = user.isInvestor && !user.isCustomer;
    _partyType = isInvestorOnly
        ? 'Individual'
        : (p.partyType.isEmpty ? 'Household' : p.partyType);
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

  Future<void> _saveCustomerStep1(AppUser user) async {
    if (_busy) return;
    if (_name.text.trim().isEmpty) {
      setState(() => _error = 'Vui lòng nhập tên đơn vị mua / quán ăn.');
      return;
    }
    if (_partyType != 'Individual' && _rep.text.trim().isEmpty) {
      setState(() => _error = 'Vui lòng nhập tên người đại diện.');
      return;
    }
    if (!isValidVnPhone(_phone.text)) {
      setState(() => _error = 'Số điện thoại Việt Nam chưa hợp lệ.');
      return;
    }
    final reg = _regNo.text.trim();
    if (reg.isNotEmpty && !isValidTaxCode(reg, partyType: _partyType)) {
      setState(
        () => _error = _partyType == 'Company'
            ? 'Mã số thuế doanh nghiệp gồm đúng 10 chữ số.'
            : 'Mã số định danh / thuế cá nhân gồm đúng 12 chữ số.',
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
            registrationNo: reg.isEmpty ? null : reg,
            representative: _partyType == 'Individual' ? null : _rep.text.trim(),
            phone: normalizeVnPhone(_phone.text),
            customerType: _customerType,
          );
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
            registrationNo: _regNo.text.trim().isEmpty
                ? null
                : _regNo.text.trim(),
            representative: _partyType == 'Individual' ? null : _rep.text.trim(),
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
      context.go(Routes.customerBatches);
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
    final isInvestorWizard = user.isInvestor && !user.isCustomer;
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

            return ListView(
              padding: const EdgeInsets.fromLTRB(20, 14, 20, 32),
              children: [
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
                          'Đăng ký xong đặt mua cua theo lô ngay, không cần chụp CCCD hay giấy phép kinh doanh.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            for (final e in const {
                              'Individual': 'Quán ăn / Tiểu thương',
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
                            labelText: switch (_partyType) {
                              'Individual' => 'Tên quán ăn / sạp / đơn vị mua *',
                              'Company' => 'Tên doanh nghiệp / nhà hàng *',
                              _ => 'Tên hộ kinh doanh / vựa cua *',
                            },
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
                        if (_partyType != 'Individual') ...[
                          const SizedBox(height: 10),
                          TextField(
                            controller: _rep,
                            maxLength: 150,
                            decoration: const InputDecoration(
                              labelText: 'Người đại diện *',
                              counterText: '',
                            ),
                          ),
                        ],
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
                                ? 'Mã số thuế 10 số (tuỳ chọn nhận VAT)'
                                : 'Mã định danh / thuế 12 số (tuỳ chọn)',
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 16),
                  BrandPillButton(
                    label: 'Tiếp tục chọn điểm giao hàng',
                    busy: _busy,
                    onPressed: () => _saveCustomerStep1(user),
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
                          label: 'Hoàn tất & vào xem lô',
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
