import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import 'app_ui.dart';

class VnProvince {
  const VnProvince({
    required this.code,
    required this.name,
    required this.lat,
    required this.lng,
    required this.wards,
  });

  final int code;
  final String name;
  final double lat;
  final double lng;
  final List<String> wards;

  factory VnProvince.fromJson(Map<String, dynamic> j) => VnProvince(
    code: (j['code'] as num).toInt(),
    name: j['name'] as String,
    lat: (j['lat'] as num).toDouble(),
    lng: (j['lng'] as num).toDouble(),
    wards: ((j['wards'] as List?) ?? const []).cast<String>(),
  );
}

class VnAddressValue {
  const VnAddressValue({
    this.provinceName = '',
    this.wardName = '',
    this.streetLine = '',
  });

  final String provinceName;
  final String wardName;
  final String streetLine;

  VnAddressValue copyWith({
    String? provinceName,
    String? wardName,
    String? streetLine,
  }) => VnAddressValue(
    provinceName: provinceName ?? this.provinceName,
    wardName: wardName ?? this.wardName,
    streetLine: streetLine ?? this.streetLine,
  );
}

final vnProvincesProvider = FutureProvider<List<VnProvince>>((ref) async {
  final raw = await rootBundle.loadString('assets/data/vn-admin-2025.json');
  final list = jsonDecode(raw) as List<dynamic>;
  return [
    for (final item in list)
      VnProvince.fromJson(Map<String, dynamic>.from(item as Map)),
  ];
});

String _norm(String text) {
  const from =
      'àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ';
  const to =
      'aaaaaaaaaaaaaaaaaeeeeeeeeeeeiiiiiooooooooooooooooouuuuuuuuuuuyyyyyd';
  var s = text.trim().toLowerCase();
  for (var i = 0; i < from.length; i++) {
    s = s.replaceAll(from[i], to[i]);
  }
  return s;
}

String _stripPrefix(String s) =>
    s.replaceFirst(RegExp(r'^(?:tinh|thanh pho|tp\.?)\s+'), '');

VnProvince? findVnProvince(List<VnProvince> provinces, String? rawProvince) {
  if (rawProvince == null || rawProvince.trim().isEmpty) return null;
  final q = _stripPrefix(_norm(rawProvince));
  for (final p in provinces) {
    final full = _norm(p.name);
    if (full == _norm(rawProvince) || _stripPrefix(full) == q) return p;
  }
  return null;
}

VnAddressValue parseVnAddress(
  List<VnProvince> provinces,
  String? addressLine,
  String? province,
) {
  final matched = findVnProvince(provinces, province);
  final raw = (addressLine ?? '').trim();
  if (matched == null) {
    return VnAddressValue(provinceName: province?.trim() ?? '', streetLine: raw);
  }
  for (final ward in matched.wards) {
    final suffix = ', $ward';
    if (raw.toLowerCase().endsWith(suffix.toLowerCase())) {
      return VnAddressValue(
        provinceName: matched.name,
        wardName: ward,
        streetLine: raw.substring(0, raw.length - suffix.length).trim(),
      );
    }
  }
  return VnAddressValue(provinceName: matched.name, streetLine: raw);
}

String composeVnAddress(String streetLine, String wardName) {
  final s = streetLine.trim();
  final w = wardName.trim();
  if (w.isEmpty) return s;
  if (s.isEmpty) return w;
  return s.toLowerCase().endsWith(w.toLowerCase()) ? s : '$s, $w';
}

/// Bộ chọn địa chỉ 2 cấp Việt Nam 2025 (34 Tỉnh/Thành → Phường/Xã/Đặc khu + Số nhà/đường).
class VnAddressPickerField extends ConsumerWidget {
  const VnAddressPickerField({
    super.key,
    required this.value,
    required this.onChanged,
    required this.streetController,
    this.streetLabel = 'Số nhà, đường / ấp, khóm',
  });

