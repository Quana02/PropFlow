# Hợp nhất đổi email cư dân — 04/12/2026

## Quyết định và giao diện

Theo yêu cầu mới của người dùng, thay thế phương án tách hai lần đổi email ở lượt trước:

1. Manager chỉnh sửa một ô Email ngay trong form hồ sơ cư dân. Khi email khác email tài khoản, form yêu cầu xác nhận đã đối chiếu danh tính và nút hiện “Lưu và gửi mã xác minh”.
2. `PUT /api/v1/residents/{id}` lưu các thông tin hồ sơ khác và tạo yêu cầu xác minh; trả 202 khi đang chờ. Email trên hồ sơ giữ địa chỉ tài khoản hiện hành. Hồ sơ cũ đã lệch được đưa về địa chỉ hiện hành trong lúc xác minh địa chỉ mới.
3. Cư dân thấy yêu cầu đang chờ trong hồ sơ cá nhân, vào màn hình xác minh với email mới đã điền sẵn, chỉ đọc; chỉ nhập mật khẩu và mã OTP. Không nhập email lần nữa.
4. Xác minh thành công cập nhật email tài khoản và email hồ sơ trong cùng giao dịch, hủy mã khôi phục cũ, thu hồi phiên và yêu cầu đăng nhập lại.
5. Gửi thông báo đến **email tài khoản cũ**: “Tài khoản … không còn liên kết với địa chỉ email này”. Không đưa email mới hay OTP vào thông báo này.

Không còn form đổi email riêng trong danh sách tài khoản; danh sách dẫn về chính form hồ sơ. Resident Profile bỏ dòng email lặp trong khối hồ sơ cư trú, giữ một địa chỉ đang dùng trong khối tài khoản. Hồ sơ chưa liên kết tài khoản tiếp tục sửa email liên hệ thông thường.

## Giao dịch và xác minh

Authentication điều phối qua contract công khai `IResidentProfileEmailChange`; Residents giữ validation, uniqueness và persistence hồ sơ. Không truy cập DbContext của module khác. Thao tác lưu hồ sơ đã liên kết dùng cùng khóa tài khoản với xác minh, tránh ghi đè email vừa xác minh bằng dữ liệu cũ. Callback lưu hồ sơ tham gia TransactionScope PostgreSQL hiện có của Authentication.

Challenge lưu email đích và snapshot email hồ sơ, mã vẫn chỉ lưu hash. Khi xác minh kiểm tra mật khẩu, hạn/số lần thử, quyền hiện hành của Manager, trạng thái/liên kết cư dân, uniqueness ở cả hai module và snapshot hồ sơ. Mã sai, hết hạn, bị thay thế, email bị chiếm hoặc hồ sơ thay đổi không cập nhật email tài khoản và không tạo thông báo hoàn tất.

Địa chỉ đã trùng email tài khoản được xác minh có thể dùng để đồng bộ lại hồ sơ mà không gửi OTP thừa. Thông tin hồ sơ khác có thể đã lưu khi yêu cầu được tạo; email mới vẫn chờ xác minh. Nếu đưa thư OTP vào hàng đợi thất bại, challenge bị hủy, email chưa đổi.

## Thông báo email cũ

Áp dụng cho cư dân và cả bốn role nội bộ tự đổi email: ADMIN, MANAGER, STAFF, ACCOUNTANT. Outbox được ghi trong giao dịch đổi email; dispatcher chỉ đọc bản ghi đã commit, khóa `FOR UPDATE SKIP LOCKED`, retry/backoff bằng envelope outbox dùng chung. Khóa duy nhất theo challenge và loại thông báo chống tạo bản ghi trùng khi gọi lại. SMTP dùng TLS và cấu hình mail hiện có; log không ghi địa chỉ, nội dung hoặc mã.

Không hoàn tác việc đổi email đã xác minh khi SMTP thông báo gặp lỗi. Outbox giữ trạng thái để thử gửi lại; sau số lần giới hạn chuyển Failed và ghi log. Theo tính chất SMTP, crash sau khi SMTP nhận nhưng trước khi ghi Delivered có thể dẫn đến gửi lại.

## Migration và triển khai

`20261204082251_UnifyResidentEmailAndDetachNotices` của Authentication thêm `target_email`, `profile_email` và bảng `auth.email_change_notice_outbox` cùng index uniqueness/retry. Migration và snapshot đã được EF kiểm tra khớp. Cần áp dụng migration khi triển khai. Chưa triển khai, chưa đổi dữ liệu server hoặc gửi thư thật trong tác vụ.

Các trường bổ sung tương thích request cũ: `identityCheckedInPerson` mặc định false; phản hồi pending thêm `newEmail`; danh sách tài khoản thêm pending email/hạn. API cũ khởi tạo yêu cầu được giữ để tương thích nhưng cũng đồng bộ hai email khi xác minh.

## Kiểm thử trên bản main hiện hành

Bản release đã được dựng trong worktree riêng trên `origin/main` tại `77a0650`, không triển khai từ nhánh feature. Xem [bàn giao và số liệu kiểm chứng cuối](../deployment/releases/2026-12-04-email-theme-dashboard-handoff.md).

Đã chạy HTTP/PostgreSQL thật: Manager lưu form → pending → xác minh → đồng bộ hai email + outbox; trùng email và audit lỗi đều rollback. Mã ký cũ bị từ chối, mã mới chỉ gửi đến địa chỉ đã xác minh cho cả năm role. Outbox có ca retry khi sender lỗi và không gửi khi chưa commit hoặc rollback. SMTP được thay bằng sender bắt giữ trong test, không gửi thư thật.

Kiểm tra browser dùng form Blazor render thật cùng CSS isolation build thật. Kiểm tra theme, độ tương phản và responsive; đây là harness UI, không phải chạy toàn bộ website end-to-end với dữ liệu production. Không có cam kết 100% hết mọi lỗi; workflow main phải đạt trước bước apply server.
