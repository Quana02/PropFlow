# Kiểm tra bản pull 36f8656c — 11/12/2026

## Phạm vi

So sánh `git diff c7c900b3...36f8656c`: 17 file. Bản pull thêm lọc mua/thuê trong lịch sử ô đỗ, đồng bộ giao diện Kế toán với layout nội bộ, mở thời tiết cho Kế toán và đổi ô nhập chi phí Staff sang định dạng tiền dùng chung. Không có migration mới. Không deploy hay thay đổi dữ liệu AWS; không sửa bộ tài liệu Final Report trong tác vụ này.

## Standards

Rà độc lập theo quy tắc BE/FE chưa thấy lỗi quyền hoặc kiến trúc cụ thể trong diff ban đầu. Bộ lọc được validate ở Application, áp dụng trước đếm/phân trang. Weather trả thời tiết chung cư hiện hành, không mở quyền phân tích điện nước cho Accountant. Guard chống response cũ và kiểm tra giới hạn tiền trước gửi vẫn được giữ.

Bản sửa giữ phần định dạng thao tác gõ/xóa ở JavaScript, còn C# chỉ kiểm tra chuỗi tiền hoàn chỉnh. Không dùng số thực JavaScript để tính tiền, không đổi DTO hoặc quy tắc xác nhận thanh toán. URL module JS được đổi phiên bản để tránh dùng lại cache cũ.

## Spec

Test bổ sung phát hiện lỗi tiền: sau khi ô đang hiện `1.000.000`, dán `1.5` có thể thành `15` và vẫn gửi được. Formatter đoán thao tác từ chênh lệch chuỗi nên nhầm dấu thập phân của nội dung dán với dấu nhóm cũ; parser C# cũng lặp lại phép đoán này. Cùng lỗi có thể xảy ra ở đơn giá, form Kế toán thu tiền và cư dân báo chuyển khoản.

Trước sửa: hai ca kiểm tra JavaScript thất bại, đọc được `15` thay cho `1.5`; hai ca handler Staff chấp nhận chuỗi lẽ ra không hợp lệ. Bản sửa dùng `InputEvent.inputType`: gõ/xóa vẫn tự nhóm hàng nghìn, paste/drop kiểm tra toàn chuỗi. Bốn form Razor dùng parser nghiêm ngặt; input sai không giữ số tiền hợp lệ trước đó. Thêm xử lý null khi binding xóa ô tiền Staff.

Các test bổ sung kiểm tra payload decimal gửi API, số tiền 18 chữ số, giới hạn trên, xóa input và thay số hợp lệ bằng số thập phân/chữ/nhóm sai. Test tài chính kiểm tra cả đơn giá, thu tiền và báo chuyển khoản. CI được bổ sung các ca tiền C# và JavaScript vào gate có sẵn.

Lọc mua/thuê được kiểm thêm trên PostgreSQL thật, kết hợp ngày mua để bảo vệ query và pagination. Browser E2E được bổ sung layout Kế toán ở ba độ rộng, hai theme và sự kiện input tiền qua module JS thật.

## Kết quả

- Unit: 1.653 đạt, 1 ca PostgreSQL opt-in được bỏ qua theo cấu hình.
- Giao diện tài chính/Billing: 60/60 đạt.
- JavaScript: 115/115 đạt (109 frontend và 6 ca formatter tiền).
- Architecture: 64/64 đạt.
- Integration PostgreSQL lượt rộng: 365 ca, 363 đạt, 1 ca opt-in bỏ qua, 1 test cũ thất bại vì vẫn kỳ vọng Manager đổi email cư dân trực tiếp. Đã cập nhật test để xác nhận yêu cầu đổi email thiếu xác minh bị từ chối và không thay đổi dữ liệu, sau đó kiểm tra cập nhật hồ sơ với email đăng nhập hiện có. Email hồ sơ được chuẩn hóa chữ thường, email đăng nhập giữ nguyên. Chạy lại toàn bộ hai nhóm PropertyOperationsAuthorizationHttpTests và OwnEmailChangeHttpTests: 51/51 đạt. Không sửa code production để bỏ qua xác minh.
- E2E Release: đạt trên Web, Kestrel API và PostgreSQL thật; không dùng API giả. Kiểm tra các luồng ô đỗ, hợp đồng, quyền điện nước, quick guide, knowledge editor và giao diện Kế toán ở 1440/768/390, light/dark. Sự kiện dán tiền chạy qua module JS thật trên Chrome.
- API/Web Release build và publish thành công. API còn hai cảnh báo nullability có sẵn ở EfParkingStore; không có migration mới.

Bằng chứng ở `artifacts/pull-review-36f8656c/`. Receipt E2E: `artifacts/excel-real-e2e/run-20261211T011630Z-3f7806e0/receipt.json`; fixture database đã xóa, 25 bảng được bảo vệ không thay đổi, API/Web/browser đã dừng và cổng được giải phóng. Kiểm tra lại PID/cổng các lượt chạy local trước khi commit; không để server agent tạo chạy nền.

Các kết quả chỉ áp dụng cho phạm vi được kiểm tra, không khẳng định toàn hệ thống không còn mọi bug. Không gọi Gemini, SePay hoặc SMTP thật để kiểm tra trên dữ liệu cư dân production.
