# FE-13 — Thông báo riêng cho căn hộ

Phạm vi triển khai được người dùng chấp thuận ngày 09/12/2026: gửi cho **một căn hộ** từ màn hình chi tiết căn hộ hiện có. Chọn nhóm căn hộ và màn hình lịch sử tổng hợp chưa thuộc giai đoạn này.

Đây là phần mở rộng FE-13 theo yêu cầu trực tiếp trong chat; không tự tạo UC mới trong catalogue 56 UC.

## Thao tác

Manager có `MANAGE_OPERATIONS` mở chi tiết căn hộ → **Gửi thông báo**. Căn hộ, tầng, người liên quan và người nhận được xác định sẵn từ dữ liệu hiện hành. Manager nhập tiêu đề/nội dung rồi gửi. Đóng bằng X giữ bản soạn trong component; **Hủy bỏ** xóa bản soạn. Không đóng khi bấm nền ngoài. Chuyển sang căn khác không mang bản soạn của căn trước theo.

Nếu dữ liệu căn hộ/người nhận/tài khoản thay đổi kể từ lúc mở form, server trả `notice_context_changed`; form giữ nội dung, tải lại người nhận để Manager kiểm tra rồi gửi lại. Mã yêu cầu giúp cùng lần gửi không tạo trùng khi thử lại do lỗi mạng.

## Người nhận

Áp dụng quy tắc hiện có để mở tài khoản, nhưng xét riêng căn hộ được gửi:

- Hồ sơ cư dân ACTIVE là chủ sở hữu hiện hành; hoặc chủ hộ TENANT đang cư trú nếu căn chưa có chủ sở hữu hiện hành.
- Phải liên kết tài khoản ACTIVE có vai trò RESIDENT mới tạo thông báo in-app.
- Email lấy từ Authentication, cần hợp lệ và đã xác minh; địa chỉ mẫu/reserved bị chặn. Email không đủ điều kiện không ngăn tạo in-app.
- Thành viên hộ và các hồ sơ liên quan khác vẫn được ghi trong snapshot lịch sử, nhưng không mặc nhiên là người nhận.

Nguồn sở hữu do Apartments đọc; nguồn cư trú do Residents đọc; tài khoản/email do Authentication đọc qua public contracts. Communication không đọc DbContext của module khác.

## Lưu trữ và hiển thị

Migration `20261209044516_AddApartmentNotices` thêm hai bảng thuộc schema `communication`: `apartment_notices`, `apartment_notice_recipients`. Lưu snapshot căn hộ, chủ sở hữu, quan hệ hộ, người nhận, người gửi và thời điểm theo timezone chung cư; lưu notification và hàng đợi email cùng transaction.

Thông báo in-app gửi riêng theo UserId, có mã căn hộ trong tiêu đề và mở chi tiết tại trung tâm thông báo cư dân hiện có. Chỉ Manager đủ quyền và chính tài khoản nhận đã lưu mới đọc được chi tiết; cư dân không nhận danh sách người khác. Snapshot lịch sử không đổi khi dữ liệu gốc đổi sau đó. Email được mã hóa bằng ASP.NET Data Protection; snapshot API chỉ chứa email che bớt. Giữ key Data Protection trên ổ bền vững theo cấu hình server hiện có.

## Email

Dùng cấu hình `FinanceMailOptions`/SMTP hiện có và chạy ở server. Đóng tab sau khi server đã xác nhận lưu không hủy hàng đợi. Khi SMTP chưa bật, email giữ trạng thái chờ. Trước mỗi lần gửi kiểm tra lại tài khoản, liên kết đúng cư dân, email xác minh và hash email ban đầu; không tự gửi sang email đã thay đổi.

`ACCEPTED` chỉ có nghĩa SMTP đã chấp nhận, không bảo đảm vào hộp thư hay đã đọc. Lỗi tạm có backoff, tối đa 5 lần tự thử. Kết quả không xác định hoặc lease gửi hết hạn chuyển `UNKNOWN`, không tự gửi lại để tránh trùng. Manager có thể yêu cầu thử lại `FAILED`/`RETRY`; không thử lại `ACCEPTED`/`UNKNOWN`. Kết quả in-app và email được theo dõi riêng trong lịch sử căn hộ.

## Kiểm chứng trước phát hành

Các test mới dùng EF InMemory, readonly ports và SMTP giả; không gửi email thật. Phải chạy migration và kiểm tra khóa đồng thời trên PostgreSQL ở môi trường kiểm thử trước production. Không dùng kết quả InMemory để khẳng định hành vi khóa PostgreSQL đã được kiểm chứng.
