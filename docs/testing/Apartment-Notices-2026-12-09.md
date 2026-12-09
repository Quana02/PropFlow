# Kiểm thử thông báo riêng căn hộ — 09/12/2026

Phạm vi: [FE-13-Apartment-Notices](../requirements/FE-13-Apartment-Notices.md). Chưa deploy, không gửi email ra Internet, chưa sửa dữ liệu cư dân/hóa đơn trên AWS. SMTP thật chỉ kết nối tới bộ nhận test trên loopback.

## Kết quả đạt

| Nhóm | Kết quả |
|---|---|
| `ApartmentNoticeTests`, `ApartmentNoticePostgresTests`, `ApartmentNoticeSmtpTransportTests` | 25/25 |
| UnitTests lọc `ApartmentNoticeRenderingTests`, `NotificationBellRenderTests`, `ResidentAccount`, `CommunicationTests`, `PropFlowNoticeTests` | 45/45 |
| Toàn bộ ArchitectureTests | 64/64 |
| `ApartmentNoticeRealE2ETests` — Web/API/PostgreSQL/Chrome/SMTP loopback thật | 1/1 |
| Build API/Web qua các lệnh test | Thành công |
| EF `has-pending-model-changes` cho Communication | Không có drift |
| Sinh SQL từ migration trước đến `AddApartmentNotices` | Thành công |
| `git diff --check` cho src/tests | Thành công |

Hai test kiến trúc đã được cập nhật danh sách cho phép: thêm public contracts Apartments/Authentication và hai entity Communication mới; giữ kiểm tra không phụ thuộc implementation module khác, FK nội bộ Communication và unique key chống trùng.

Kiểm tra thực tế gồm: quyền Manager + permission; các role khác bị từ chối; cư dân khác không đọc được thông báo; snapshot không trả danh sách người khác cho cư dân; quy tắc chủ sở hữu/chủ hộ thuê theo căn, ngày cư trú; email mẫu/chưa xác minh/không hợp lệ; đổi email/khóa tài khoản/hủy liên kết trước khi worker gửi; chống gửi lặp cùng request ID; lỗi realtime không làm mất thông báo đã lưu; SMTP tạm lỗi có backoff; SMTP kết quả không rõ hoặc lease hết hạn không tự gửi trùng; form giữ nháp khi X, xóa khi Hủy bỏ; refresh người nhận sau 409; render escape nội dung; HTTP 204 của nút thử lại email.

## PostgreSQL thật — đã đạt

Đã bổ sung `ApartmentNoticePostgresTests` để áp toàn bộ migration Communication trên DB fixture riêng, kiểm tra hai lần publish đồng thời chỉ tạo một lần gửi và hai dispatcher không lấy trùng delivery.

Đã cấu hình `ConnectionStrings:PropFlowTestDatabase` trong user-secrets cho PostgreSQL loopback, database test `propflow_test`. Kết nối ứng dụng giữ nguyên. Test đã áp migration thật, xác nhận gửi đồng thời cùng request chỉ tạo một thông báo, hai dispatcher không lấy trùng email và fixture được dọn sau khi xong.

Chạy lại:

```powershell
dotnet test tests/PropFlow.IntegrationTests/PropFlow.IntegrationTests.csproj --filter FullyQualifiedName~ApartmentNoticePostgresTests --settings tests/postgres.runsettings
```

Fixture dùng tên ngẫu nhiên và marker sở hữu, kiểm tra đúng đích trước khi tạo/xóa, tự dọn database sau test; test concurrency dùng fake transport. `ApartmentNoticeSmtpTransportTests` dùng transport SMTP thật và bộ nhận chỉ lắng nghe loopback, xác nhận địa chỉ nhận, mã căn hộ và escape nội dung sau giải mã MIME.

## Lỗi phát hiện khi kiểm tra trình duyệt

Lượt đầu bắt được các thuộc tính HTML `disabled="sending"` khiến ô nhập/nút đóng bị khóa cố định. Đã đổi thành `disabled="@sending"`, thêm test xác nhận có thể nhập khi rảnh và khóa trong lúc gửi; điều chỉnh dấu bắt buộc nằm cùng dòng với nhãn.

## End-to-end thật — đã đạt

Tổng cộng **135 test liên quan đạt** (25 integration + 45 unit + 64 architecture + 1 real E2E). Bản API/Web publish Release thành công. Trình duyệt đăng nhập bằng tài khoản fixture thật, gọi HTTPS Kestrel API thật và đọc/ghi PostgreSQL, không thay fetch, không fake token/API.

Đã xác nhận:

- Manager mở form từ căn hộ `NOTICE-P01`, thấy người nhận có sẵn; nhập được nội dung, X giữ bản soạn, nền ngoài không đóng, Hủy bỏ xóa bản soạn.
- Dialog nằm trong viewport ở 390, 768, 1440 px; mỗi cỡ có ảnh sáng/tối, nội dung dài cuộn trong dialog.
- Cư dân đã mở trung tâm thông báo trước lúc gửi nhận được nội dung mới, mở chi tiết qua link trên UI; trạng thái đã đọc được lưu vào DB.
- Tài khoản cư dân của căn khác nhận 404 khi đoán ID; cư dân không được xem lịch sử Manager; DTO chi tiết của cư dân không lộ danh sách người khác.
- SMTP local nhận đúng một thư, đúng RCPT TO; worker ghi `ACCEPTED`. Nội dung giải mã MIME chứa đúng căn hộ và escape thẻ script. UI Manager hiển thị trạng thái email/đã đọc và một dòng lịch sử.
- Receipt xác nhận fixture bị xóa, API/Web/Node/Chrome dừng, cổng API/Web/SMTP giải phóng; không đổi AWS hoặc DB ứng dụng.

Bằng chứng local: `artifacts/apartment-notice-real-e2e/latest-run.json` trỏ tới thư mục chứa `receipt.json`, `browser-result.json`, `captured-notice.eml`, ảnh màn hình, bằng chứng mạng và danh sách PID/cổng. Chỉ chứa dữ liệu fixture.

Chạy lại E2E sau khi publish API/Web vào `artifacts/apartment-notice-real-api` và `artifacts/apartment-notice-real-web`:

```powershell
$env:PROPFLOW_RUN_APARTMENT_NOTICE_E2E = '1'
dotnet test tests/PropFlow.IntegrationTests/PropFlow.IntegrationTests.csproj --filter FullyQualifiedName~ApartmentNoticeRealE2ETests
Remove-Item Env:PROPFLOW_RUN_APARTMENT_NOTICE_E2E
```

## Giới hạn

Không xác nhận thư vào inbox/Gmail thực tế hoặc kết nối SMTP production. Kiểm tra này dùng bộ nhận local không có chức năng chuyển tiếp. Các testhost đã kết thúc; cổng loopback do test mở đã giải phóng (TIME_WAIT là kết nối đã đóng).
