import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';
import '../../shared/widgets/vn_address_picker.dart';
import 'data/sites_repository.dart';

/// Mở form thêm/sửa địa điểm nhận hàng (hoặc trại nuôi) ở bất kỳ nơi nào (Khách hàng, Đặt trước, Người nuôi).
Future<PartySite?> showSiteFormSheet(
  BuildContext context, {
  PartySite? site,
  String siteType = 'DeliveryAddress',
}) {
  return showModalBottomSheet<PartySite>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (ctx) => _SiteFormSheet(site: site, siteType: siteType),
  );
}

class _SiteFormSheet extends ConsumerStatefulWidget {
  const _SiteFormSheet({this.site, required this.siteType});
  final PartySite? site;
  final String siteType;

  @override
  ConsumerState<_SiteFormSheet> createState() => _SiteFormSheetState();
}

class _SiteFormSheetState extends ConsumerState<_SiteFormSheet> {
  final _formKey = GlobalKey<FormState>();
  final _name = TextEditingController();
  final _street = TextEditingController();
  final _contactName = TextEditingController();
  final _contactPhone = TextEditingController();

  VnAddressValue _address = const VnAddressValue();
  bool _touchedAddress = false;
  bool _isDefault = false;
  bool _saving = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    final s = widget.site;
    if (s != null) {
      _name.text = s.name;
      _street.text = s.addressLine;
      _contactName.text = s.contactName ?? '';
      _contactPhone.text = s.contactPhone ?? '';
      _isDefault = s.isDefault;
      _address = VnAddressValue(
        provinceName: s.province ?? '',
        streetLine: s.addressLine,
      );
    }
  }

  @override
  void dispose() {
    _name.dispose();
    _street.dispose();
    _contactName.dispose();
    _contactPhone.dispose();
    super.dispose();
  }

  Future<void> _submit(List<VnProvince> provinces) async {
    if (_saving || !_formKey.currentState!.validate()) return;
    final matched = findVnProvince(provinces, _address.provinceName);
    if (_address.provinceName.trim().isEmpty ||
        (_touchedAddress &&
            (matched?.wards.isNotEmpty ?? false) &&
            _address.wardName.trim().isEmpty)) {
      setState(() => _error = 'Vui lòng chọn Tỉnh/Thành phố và Phường/Xã.');
      return;
    }
    setState(() {
      _saving = true;
      _error = null;
    });

    try {
      final addrLine = composeVnAddress(_street.text, _address.wardName);
      final lat = matched?.lat ?? widget.site?.latitude;
      final lng = matched?.lng ?? widget.site?.longitude;
      final repo = ref.read(sitesRepositoryProvider);
      final saved = widget.site == null
          ? await repo.create(
              siteType: widget.siteType,
              name: _name.text,
              addressLine: addrLine,
              province: _address.provinceName,
              latitude: lat,
              longitude: lng,
              contactName: _contactName.text,
              contactPhone: _contactPhone.text,
              isDefault: _isDefault,
            )
          : await repo.update(
              widget.site!.siteId,
              siteType: widget.site!.siteType,
              name: _name.text,
              addressLine: addrLine,
              province: _address.provinceName,
              latitude: lat,
              longitude: lng,
              contactName: _contactName.text,
              contactPhone: _contactPhone.text,
              isDefault: _isDefault,
            );
      ref.invalidate(mySitesProvider);
      if (mounted) Navigator.of(context).pop(saved);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final provinces =
        ref.watch(vnProvincesProvider).asData?.value ?? const <VnProvince>[];
    if (widget.site != null && !_touchedAddress && provinces.isNotEmpty) {
      final parsed = parseVnAddress(
        provinces,
        widget.site!.addressLine,
        widget.site!.province,
      );
      if (_address.wardName.isEmpty && parsed.wardName.isNotEmpty) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (!mounted || _touchedAddress) return;
          setState(() {
            _address = parsed;
            _street.text = parsed.streetLine;
          });
        });
      }
    }

    return Padding(
      padding: EdgeInsets.fromLTRB(
        20,
        16,
        20,
        20 + MediaQuery.viewInsetsOf(context).bottom,
      ),
      child: SingleChildScrollView(
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      widget.site == null
                          ? 'Thêm địa điểm'
                          : 'Sửa ${widget.site!.name}',
                      style: Theme.of(context).textTheme.titleLarge,
                    ),
                  ),
                  IconButton(
                    onPressed: () => Navigator.of(context).pop(),
                    icon: const Icon(Icons.close_rounded),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _name,
                decoration: const InputDecoration(
                  labelText: 'Tên địa điểm *',
                  hintText: 'Ví dụ: Nhà hàng Hải Sản A, Kho Q.7…',
                ),
                validator: (v) =>
                    (v == null || v.trim().isEmpty) ? 'Nhập tên địa điểm' : null,
              ),
              const SizedBox(height: 12),
              VnAddressPickerField(
                value: _address,
                streetController: _street,
                onChanged: (next) => setState(() {
                  _touchedAddress = true;
                  _address = next;
                }),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _contactName,
                decoration: const InputDecoration(
                  labelText: 'Tên người liên hệ',
                ),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _contactPhone,
                keyboardType: TextInputType.phone,
                decoration: const InputDecoration(
                  labelText: 'SĐT liên hệ tại điểm này',
                ),
              ),
              const SizedBox(height: 8),
              SwitchListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('Đặt làm địa điểm mặc định'),
                value: _isDefault,
                onChanged: widget.site?.isDefault == true
                    ? null
                    : (v) => setState(() => _isDefault = v),
              ),
              if (_error != null) ...[
                const SizedBox(height: 8),
                Text(_error!, style: TextStyle(color: palette.danger)),
              ],
              const SizedBox(height: 14),
              FilledButton(
                style: FilledButton.styleFrom(backgroundColor: palette.accent),
                onPressed: _saving ? null : () => _submit(provinces),
                child: Text(
                  _saving
                      ? 'Đang lưu…'
                      : widget.site == null
                      ? 'Thêm địa điểm'
                      : 'Lưu địa điểm',
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Màn quản lý sổ địa điểm (`GET/POST/PUT/DELETE /api/me/sites`).
class SitesPage extends ConsumerWidget {
  const SitesPage({super.key, this.siteType = 'DeliveryAddress'});

  final String siteType;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final palette = AppPalette.of(context);
    final sitesAsync = ref.watch(mySitesProvider(siteType));

    Future<void> removeSite(PartySite site) async {
      final ok = await showConfirmSheet(
        context,
        title: 'Ngừng dùng ${site.name}?',
        message: 'Đơn đã đặt trước đó vẫn giữ nguyên địa chỉ lúc đặt.',
        confirmLabel: 'Ngừng dùng',
        danger: true,
      );
      if (ok == null || !context.mounted) return;
      try {
        await ref.read(sitesRepositoryProvider).remove(site.siteId);
        ref.invalidate(mySitesProvider);
        if (context.mounted) showAppToast(context, 'Đã ngừng dùng địa điểm.');
      } catch (e) {
        if (context.mounted) {
          showAppToast(context, apiErrorMessage(e), error: true);
        }
      }
    }

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<PartySite>>(
          value: sitesAsync,
          onRefresh: () => ref.refresh(mySitesProvider(siteType).future),
          header: Padding(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(
              title: siteType == 'DeliveryAddress'
                  ? 'Địa điểm nhận hàng'
                  : 'Địa điểm trang trại',
              trailing: FilledButton.icon(
                style: FilledButton.styleFrom(
                  backgroundColor: palette.accent,
                  minimumSize: const Size(44, 42),
                  padding: const EdgeInsets.symmetric(horizontal: 14),
                ),
                onPressed: () => showSiteFormSheet(context, siteType: siteType),
                icon: const Icon(Icons.add_rounded, size: 18),
                label: const Text('Thêm'),
              ),
            ),
          ),
          data: (list) => list.isEmpty
              ? ListView(
                  padding: const EdgeInsets.all(20),
                  children: [
                    const EmptyState(
                      icon: Icons.location_on_outlined,
                      title: 'Chưa có địa điểm nào',
                      message:
                          'Thêm địa điểm để dùng nhanh khi đặt trước hoặc thiết lập trại.',
                    ),
                    FilledButton.icon(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: () =>
                          showSiteFormSheet(context, siteType: siteType),
                      icon: const Icon(Icons.add_location_alt_outlined),
                      label: const Text('Thêm địa điểm đầu tiên'),
                    ),
                  ],
                )
              : ListView.separated(
                  padding: const EdgeInsets.fromLTRB(20, 14, 20, 32),
                  itemCount: list.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 10),
                  itemBuilder: (_, i) {
                    final s = list[i];
                    return AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              IconTile(
                                icon: Icons.location_on_rounded,
                                background: palette.accentSoft,
                                foreground: palette.accentText,
                                size: 40,
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(
                                      s.name,
                                      style: Theme.of(
                                        context,
                                      ).textTheme.titleMedium,
                                    ),
                                    if (s.isDefault)
                                      Text(
                                        'Địa điểm mặc định',
                                        style: TextStyle(
                                          fontSize: 12,
                                          fontWeight: FontWeight.w700,
                                          color: palette.success,
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 10),
                          Text(
                            '${s.addressLine}${s.province != null && s.province!.isNotEmpty ? ', ${s.province}' : ''}',
                            style: Theme.of(context).textTheme.bodyMedium,
                          ),
                          if ((s.contactName ?? '').isNotEmpty ||
                              (s.contactPhone ?? '').isNotEmpty) ...[
                            const SizedBox(height: 4),
                            Text(
                              [
                                if ((s.contactName ?? '').isNotEmpty)
                                  s.contactName!,
                                if ((s.contactPhone ?? '').isNotEmpty)
                                  s.contactPhone!,
                              ].join(' · '),
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: OutlinedButton.icon(
                                  onPressed: () => showSiteFormSheet(
                                    context,
                                    site: s,
                                    siteType: s.siteType,
                                  ),
                                  icon: const Icon(Icons.edit_outlined, size: 17),
                                  label: const Text('Sửa'),
                                ),
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: OutlinedButton.icon(
                                  style: OutlinedButton.styleFrom(
                                    foregroundColor: palette.danger,
                                  ),
                                  onPressed: () => removeSite(s),
                                  icon: const Icon(Icons.delete_outline, size: 17),
                                  label: const Text('Ngừng dùng'),
                                ),
                              ),
                            ],
                          ),
                        ],
                      ),
                    );
                  },
                ),
        ),
      ),
    );
  }
}
