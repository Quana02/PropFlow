# Kiểm tra bản pull d6fd62f1 — 11/12/2026

## Phạm vi

So sánh `git diff c3f36496...d6fd62f1`: 37 file, tập trung tra cứu lịch sử mua/thuê ô đỗ, hồ sơ cư dân, gỡ luồng đăng ký xe/bàn giao và kiểm tra bản nháp khi Gemini không khả dụng. Mốc trước là commit đã kiểm thử trong chat. Không deploy, chạy migration hoặc thay đổi dữ liệu AWS. Diff không có migration/model snapshot mới; hai SQL demo seed trong bản pull không được chạy trên dữ liệu thật.

## Standards

- Sửa hai lỗi biên dịch test sau đổi contract: fixture `ParkingPurchaseView` còn truyền các trường xe/bàn giao đã gỡ; test phục hồi bảo trì còn dùng biến `slotAfterExit` đã bị xóa. Giữ nguyên kiểm tra invoice cọc và việc phục hồi ô đã mua.
- Sửa lệch múi giờ giữa tra cứu theo bãi và hồ sơ theo cư dân. API `ParkingResidentsPage` bổ sung `TimeZoneId` tùy chọn, lấy từ nguồn timezone chung cư như API theo bãi; giao diện dùng cùng nguồn để hiển thị ngày. Hai regression đã fail trước sửa: thiếu timezone trên JSON endpoint và hiển thị sai ngày mua gần ranh giới nửa đêm. Sau sửa đều đạt.
- Chẩn đoán được nguồn làm lệch fingerprint thanh toán từng xuất hiện trong lượt review trước: fixture chỉ tắt worker ở host phụ, còn host gốc `AuthDatabaseFixture` vẫn có worker ghi thông báo/email vào cùng database test. Áp dụng cùng cấu hình tắt nguồn ghi nền cho cả hai host, giữ nguyên mọi assertion dữ liệu thanh toán/công nợ và thêm regression kiểm tra hai host. Hàng đợi SMTP auth trong bộ nhớ không ghi dữ liệu tài chính, và `IAuthEmail` vẫn được thay bằng transport test.

## Spec

- Sửa fallback hỏi lặp họ tên khách khi cư dân đã bổ sung tên như `Cao Văn An` hoặc `Alex Smith`: nhánh tên bổ sung trước đây phụ thuộc danh sách họ cố định. Chấp nhận câu bổ sung chỉ chứa tên, không tự điền tên vào đơn; vẫn yêu cầu tên nếu câu bổ sung chỉ là ngày, màu xe, thời lượng lưu trú hoặc chưa biết tên. Hai positive regression fail trước sửa; negative regression bảo vệ thông tin còn thiếu.
- Giữ nguyên cơ chế xác nhận gửi đơn của cư dân, quyền truy cập các API mới, lọc quyền sử dụng ô đỗ và snapshot lịch sử. Không gọi Gemini thật trong kiểm thử lỗi provider.
- Có hai chênh lệch tài liệu trong bản pull: `FE-04-Parking-Workspace.md` vẫn mô tả API đăng ký xe/phân công/bàn giao vừa bị gỡ có chủ đích; `FE-05-Voice-Draft-Review.md` chưa mô tả `available=true` của kiểm tra bằng quy tắc dự phòng. Ghi nhận là khoảng trống đặc tả, không tự phục hồi tính năng đã bị tác giả gỡ hoặc coi fallback là kết quả thành công của Gemini.

## Kiểm thử và giới hạn

| Bộ kiểm tra | Kết quả |
|---|---|
| Unit toàn bộ sau sửa | 1.637 đạt, 1 SePay PostgreSQL opt-in bỏ qua |
| Integration PostgreSQL/HTTP/UI theo cấu hình `tests/postgres.runsettings` | 331 đạt, 1 E2E thông báo căn hộ opt-in bỏ qua; không lỗi |
| Architecture | 64/64 đạt |
| JavaScript | 109/109 đạt |
| Browser Web WASM + API fixture | Manager, cư dân gửi yêu cầu mua, cư dân xem ô đã mua: cả 3 đạt |
| E2E Web/API Release + PostgreSQL thật | Đạt 9 nhóm scenario: bãi đỗ/ký/hủy/hết hạn, contract, utility, guide, knowledge và Staff assets; không API double |
| Publish API/Web Release | Đạt; 2 cảnh báo nullable đã có trong query tra cứu mới, không nâng package |

Bằng chứng tại `artifacts/pull-review-d6fd62f1/`. Unit còn cảnh báo BL0006 đã có trong test render của bảo trì. Test Gemini dùng provider giả 503 và lời bổ sung thực tế; không kiểm chứng độ chính xác Gemini sống bằng API trả phí.

Hai lượt integration chạy song song class gặp timeout khi `DROP DATABASE ... WITH (FORCE)` trong cleanup PostgreSQL; test thông báo chạy riêng đạt. Lượt cuối dùng `tests/postgres.runsettings` có sẵn để tuần tự hóa class dùng cluster test chung, vẫn giữ các ca concurrency nội bộ. Không tăng timeout hoặc bỏ kiểm tra nghiệp vụ để che lỗi.

Kiểm thử trình duyệt có phân biệt Web WASM với API fixture và E2E Web/API/PostgreSQL thật. Không gọi SePay/SMTP thật hoặc gửi thông báo thử cho cư dân production. Không thể suy ra toàn hệ thống không còn mọi bug chỉ từ phạm vi kiểm thử này.

E2E receipt tại `artifacts/excel-real-e2e/run-20261210T190122Z-0d5ad172/receipt.json`: database fixture đã xóa, tiến trình đã dừng, cổng đã giải phóng; 25 bảng được bảo vệ giữ nguyên. Ba database test còn sót do timeout trước đó đã được dọn sau khi xác minh đúng marker của hai lượt test trong tác vụ và không còn kết nối. Không dọn database không rõ sở hữu hoặc tiến trình của người dùng.

Standards: ba nhóm lỗi được sửa (build fixture, timezone, nguồn ghi nền trong fixture thanh toán). Spec: một lỗi hỏi lặp tên được sửa; hai chênh lệch tài liệu được ghi nhận ở trên. Không có migration mới, không push/deploy trong tác vụ này.
