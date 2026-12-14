import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/format/dates.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';
import 'data/party_repository.dart';

const _partyTypeLabels = {
  'Individual': 'Cá nhân',
  'Household': 'Hộ kinh doanh',
  'Company': 'Doanh nghiệp',
};

const _docTypeLabels = {
  'BusinessRegistration': 'Giấy đăng ký kinh doanh / Hộ KD',
  'TaxCode': 'Mã số thuế',
  'AuthorizationLetter': 'Giấy uỷ quyền',
  'Other': 'Giấy tờ khác',
};

/// Màn quản lý hồ sơ đối tác (`GET/PUT /api/me/party`) & tài liệu pháp lý (`/api/me/party/documents`).
class PartyProfilePage extends ConsumerStatefulWidget {
  const PartyProfilePage({super.key});

  @override
  ConsumerState<PartyProfilePage> createState() => _PartyProfilePageState();
}

class _PartyProfilePageState extends ConsumerState<PartyProfilePage> {
  final _formKey = GlobalKey<FormState>();
  final _legalName = TextEditingController();
  final _regNo = TextEditingController();
  final _rep = TextEditingController();
  final _phone = TextEditingController();

  String _partyType = 'Individual';
  String _docType = 'BusinessRegistration';
  bool _seeded = false;
  bool _saving = false;
  bool _uploading = false;
  String? _error;

  @override
  void dispose() {
    _legalName.dispose();
    _regNo.dispose();
    _rep.dispose();
    _phone.dispose();
    super.dispose();
  }

  void _seed(PartyInfo p) {
    if (_seeded) return;
    _seeded = true;
    _partyType = p.partyType;
    _legalName.text = p.legalName;
    _regNo.text = p.registrationNo ?? '';
    _rep.text = p.representative ?? '';
    _phone.text = p.phone ?? '';
  }

  Future<void> _save() async {
    if (_saving || !_formKey.currentState!.validate()) return;
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      await ref
          .read(partyRepositoryProvider)
          .update(
            legalName: _legalName.text,
            partyType: _partyType,
            registrationNo: _regNo.text,
            representative: _rep.text,
            phone: _phone.text,
          );
      ref.invalidate(myPartyProvider);
      if (mounted) showAppToast(context, 'Đã cập nhật hồ sơ đối tác.');
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _pickAndUpload(ImageSource source) async {
    if (_uploading) return;
    final picker = ImagePicker();
    final picked = await picker.pickImage(
      source: source,
      maxWidth: 1800,
      imageQuality: 88,
    );
    if (picked == null || !mounted) return;
    final bytes = await picked.readAsBytes();
    if (bytes.length > 5 * 1024 * 1024) {
      if (mounted) showAppToast(context, 'Ảnh vượt quá giới hạn 5 MB.', error: true);
      return;
    }

    setState(() {
      _uploading = true;
      _error = null;
    });
    try {
      await ref
          .read(partyRepositoryProvider)
          .uploadDocument(
            docType: _docType,
            bytes: bytes,
            fileName: picked.name.isEmpty ? 'document.jpg' : picked.name,
          );
      ref.invalidate(myPartyDocumentsProvider);
      ref.invalidate(myPartyProvider);
      if (mounted) {
        showAppToast(context, 'Đã tải lên giấy tờ. Admin sẽ xem để xác minh.');
      }
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _uploading = false);
    }
  }

