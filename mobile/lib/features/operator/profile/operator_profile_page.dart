import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/auth/auth_repository.dart';
import '../../../core/auth/session.dart';
import '../../../core/validation/vn_validators.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../../account/data/party_repository.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Hồ sơ Hộ nuôi / Đăng ký làm Hộ nuôi (`/o/profile` & `/account/operator-register`):
/// Hồ sơ xét duyệt, Địa điểm trại, Danh bạ Đối tác & thêm đối tác ngoài, Thành viên & Bên liên quan.
class OperatorProfilePage extends ConsumerStatefulWidget {
  const OperatorProfilePage({super.key});

  @override
  ConsumerState<OperatorProfilePage> createState() => _OperatorProfilePageState();
}

class _OperatorProfilePageState extends ConsumerState<OperatorProfilePage> {
  String _tab = 'profile';
  String _partnerRole = 'Supplier';
  String _partnerSearch = '';
  List<DirectoryParty>? _partners;
  List<OperatorMemberItem>? _members;
  List<RelatedPartyItem>? _related;
  bool _saving = false;

  String _partyType = 'Household';
  final _legalName = TextEditingController();
  final _taxCode = TextEditingController();
  final _businessRegNo = TextEditingController();
  final _farmAddress = TextEditingController();
  final _farmLat = TextEditingController(text: '8.758200');
  final _farmLng = TextEditingController(text: '104.996300');
  int? _syncedProfileId;

  @override
  void initState() {
    super.initState();
    _loadExtras();
  }

  @override
  void dispose() {
    _legalName.dispose();
    _taxCode.dispose();
    _businessRegNo.dispose();
    _farmAddress.dispose();
    _farmLat.dispose();
    _farmLng.dispose();
    super.dispose();
  }

