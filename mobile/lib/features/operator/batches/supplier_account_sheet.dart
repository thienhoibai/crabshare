import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/validation/vn_validators.dart';
import '../../account/data/payout_repository.dart';
import '../data/operator_extended_repository.dart';

/// Khai tài khoản ngân hàng của nhà cung cấp cua để CrabShare chuyển tiền cua thẳng; Admin xác minh khi duyệt Lô.
/// Trả về true khi đã lưu.
Future<bool?> showSupplierAccountSheet(BuildContext context, {required String batchCode, required String supplierName}) =>
    showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => SupplierAccountSheet(batchCode: batchCode, supplierName: supplierName),
    );

class SupplierAccountSheet extends ConsumerStatefulWidget {
  const SupplierAccountSheet({super.key, required this.batchCode, required this.supplierName});
  final String batchCode;
  final String supplierName;

  @override
  ConsumerState<SupplierAccountSheet> createState() => _SupplierAccountSheetState();
}

class _SupplierAccountSheetState extends ConsumerState<SupplierAccountSheet> {
  final _form = GlobalKey<FormState>();
  final _number = TextEditingController();
  late final _holder = TextEditingController(text: widget.supplierName);
  String? _bankCode;
  bool _saving = false;
  String? _error;

  @override
  void dispose() {
    _number.dispose();
    _holder.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (_saving || !_form.currentState!.validate()) return;
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      await ref.read(operatorExtendedRepositoryProvider).saveSupplierAccount(
            widget.batchCode,
            PayoutInput(bankCode: _bankCode!, accountNo: _number.text.trim(), accountHolderName: _holder.text.trim()),
          );
      if (mounted) Navigator.of(context).pop(true);
    } catch (e) {
      if (mounted) {
        setState(() {
          _saving = false;
          _error = apiErrorMessage(e);
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return Padding(
      padding: EdgeInsets.fromLTRB(20, 16, 20, 20 + MediaQuery.viewInsetsOf(context).bottom),
      child: Form(
        key: _form,
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text('Tài khoản nhà cung cấp', style: text.titleLarge),
              const SizedBox(height: 4),
              Text(widget.supplierName, style: text.bodySmall),
              const SizedBox(height: 16),
              DropdownButtonFormField<String>(
                initialValue: _bankCode,
                isExpanded: true,
                decoration: const InputDecoration(labelText: 'Ngân hàng'),
                items: [
                  for (final b in vnBanks)
                    DropdownMenuItem(value: b.code, child: Text('${b.code} — ${b.name}', overflow: TextOverflow.ellipsis)),
                ],
                onChanged: _saving ? null : (v) => setState(() => _bankCode = v),
                validator: (v) => v == null ? 'Vui lòng chọn ngân hàng.' : null,
              ),
              const SizedBox(height: 14),
              TextFormField(
                controller: _number,
                enabled: !_saving,
                maxLength: 30,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(labelText: 'Số tài khoản', counterText: ''),
                validator: (v) => isValidAccountNo((v ?? '').trim()) ? null : 'Số tài khoản cần từ 4 đến 30 chữ số.',
              ),
              const SizedBox(height: 14),
              TextFormField(
                controller: _holder,
                enabled: !_saving,
                maxLength: 150,
                decoration: const InputDecoration(labelText: 'Tên chủ tài khoản', counterText: ''),
                validator: (v) => (v ?? '').trim().isEmpty ? 'Vui lòng nhập tên chủ tài khoản.' : null,
              ),
              const SizedBox(height: 10),
              Text(
                'QC nhận cua xong, CrabShare chuyển tiền cua thẳng vào tài khoản này trong 24 giờ.',
                style: text.bodySmall,
              ),
              if (_error != null) ...[
                const SizedBox(height: 10),
                Text(_error!, style: TextStyle(color: AppPalette.of(context).danger)),
              ],
              const SizedBox(height: 16),
              FilledButton(onPressed: _saving ? null : _save, child: Text(_saving ? 'Đang lưu…' : 'Lưu tài khoản')),
            ],
          ),
        ),
      ),
    );
  }
}
