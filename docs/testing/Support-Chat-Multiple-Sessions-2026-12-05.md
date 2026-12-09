# FE-13 — Manager nhận nhiều phiên chat, 05/12/2026

## Chẩn đoán AWS, chỉ đọc

Theo thông tin người dùng cung cấp, kiểm tra metadata của `resident1` cho thấy tin nhắn mới đã được lưu trong phiên WAITING chưa có Manager. Phiên cũ đã CLOSED. Manager đang bật sẵn sàng và online nhưng còn phiên ACTIVE với `VoKhoa`, có tin mới trong cùng thời điểm kiểm tra. Không đọc nội dung chat, mật khẩu; không đóng/gán/sửa phiên thật. Do quy tắc cũ một Manager chỉ nhận một ACTIVE, đây là chặn phân công theo nghiệp vụ cũ, không phải mất tin do phiên trước đã kết thúc.

Người dùng yêu cầu cập nhật: Manager được nhận nhiều phiên đồng thời; cư dân hoặc Manager vẫn chủ động kết thúc từng phiên, không tự đóng vì mất kết nối. Yêu cầu được ghi tại đặc tả FE-13 tương ứng.

## Thay đổi

- Bỏ điều kiện Manager phải không có phiên ACTIVE khi ghép hàng chờ. Giữ sẵn sàng, heartbeat, role/quyền, ưu tiên cuộc gọi khẩn cấp, phân phối theo lần nhận gần nhất và khóa giao dịch chống gán trùng.
- Migration `20261205100000_AllowConcurrentManagerSupportChats` đổi unique index ACTIVE theo Manager thành index không unique. Giữ unique theo cư dân, không thay hàng dữ liệu. Down không xóa/đóng phiên để ép khôi phục unique index; nếu nhiều ACTIVE tồn tại, PostgreSQL từ chối downgrade.
- Availability thêm trường tùy chọn `ActiveConversationCount`; giữ `ActiveConversationId` cho consumer cũ, chọn phiên cập nhật gần nhất theo thứ tự ổn định, không dùng SingleOrDefault khi có nhiều phiên.
- Thanh trạng thái hiển thị số hội thoại và nhận thêm/tạm dừng; link mở hộp thư để chuyển giữa các phiên. Không ép chuyển khỏi hội thoại đang xem khi có tin mới.
- CI chạy thêm toàn bộ test support-chat PostgreSQL/SignalR. Release bundle liệt kê `supportedBaselines` từ lịch sử migration đã biết; script vẫn từ chối baseline ngoài danh sách, nhận đúng checkpoint AWS trước migration mới. Projection emergency cũ chỉ dùng khi thật sự chưa áp AddEmergencyCallAnswer.

## Kiểm thử

- Trước sửa: test Manager nhận nhiều phiên thất bại đúng `Expected ACTIVE, Actual WAITING` (`artifacts/support-chat-diagnosis/multi-red.trx`).
- Sau sửa: **1.590 unit PASS, 1 SKIP**, 0 FAIL. Bao gồm render trạng thái nhiều phiên, pause chỉ chặn nhận mới, ngắt kết nối không đóng phiên và cư dân/Manager đóng độc lập.
- **20 integration PASS**, PostgreSQL thật và HTTP/SignalR: hai cư dân đồng thời cùng Manager, không gán trùng, không đọc/gửi chéo phiên, realtime của phiên mới sau Manager kết thúc phiên cũ, idempotency, receipts/recall/hide, resident uniqueness và model snapshot khớp migration.
- Rehearsal migration sáu context trên DB riêng có ownership marker: chạy SQL idempotent hai lần; phiên ACTIVE cũ giữ nguyên checksum, tạo được phiên ACTIVE thứ hai cùng Manager sau nâng cấp; dữ liệu auth/parking/knowledge giữ nguyên, không queue mail. Fixture được xóa sau kiểm tra.
- Chrome headless layout fixture: 1366/820/390/320px, light/dark và dark attribute, không tràn/lỗi assertion; browser/server fixture cleanupComplete. Đây là kiểm layout cách ly, không phải E2E đầy đủ hai trình duyệt đăng nhập ứng dụng production.
- Build module/API/Web và các test project đạt; **64 architecture tests PASS**. Lần build solution đầu thiếu assets ArchitectureTests trong artifacts riêng, đã phục hồi và build/test project này thành công; không coi lần build đầu là PASS. Có warning NU1900 do không lấy được metadata NuGet, không nâng package.

Evidence: `artifacts/support-chat-diagnosis/`, `artifacts/support-chat-multi-*.log`, `artifacts/excel-qa/support-chat-multi-*.trx`. Không thay dữ liệu/phiên/mail AWS. Key SSH tạm đã xóa, key gốc giữ nguyên.

## Chưa phát hành

Các thay đổi hiện ở local. Chưa commit/push/merge, chưa áp migration hoặc deploy AWS. CI đầy đủ của commit merge mới và smoke production cần chạy trong lượt phát hành. Không xác nhận hệ thống hết mọi bug.
