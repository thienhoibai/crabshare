/// "Lô Cua gạch tháng 12"; tên đã mở đầu bằng "Lô" thì giữ nguyên. Cùng cách gọi với `lotLabel` của web.
String lotLabel(String title) => _startsWithLot.hasMatch(title) ? title : 'Lô $title';

final _startsWithLot = RegExp(r'^lô\s', caseSensitive: false, unicode: true);
