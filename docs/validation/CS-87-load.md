# CS-87 — Cách chạy kiểm thử tải

Công cụ `backend/tools/CrabShare.Load` bắn HTTP thật, không giả lập số.

```powershell
dotnet run -c Release --project backend/tools/CrabShare.Load -- --base-url http://localhost:5233 --users 100 --rounds 5 --pause 1000 --batch MA_LO --output docs/validation/CS-87-load-results.md
```

Ca API phổ biến: mỗi người dùng mở lần lượt health, danh sách Lô, trại công khai, quy cách, tiêu chuẩn phân loại, chi tiết một Lô và số cua còn đặt được; nghỉ trung bình `--pause` mili giây giữa hai lần gọi và lặp `--rounds` vòng. `--pause 0` là bắn liên tục. Đạt khi p95 của từng request tối đa 1 giây và không có request lỗi.

Ca quyết toán: một lần tính qua `POST /api/admin/batches/{code}/settlements`. Đạt khi lệch đối soát bằng 0. Mốc 100 nhà đầu tư cần một Lô đã chốt đủ 100 `capital_share`. Token không ghi vào lệnh: đặt `CRABSHARE_ADMIN_TOKEN` trong môi trường của phiên chạy. Thiếu dữ liệu thì dòng đó ghi Bỏ qua, không tính là Đạt.

Ca 50 checkout song song đã bỏ vì API niêm yết và giỏ hàng lẻ không còn. Chống bán vượt khi đặt đồng thời được kiểm bằng test có SQL Server trong `CrabShare.Api.Tests`.