  final VnAddressValue value;
  final ValueChanged<VnAddressValue> onChanged;
  final TextEditingController streetController;
  final String streetLabel;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final provincesAsync = ref.watch(vnProvincesProvider);
    final provinces = provincesAsync.asData?.value ?? const <VnProvince>[];
    final matched = findVnProvince(provinces, value.provinceName);
    final wards = matched?.wards ?? const <String>[];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _PickerButton(
          label: 'Tỉnh / Thành phố *',
          value: value.provinceName.isEmpty
              ? 'Chọn Tỉnh / Thành phố'
              : value.provinceName,
          empty: value.provinceName.isEmpty,
          onTap: provinces.isEmpty
              ? null
              : () async {
                  final picked = await _pickFromList(
                    context,
                    title: 'Chọn Tỉnh / Thành phố',
                    items: [for (final p in provinces) p.name],
                    current: value.provinceName,
                  );
                  if (picked != null) {
                    onChanged(
                      value.copyWith(provinceName: picked, wardName: ''),
                    );
                  }
                },
        ),
        const SizedBox(height: 12),
        _PickerButton(
          label: 'Phường / Xã / Đặc khu *',
          value: value.wardName.isNotEmpty
              ? value.wardName
              : matched == null
              ? 'Chọn Tỉnh / Thành phố trước'
              : 'Chọn Phường / Xã / Đặc khu',
          empty: value.wardName.isEmpty,
          onTap: matched == null || wards.isEmpty
              ? null
              : () async {
                  final picked = await _pickFromList(
                    context,
                    title: 'Phường / Xã — ${matched.name}',
                    items: wards,
                    current: value.wardName,
                  );
                  if (picked != null) {
                    onChanged(value.copyWith(wardName: picked));
                  }
                },
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: streetController,
          maxLength: 220,
          decoration: InputDecoration(
            labelText: streetLabel,
            hintText: 'Số nhà, tên đường / ấp, khóm…',
            counterText: '',
          ),
          onChanged: (s) => onChanged(value.copyWith(streetLine: s)),
          validator: (v) =>
              (v == null || v.trim().isEmpty) ? 'Nhập địa chỉ chi tiết' : null,
        ),
      ],
    );
  }

  Future<String?> _pickFromList(
    BuildContext context, {
    required String title,
    required List<String> items,
    required String current,
  }) {
    return showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => _SearchListSheet(
        title: title,
        items: items,
        current: current,
      ),
    );
  }
}

class _PickerButton extends StatelessWidget {
  const _PickerButton({
    required this.label,
    required this.value,
    required this.empty,
    required this.onTap,
  });

  final String label;
  final String value;
  final bool empty;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(AppRadius.chip),
      child: InputDecorator(
        decoration: InputDecoration(
          labelText: label,
          suffixIcon: const Icon(Icons.keyboard_arrow_down_rounded),
        ),
        child: Text(
          value,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(
            color: empty ? palette.inkMuted : palette.ink,
            fontWeight: empty ? FontWeight.w400 : FontWeight.w600,
          ),
        ),
      ),
    );
  }
}

class _SearchListSheet extends StatefulWidget {
  const _SearchListSheet({
    required this.title,
    required this.items,
    required this.current,
  });

  final String title;
  final List<String> items;
  final String current;

  @override
  State<_SearchListSheet> createState() => _SearchListSheetState();
}

class _SearchListSheetState extends State<_SearchListSheet> {
  String _query = '';

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final q = _norm(_query);
    final filtered = q.isEmpty
        ? widget.items
        : [
            for (final item in widget.items)
              if (_norm(item).contains(q)) item,
          ];

    return FractionallySizedBox(
      heightFactor: 0.78,
      child: Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(20, 14, 12, 8),
            child: Row(
              children: [
                Expanded(
                  child: Text(
                    widget.title,
                    style: Theme.of(context).textTheme.titleLarge,
                  ),
                ),
                IconButton(
                  onPressed: () => Navigator.of(context).pop(),
                  icon: const Icon(Icons.close_rounded),
                ),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(20, 0, 20, 10),
            child: TextField(
              autofocus: widget.items.length > 20,
              decoration: const InputDecoration(
                hintText: 'Tìm nhanh (không cần gõ dấu)…',
                prefixIcon: Icon(Icons.search_rounded),
              ),
              onChanged: (v) => setState(() => _query = v),
            ),
          ),
          const Divider(height: 1),
          Expanded(
            child: filtered.isEmpty
                ? const EmptyState(
                    icon: Icons.search_off_rounded,
                    title: 'Không tìm thấy kết quả phù hợp',
                  )
                : ListView.separated(
                    itemCount: filtered.length,
                    separatorBuilder: (_, _) => const Divider(height: 1),
                    itemBuilder: (_, i) {
                      final item = filtered[i];
                      final selected = item == widget.current;
                      return ListTile(
                        title: Text(
                          item,
                          style: TextStyle(
                            fontWeight: selected
                                ? FontWeight.w700
                                : FontWeight.w500,
                            color: selected ? palette.accentText : palette.ink,
                          ),
                        ),
                        trailing: selected
                            ? Icon(Icons.check_rounded, color: palette.accent)
                            : null,
                        onTap: () => Navigator.of(context).pop(item),
                      );
                    },
                  ),
          ),
        ],
      ),
    );
  }
}