  Future<void> _loadExtras() async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    final (partners, members, related) = await (
      repo.partyDirectory(roleType: _partnerRole, search: _partnerSearch).catchError((_) => const <DirectoryParty>[]),
      repo.members().catchError((_) => const <OperatorMemberItem>[]),
      repo.relatedParties().catchError((_) => const <RelatedPartyItem>[]),
    ).wait;
    if (!mounted) return;
    setState(() {
      _partners = partners;
      _members = members;
      _related = related;
    });
  }

  void _syncForm(OperatorProfile? app) {
    if (app == null || _syncedProfileId == app.operatorId) return;
    _syncedProfileId = app.operatorId;
    _partyType = app.partyType == 'Company' ? 'Company' : 'Household';
    _legalName.text = app.legalName;
    _taxCode.text = app.taxCode;
    _businessRegNo.text = app.businessRegNo;
    _farmAddress.text = app.farmAddress;
    if (app.farmLatitude != null) _farmLat.text = '${app.farmLatitude}';
    if (app.farmLongitude != null) _farmLng.text = '${app.farmLongitude}';
  }

  Future<void> _saveProfile(OperatorProfile? current) async {
    if (_saving) return;
    final tax = _taxCode.text.trim();
    if (_legalName.text.trim().isEmpty || _farmAddress.text.trim().isEmpty) {
      showAppToast(context, 'Điền đủ tên pháp lý và địa chỉ trại.', error: true);
      return;
    }
    if (!isValidTaxCode(tax, partyType: _partyType)) {
      showAppToast(
        context,
        _partyType == 'Company'
            ? 'Mã số thuế doanh nghiệp cần đúng 10 chữ số.'
            : 'Mã số định danh/thuế hộ kinh doanh cần đúng 12 chữ số CCCD.',
        error: true,
      );
      return;
    }
    if (_partyType == 'Household' && _businessRegNo.text.trim().isEmpty) {
      showAppToast(context, 'Hộ kinh doanh bắt buộc nhập số GCN ĐKHKD.', error: true);
      return;
    }
    final lat = double.tryParse(_farmLat.text.trim().replaceAll(',', '.'));
    final lng = double.tryParse(_farmLng.text.trim().replaceAll(',', '.'));
    setState(() => _saving = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      if (current == null) {
        await repo.createProfile(
          partyType: _partyType,
          legalName: _legalName.text.trim(),
          taxCode: tax,
          businessRegNo: _partyType == 'Company' ? tax : _businessRegNo.text.trim(),
          farmAddress: _farmAddress.text.trim(),
          farmLatitude: lat,
          farmLongitude: lng,
        );
        final (token, user) = await ref.read(authRepositoryProvider).refreshSession();
        await ref.read(sessionProvider.notifier).signIn(token, user);
      } else {
        await repo.updateProfile(
          partyType: _partyType,
          legalName: _legalName.text.trim(),
          taxCode: tax,
          businessRegNo: _partyType == 'Company' ? tax : _businessRegNo.text.trim(),
          farmAddress: _farmAddress.text.trim(),
          farmLatitude: lat,
          farmLongitude: lng,
        );
      }
      ref.invalidate(operatorProfileProvider);
      if (mounted) {
        setState(() => _saving = false);
        showAppToast(context, current == null ? 'Đã tạo hồ sơ nháp.' : 'Đã lưu hồ sơ hộ nuôi.');
      }
    } catch (e) {
      if (mounted) {
        setState(() => _saving = false);
        showAppToast(context, apiErrorMessage(e), error: true);
      }
    }
  }

  Future<void> _uploadBusinessDoc() async {
    if (_saving) return;
    final picked = await ImagePicker().pickImage(source: ImageSource.gallery, maxWidth: 2000, imageQuality: 88);
    if (picked == null || !mounted) return;
    final bytes = await picked.readAsBytes();
    setState(() => _saving = true);
    try {
      await ref.read(partyRepositoryProvider).uploadDocument(
        docType: 'BusinessRegistration',
        bytes: bytes,
        fileName: picked.name.isEmpty ? 'dkkd.jpg' : picked.name,
      );
      ref.invalidate(myPartyDocumentsProvider);
      if (mounted) showAppToast(context, 'Đã tải lên Giấy chứng nhận ĐKKD.');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _uploadFarmPhoto() async {
    if (_saving) return;
    final picked = await ImagePicker().pickImage(source: ImageSource.camera, maxWidth: 2000, imageQuality: 85);
    if (picked == null || !mounted) return;
    final bytes = await picked.readAsBytes();
    setState(() => _saving = true);
    try {
      await ref.read(operatorExtendedRepositoryProvider).uploadFarmPhoto(
        bytes,
        picked.name.isEmpty ? 'farm.jpg' : picked.name,
      );
      ref.invalidate(operatorProfileProvider);
      if (mounted) showAppToast(context, 'Đã thêm ảnh trại/hộp.');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _submitProfile() async {
    final ok = await showConfirmSheet(
      context,
      title: 'Gửi hồ sơ xét duyệt',
      message: 'Hồ sơ sẽ khoá lại để Admin xem xét. Bạn chắc chắn muốn gửi?',
      confirmLabel: 'Gửi xét duyệt',
    );
    if (ok == null || !mounted) return;
    setState(() => _saving = true);
    try {
      await ref.read(operatorExtendedRepositoryProvider).submitProfile();
      ref.invalidate(operatorProfileProvider);
      if (mounted) {
        setState(() => _saving = false);
        showAppToast(context, 'Đã gửi hồ sơ xét duyệt.');
      }
    } catch (e) {
      if (mounted) {
        setState(() => _saving = false);
        showAppToast(context, apiErrorMessage(e), error: true);
      }
    }
  }

  Future<void> _addExternalPartner() async {
    var role = _partnerRole;
    var partyType = 'Household';
    final nameCtrl = TextEditingController();
    final phoneCtrl = TextEditingController();
    final regCtrl = TextEditingController();
    final repCtrl = TextEditingController();
    var busy = false;
    String? err;

    final added = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final valid = nameCtrl.text.trim().isNotEmpty && phoneCtrl.text.trim().length >= 8;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Thêm đối tác mới', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 10),
                    Wrap(
                      spacing: 8,
                      children: [
                        ChoiceChip(label: const Text('Nhà cung cấp cua'), selected: role == 'Supplier', onSelected: (_) => setModal(() => role = 'Supplier')),
                        ChoiceChip(label: const Text('Bên thu mua'), selected: role == 'OfftakeBuyer', onSelected: (_) => setModal(() => role = 'OfftakeBuyer')),
                      ],
                    ),
                    const SizedBox(height: 8),
                    TextField(controller: nameCtrl, decoration: const InputDecoration(labelText: 'Tên pháp lý (VD: Vựa cua Rạch Gốc)'), onChanged: (_) => setModal(() {})),
                    const SizedBox(height: 8),
                    TextField(controller: phoneCtrl, keyboardType: TextInputType.phone, decoration: const InputDecoration(labelText: 'Điện thoại'), onChanged: (_) => setModal(() {})),
                    const SizedBox(height: 8),
                    DropdownButtonFormField<String>(
                      initialValue: partyType,
                      decoration: const InputDecoration(labelText: 'Loại đối tác'),
                      items: [
                        for (final o in statusOptions('partyType')) DropdownMenuItem(value: o.$1, child: Text(o.$2)),
                      ],
                      onChanged: (v) => setModal(() => partyType = v ?? 'Household'),
                    ),
                    const SizedBox(height: 8),
                    TextField(controller: regCtrl, decoration: const InputDecoration(labelText: 'Số đăng ký (tuỳ chọn)')),
                    const SizedBox(height: 8),
                    TextField(controller: repCtrl, decoration: const InputDecoration(labelText: 'Người đại diện (tuỳ chọn)')),
                    if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).recordExternalParty(
                                  legalName: nameCtrl.text.trim(),
                                  partyType: partyType,
                                  registrationNo: regCtrl.text.trim().isEmpty ? null : regCtrl.text.trim(),
                                  representative: repCtrl.text.trim().isEmpty ? null : repCtrl.text.trim(),
                                  phone: phoneCtrl.text.trim(),
                                  roleType: role,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang gửi…' : 'Ghi nhận đối tác'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    nameCtrl.dispose();
    phoneCtrl.dispose();
    regCtrl.dispose();
    repCtrl.dispose();
    if (added == true) {
      await _loadExtras();
      if (mounted) showAppToast(context, 'Đã ghi nhận. Chờ Admin xác minh đối tác.');
    }
  }

  Future<void> _addRelatedParty() async {
    final nameCtrl = TextEditingController();
    final relCtrl = TextEditingController();
    final idCtrl = TextEditingController();
    final codeCtrl = TextEditingController();
    var busy = false;
    String? err;

    final added = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final idOk = RegExp(r'^[0-9A-Za-z]{6,20}$').hasMatch(idCtrl.text.trim());
          final valid = nameCtrl.text.trim().isNotEmpty && relCtrl.text.trim().isNotEmpty && idOk;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Thêm bên liên quan', style: Theme.of(ctx).textTheme.titleLarge),
                  const SizedBox(height: 10),
                  TextField(controller: nameCtrl, decoration: const InputDecoration(labelText: 'Họ và tên'), onChanged: (_) => setModal(() {})),
                  const SizedBox(height: 8),
                  Row(
                    children: [
                      Expanded(child: TextField(controller: relCtrl, decoration: const InputDecoration(labelText: 'Quan hệ (Vợ/Chồng/Cổ đông)'), onChanged: (_) => setModal(() {}))),
                      const SizedBox(width: 8),
                      Expanded(child: TextField(controller: idCtrl, decoration: const InputDecoration(labelText: 'Số CCCD (6–20 ký tự)'), onChanged: (_) => setModal(() {}))),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(controller: codeCtrl, decoration: const InputDecoration(labelText: 'Mã đối tác trên nền tảng (tuỳ chọn)')),
                  if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: (!valid || busy)
                        ? null
                        : () async {
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).addRelatedParty(
                                fullName: nameCtrl.text.trim(),
                                relation: relCtrl.text.trim(),
                                idNumber: idCtrl.text.trim(),
                                linkedPartyCode: codeCtrl.text.trim().isEmpty ? null : codeCtrl.text.trim(),
                              );
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang lưu…' : 'Thêm bên liên quan'),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
    nameCtrl.dispose();
    relCtrl.dispose();
    idCtrl.dispose();
    codeCtrl.dispose();
    if (added == true) {
      await _loadExtras();
      if (mounted) showAppToast(context, 'Đã thêm bên liên quan.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final user = ref.watch(sessionProvider).user;
    final profileAsync = ref.watch(operatorProfileProvider);
    final app = profileAsync.value;
    _syncForm(app);
    final canEdit = app == null || app.canEdit;

    if (user != null && user.isInvestor && !user.isOperator) {
      return Scaffold(
        body: SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(20),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                const SubPageHeader(title: 'Đăng ký Hộ nuôi'),
                const SizedBox(height: 16),
                AppCard(
                  color: palette.danger.withValues(alpha: 0.08),
                  child: const Text(
                    'Tài khoản Nhà đầu tư không được dùng chung để đăng ký Chủ trại nuôi (tách biệt vai trò). Vui lòng đăng ký một tài khoản Chủ trại riêng.',
                  ),
                ),
              ],
            ),
          ),
        ),
      );
    }

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: () async {
            ref.invalidate(operatorProfileProvider);
            await _loadExtras();
          },
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: app == null ? 'Đăng ký Hộ nuôi' : 'Hồ sơ Hộ nuôi',
                trailing: app != null ? StatusPill(kind: 'operator', value: app.status) : null,
              ),
              const SizedBox(height: 12),
              PillTabs(
                items: const [
                  PillTabItem(id: 'profile', label: 'Hồ sơ trại'),
                  PillTabItem(id: 'partners', label: 'Đối tác'),
                  PillTabItem(id: 'people', label: 'Thành viên'),
                ],
                selectedId: _tab,
                onChanged: (v) => setState(() => _tab = v),
              ),
              const SizedBox(height: 14),
              if (_tab == 'profile') ...[
                if (app?.isSuspended ?? false) ...[
                  AppCard(
                    color: palette.danger.withValues(alpha: 0.08),
                    child: Text('Hộ nuôi đang tạm dừng tạo Lô mới: ${app!.suspensionReason ?? ''}'),
                  ),
                  const SizedBox(height: 12),
                ],
                AppCard(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text('Loại hình hộ nuôi', style: Theme.of(context).textTheme.bodySmall),
                      const SizedBox(height: 6),
                      Wrap(
                        spacing: 8,
                        children: [
                          ChoiceChip(
                            label: const Text('Hộ kinh doanh (12 số)'),
                            selected: _partyType == 'Household',
                            onSelected: canEdit ? (_) => setState(() => _partyType = 'Household') : null,
                          ),
                          ChoiceChip(
                            label: const Text('Doanh nghiệp / HTX (10 số)'),
                            selected: _partyType == 'Company',
                            onSelected: canEdit ? (_) => setState(() => _partyType = 'Company') : null,
                          ),
                        ],
                      ),
                      const SizedBox(height: 10),
                      TextField(controller: _legalName, enabled: canEdit, maxLength: 200, decoration: const InputDecoration(labelText: 'Tên pháp lý *')),
                      const SizedBox(height: 8),
                      Row(
                        children: [
                          Expanded(
                            child: TextField(
                              controller: _taxCode,
                              enabled: canEdit,
                              maxLength: _partyType == 'Company' ? 10 : 12,
                              keyboardType: TextInputType.number,
                              decoration: InputDecoration(
                                labelText: _partyType == 'Company' ? 'MST Doanh nghiệp (10 số) *' : 'CCCD / MST Chủ hộ (12 số) *',
                              ),
                            ),
                          ),
                          if (_partyType == 'Household') ...[
                            const SizedBox(width: 10),
                            Expanded(
                              child: TextField(
                                controller: _businessRegNo,
                                enabled: canEdit,
                                maxLength: 30,
                                decoration: const InputDecoration(labelText: 'Số GCN ĐKHKD *'),
                              ),
                            ),
                          ],
                        ],
                      ),
                      const SizedBox(height: 8),
                      TextField(controller: _farmAddress, enabled: canEdit, maxLength: 300, decoration: const InputDecoration(labelText: 'Địa chỉ cơ sở nuôi chính *')),
                      const SizedBox(height: 8),
                      Row(
                        children: [
                          Expanded(child: TextField(controller: _farmLat, enabled: canEdit, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Vĩ độ trại (Lat) *'))),
                          const SizedBox(width: 10),
                          Expanded(child: TextField(controller: _farmLng, enabled: canEdit, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Kinh độ trại (Lng) *'))),
                        ],
                      ),
                      if (canEdit) ...[
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            OutlinedButton.icon(
                              onPressed: _saving ? null : _uploadBusinessDoc,
                              icon: const Icon(Icons.upload_file_outlined, size: 18),
                              label: const Text('Tải GCN ĐKKD'),
                            ),
                            OutlinedButton.icon(
                              onPressed: _saving || app == null || app.farmPhotoIds.length >= 5 ? null : _uploadFarmPhoto,
                              icon: const Icon(Icons.photo_camera_outlined, size: 18),
                              label: Text('Ảnh dàn nuôi (${app?.farmPhotoIds.length ?? 0}/5)'),
                            ),
                          ],
                        ),
                      ],
                      if (canEdit) ...[
                        const SizedBox(height: 12),
                        Row(
                          children: [
                            Expanded(
                              child: OutlinedButton(
                                onPressed: _saving ? null : () => _saveProfile(app),
                                child: Text(_saving ? 'Đang lưu…' : (app == null ? 'Tạo hồ sơ' : 'Lưu hồ sơ')),
                              ),
                            ),
                            if (app?.canSubmit ?? false) ...[
                              const SizedBox(width: 10),
                              Expanded(
                                child: FilledButton(
                                  onPressed: _saving ? null : _submitProfile,
                                  child: const Text('Gửi xét duyệt'),
                                ),
                              ),
                            ],
                          ],
                        ),
                      ],
                    ],
                  ),
                ),
                const SizedBox(height: 12),
                AppCard(
                  onTap: () => context.push(Routes.sites),
                  child: Row(
                    children: [
                      IconTile(icon: Icons.place_outlined, foreground: palette.accentText, background: palette.accentSoft),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text('Địa điểm trại & kho xuất', style: Theme.of(context).textTheme.titleMedium),
                            Text('Quản lý địa chỉ & toạ độ GPS dùng cho Lô', style: Theme.of(context).textTheme.bodySmall),
                          ],
                        ),
                      ),
                      const Icon(Icons.chevron_right_rounded),
                    ],
                  ),
                ),
              ] else if (_tab == 'partners') ...[
                Row(
                  children: [
                    Expanded(
                      child: ChoiceChip(
                        label: const Text('Nhà cung cấp'),
                        selected: _partnerRole == 'Supplier',
                        onSelected: (_) {
                          setState(() => _partnerRole = 'Supplier');
                          _loadExtras();
                        },
                      ),
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: ChoiceChip(
                        label: const Text('Bên thu mua'),
                        selected: _partnerRole == 'OfftakeBuyer',
                        onSelected: (_) {
                          setState(() => _partnerRole = 'OfftakeBuyer');
                          _loadExtras();
                        },
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 10),
                TextField(
                  decoration: const InputDecoration(prefixIcon: Icon(Icons.search_rounded), hintText: 'Tìm đối tác đã xác minh'),
                  onChanged: (v) {
                    _partnerSearch = v.trim();
                    _loadExtras();
                  },
                ),
                const SizedBox(height: 10),
                AddBar(label: 'Thêm đối tác mới', onTap: _addExternalPartner),
                const SizedBox(height: 12),
                for (final p in _partners ?? const <DirectoryParty>[]) ...[
                  AppCard(
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(p.legalName, style: Theme.of(context).textTheme.titleMedium),
                              Text('${p.partyCode} · ${statusLabel('partyType', p.partyType)}${p.phone != null ? ' · ${p.phone}' : ''}', style: Theme.of(context).textTheme.bodySmall),
                            ],
                          ),
                        ),
                        StatusPill(kind: 'verification', value: p.verificationStatus),
                      ],
                    ),
                  ),
                  const SizedBox(height: 8),
                ],
                if ((_partners ?? const []).isEmpty)
                  const EmptyState(icon: Icons.handshake_outlined, title: 'Chưa có đối tác đã xác minh'),
              ] else ...[
                const SectionHeader(title: 'Thành viên hộ nuôi'),
                for (final m in _members ?? const <OperatorMemberItem>[]) ...[
                  AppCard(
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(m.fullName, style: Theme.of(context).textTheme.titleMedium),
                              Text(m.email, style: Theme.of(context).textTheme.bodySmall),
                            ],
                          ),
                        ),
                        InfoChip(label: m.memberRole == 'Owner' ? 'Chủ hộ' : 'Nhân viên'),
                      ],
                    ),
                  ),
                  const SizedBox(height: 8),
                ],
                SectionHeader(title: 'Bên liên quan', actionLabel: '+ Thêm', onAction: _addRelatedParty),
                for (final r in _related ?? const <RelatedPartyItem>[]) ...[
                  AppCard(
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(r.fullName, style: Theme.of(context).textTheme.titleMedium),
                              Text('${r.relation} · CCCD ••••${r.idNumberLast4}${r.linkedPartyCode != null ? ' · ${r.linkedPartyCode}' : ''}', style: Theme.of(context).textTheme.bodySmall),
                            ],
                          ),
                        ),
                        IconButton(
                          tooltip: 'Xoá bên liên quan',
                          onPressed: () async {
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).deleteRelatedParty(r.relatedPartyId);
                              await _loadExtras();
                              if (context.mounted) showAppToast(context, 'Đã xoá bên liên quan.');
                            } catch (e) {
                              if (context.mounted) showAppToast(context, apiErrorMessage(e), error: true);
                            }
                          },
                          icon: Icon(Icons.delete_outline_rounded, color: palette.danger),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 8),
                ],
                if ((_related ?? const []).isEmpty)
                  const EmptyState(icon: Icons.family_restroom_outlined, title: 'Chưa có bên liên quan'),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
