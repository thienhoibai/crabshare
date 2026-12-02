# Xác nhận vị trí Trại 1

Đối chiếu tài liệu chính thức ngày 2026-12-02.

## Các luồng tham khảo

- **Airbnb** cho chủ nhà nhập và chọn địa chỉ gợi ý, bổ sung chi tiết địa chỉ, rồi kiểm tra ghim. Nếu ghim lệch, chủ nhà kéo bản đồ đến đúng vị trí. Đây là ví dụ gần nhất với việc khai báo một địa điểm cố định. [Airbnb Resource Center](https://www.airbnb.com/resources/hosting-homes/a/how-to-add-your-location-358)
- **Uber** gợi ý điểm đón từ GPS và cho khách tìm địa chỉ hoặc tên tòa nhà khác. Sau khi đặt xe, khách có thể nhập địa chỉ mới hoặc kéo ghim trong vùng cho phép, rồi xác nhận. Thao tác xác nhận giúp chốt điểm gặp thực tế. [Uber Help](https://help.uber.com/riders/article/updating-your-pick-up-location---?nodeId=a07378ea-2906-42f8-b7c0-dd8060656488)
- **Google Maps** cho người dùng tìm địa chỉ để báo ghim sai. Khi thêm địa chỉ còn thiếu, người dùng đưa điểm cần thêm vào giữa bản đồ, nhập địa chỉ rồi gửi. Luồng này minh họa cách đặt điểm thủ công khi bản đồ thiếu địa chỉ. [Google Maps Help](https://support.google.com/maps/answer/10010575?hl=en-4)

## CrabShare hiện tại

- **Yêu cầu đã ghi nhận.** Địa chỉ Trại 1 là thông tin vị trí bắt buộc khi đăng ký Operator. Chia sẻ vị trí thiết bị là tùy chọn và biểu mẫu không có ô nhập vĩ độ, kinh độ. BR-021 yêu cầu tọa độ trại để tính khoảng cách. BR-084 tính khoảng cách từ điểm xuất hàng của Lô đến địa chỉ giao và dùng bán kính giao hàng để lọc Lô. [Bối cảnh nghiệp vụ](business-context.md) · [BR-021 và BR-084](reference/business-rules-v1.5.md)
- **Hành vi trong mã nguồn.** Sau khi hồ sơ được duyệt, chủ hồ sơ có thể mở mục xác nhận vị trí Trại 1. Bản đồ mở theo tâm tỉnh nếu nhận diện được tỉnh. Người dùng chạm bản đồ hoặc dùng GPS nếu đang ở trại, rồi chọn **Lưu vị trí** để tạo hoặc cập nhật địa điểm trại. [Điểm vào sau duyệt](../web/src/features/operator/OperatorRegistration.tsx) · [Màn hình xác nhận vị trí trại](../web/src/features/operator/PrimaryFarmLocation.tsx)
- Commit **1f1d5ca** bổ sung lọc trực tiếp xã/phường và tìm địa chỉ trên bản đồ ở luồng địa chỉ giao hàng. Tìm kiếm trả về mức số nhà, đường hoặc xã/phường, trong đó kết quả cấp xã/phường chỉ là vị trí ước lượng. Kết quả đưa bản đồ đến khu vực gợi ý và xóa điểm đã chọn để người dùng đặt lại ghim trước khi lưu. [Tìm kiếm địa chỉ](../web/src/shared/party/addressSearch.ts) · [Ghim địa chỉ giao hàng](../web/src/features/customer/DeliveryPin.tsx)

## Đề xuất

Cho Operator **nhập địa chỉ khi đăng ký, rồi tìm và xác nhận ghim sau khi được duyệt**. Trong mục xác nhận vị trí Trại 1, dùng địa chỉ đã lưu để tìm trên bản đồ. Dùng kết quả số nhà hoặc đường làm điểm bắt đầu. Nếu chỉ tìm được xã/phường, hiển thị “Vị trí ước lượng theo xã/phường” và hướng người dùng đặt ghim đúng vị trí trại. Nếu không tìm được kết quả hoặc không có GPS, vẫn cho đặt ghim bằng tay. Khi người dùng chọn **Lưu vị trí**, lưu điểm đã xác nhận vào địa điểm Trại 1.

Điểm xuất hàng cần có tọa độ dùng được trước khi CrabShare tính khoảng cách hoặc xét bán kính giao hàng. Đề xuất này giữ quyền nộp hồ sơ bằng địa chỉ và để ngỏ phương án nhận đơn ngoài bán kính đang được thảo luận. [Các câu hỏi nghiệp vụ còn mở](business-open-questions.md)