  Future<void> _deleteDoc(PartyDocumentInfo doc) async {
    final confirm = await showConfirmSheet(
      context,
      title: 'Xoá giấy tờ này?',
      message: _docTypeLabels[doc.docType] ?? doc.docType,
      confirmLabel: 'Xoá giấy tờ',
      danger: true,
    );
    if (confirm == null || !mounted) return;
    try {
      await ref.read(partyRepositoryProvider).deleteDocument(doc.documentId);
      ref.invalidate(myPartyDocumentsProvider);
      if (mounted) showAppToast(context, 'Đã xoá giấy tờ.');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final partyAsync = ref.watch(myPartyProvider);

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<PartyInfo>(
          value: partyAsync,
          onRefresh: () => ref.refresh(myPartyProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Hồ sơ đối tác'),
          ),
          data: (party) {
            _seed(party);
            final isOrg = _partyType != 'Individual';
            final docsAsync = isOrg ? ref.watch(myPartyDocumentsProvider) : null;

            return Form(
              key: _formKey,
              child: ListView(
                padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
                children: [
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Text(
                              'Trạng thái xác minh',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            StatusPill(
                              kind: 'kyc',
                              value: party.verificationStatus,
                            ),
                          ],
                        ),
                        if (party.rejectReason != null &&
                            party.rejectReason!.isNotEmpty) ...[
                          const SizedBox(height: 8),
                          Text(
                            'Lý do từ chối: ${party.rejectReason}',
                            style: TextStyle(color: palette.danger),
                          ),
                        ],
                        if (party.verificationStatus == 'Verified') ...[
                          const SizedBox(height: 6),
                          Text(
                            'Lưu ý: thay đổi thông tin pháp lý sau khi đã xác minh có thể yêu cầu xác minh lại.',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 14),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text(
                          'Tư cách pháp lý',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            for (final e in _partyTypeLabels.entries)
                              ChoiceChip(
                                label: Text(e.value),
                                selected: _partyType == e.key,
                                onSelected: (_) =>
                                    setState(() => _partyType = e.key),
                              ),
                          ],
                        ),
                        const SizedBox(height: 14),
                        TextFormField(
                          controller: _legalName,
                          decoration: InputDecoration(
                            labelText: isOrg
                                ? 'Tên pháp lý đơn vị *'
                                : 'Họ và tên theo CCCD *',
                          ),
                          validator: (v) => (v == null || v.trim().isEmpty)
                              ? 'Không được để trống'
                              : null,
                        ),
                        if (isOrg) ...[
                          const SizedBox(height: 12),
                          TextFormField(
                            controller: _regNo,
                            decoration: const InputDecoration(
                              labelText: 'Mã số thuế / Số ĐKKD',
                            ),
                          ),
                          const SizedBox(height: 12),
                          TextFormField(
                            controller: _rep,
                            decoration: const InputDecoration(
                              labelText: 'Người đại diện theo pháp luật *',
                            ),
                            validator: (v) => isOrg && (v == null || v.trim().isEmpty)
                                ? 'Nhập tên người đại diện'
                                : null,
                          ),
                        ],
                        const SizedBox(height: 12),
                        TextFormField(
                          controller: _phone,
                          keyboardType: TextInputType.phone,
                          decoration: const InputDecoration(
                            labelText: 'Số điện thoại liên hệ',
                          ),
                        ),
                        if (_error != null) ...[
                          const SizedBox(height: 10),
                          Text(
                            _error!,
                            style: TextStyle(color: palette.danger),
                          ),
                        ],
                        const SizedBox(height: 16),
                        FilledButton(
                          style: FilledButton.styleFrom(
                            backgroundColor: palette.accent,
                          ),
                          onPressed: _saving ? null : _save,
                          child: Text(_saving ? 'Đang lưu…' : 'Lưu hồ sơ'),
                        ),
                      ],
                    ),
                  ),
                  if (isOrg && docsAsync != null) ...[
                    const SizedBox(height: 14),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Giấy tờ pháp lý tổ chức',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 6),
                          Text(
                            'Tải ảnh chụp ĐKKD, giấy phép hoặc giấy uỷ quyền để Admin đối chiếu.',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 12),
                          DropdownButtonFormField<String>(
                            initialValue: _docType,
                            decoration: const InputDecoration(
                              labelText: 'Loại giấy tờ',
                            ),
                            items: [
                              for (final e in _docTypeLabels.entries)
                                DropdownMenuItem(
                                  value: e.key,
                                  child: Text(e.value),
                                ),
                            ],
                            onChanged: (v) {
                              if (v != null) setState(() => _docType = v);
                            },
                          ),
                          const SizedBox(height: 12),
                          Row(
                            children: [
                              Expanded(
                                child: OutlinedButton.icon(
                                  onPressed: _uploading
                                      ? null
                                      : () => _pickAndUpload(ImageSource.camera),
                                  icon: const Icon(Icons.photo_camera_outlined),
                                  label: const Text('Chụp ảnh'),
                                ),
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: OutlinedButton.icon(
                                  onPressed: _uploading
                                      ? null
                                      : () =>
                                            _pickAndUpload(ImageSource.gallery),
                                  icon: const Icon(Icons.photo_library_outlined),
                                  label: const Text('Chọn ảnh'),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 12),
                          docsAsync.when(
                            loading: () => const LoadingSkeleton(rows: 1),
                            error: (err, _) => Text(
                              apiErrorMessage(err),
                              style: TextStyle(color: palette.danger),
                            ),
                            data: (docs) => docs.isEmpty
                                ? Text(
                                    'Chưa tải lên giấy tờ nào.',
                                    style: Theme.of(context).textTheme.bodySmall,
                                  )
                                : Column(
                                    children: [
                                      for (final doc in docs) ...[
                                        Container(
                                          padding: const EdgeInsets.all(10),
                                          decoration: BoxDecoration(
                                            color: palette.surfaceMuted,
                                            borderRadius: BorderRadius.circular(14),
                                          ),
                                          child: Column(
                                            crossAxisAlignment:
                                                CrossAxisAlignment.stretch,
                                            children: [
                                              Row(
                                                children: [
                                                  Expanded(
                                                    child: Column(
                                                      crossAxisAlignment:
                                                          CrossAxisAlignment
                                                              .start,
                                                      children: [
                                                        Text(
                                                          _docTypeLabels[doc
                                                                  .docType] ??
                                                              doc.docType,
                                                          style: const TextStyle(
                                                            fontWeight:
                                                                FontWeight.w700,
                                                          ),
                                                        ),
                                                        Text(
                                                          'Gửi ${formatDate(doc.uploadedAt)}',
                                                          style: Theme.of(
                                                            context,
                                                          ).textTheme.bodySmall,
                                                        ),
                                                      ],
                                                    ),
                                                  ),
                                                  IconButton(
                                                    onPressed: () =>
                                                        _deleteDoc(doc),
                                                    icon: Icon(
                                                      Icons.delete_outline,
                                                      color: palette.danger,
                                                    ),
                                                  ),
                                                ],
                                              ),
                                              if (doc.contentType !=
                                                  'application/pdf') ...[
                                                const SizedBox(height: 8),
                                                AuthImage(
                                                  '/api/me/party/documents/${doc.documentId}/file',
                                                  height: 140,
                                                ),
                                              ],
                                            ],
                                          ),
                                        ),
                                        const SizedBox(height: 8),
                                      ],
                                    ],
                                  ),
                          ),
                        ],
                      ),
                    ),
                  ],
                ],
              ),
            );
          },
        ),
      ),
    );
  }
}
