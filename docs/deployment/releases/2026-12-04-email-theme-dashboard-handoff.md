# Bàn giao email, theme và dashboard — 04/12/2026

Theo lựa chọn của chủ dự án: chủ dự án tự push, merge vào `main` và chạy workflow. Agent chưa push, chưa merge và chưa thay đổi production.

## Bản mã nguồn

Code nằm trên nhánh `feature/fe02-resident-management` tại workspace gốc. Bản kiểm thử trước đó được dựng riêng trên `origin/main` tại `77a0650ff14569b97fe3ffd15d71b2a2a0f89262`; toàn bộ 91 file đã được chuyển về nhánh feature và đối chiếu nội dung. Nhánh/worktree tạm `codex/email-theme-dashboard-release` đã được loại bỏ theo yêu cầu. Các tài liệu triển khai đang chỉnh khác được giữ nguyên.

Lỗi gốc: form hồ sơ chỉ cập nhật email của Residents, còn OTP đọc email đã xác minh của Authentication. Nay Manager nhập một email ngay trong form hồ sơ; cư dân xác minh địa chỉ mới, rồi hai module cập nhật nguyên tử và thu hồi phiên cũ. OTP ký hợp đồng gắn với email hiện hành, nên mã của email cũ không dùng lại được. Sau commit, outbox gửi thông báo bỏ liên kết đến email cũ; có retry khi SMTP lỗi.

Đã sửa màu theo theme website cho OTP, ký hợp đồng, tài chính, điều hướng và thành phần dùng chung; thêm favicon SVG/PNG nền trong suốt theo logo được cung cấp. Hai thẻ dashboard cư dân cùng chiều rộng và chiều cao trên desktop; mobile xếp dọc.

Kiểm thử PostgreSQL thật đã phát hiện và sửa thêm lỗi audit mở local transaction trong ambient transaction của luồng đổi email. Source write và audit dùng chung giao dịch; ca cố ý làm audit lỗi xác nhận không lưu dữ liệu và không gửi OTP.

## Kiểm chứng

- Build solution cuối: 0 lỗi; 40 cảnh báo BL0006 từ các test render Blazor hiện có.
- Unit: 1.542 đạt, 1 bỏ qua (SePay cần database đã migrate riêng).
- Architecture: 64 đạt. JavaScript: 109 đạt.
- HTTP/PostgreSQL Auth, đổi email và audit: 286 đạt, 1 bỏ qua (ca chủ động dừng cluster riêng có yêu cầu cấu hình khác).
- Nhóm email/outbox, ký hợp đồng, Excel, support contacts: 66/66 đạt trên PostgreSQL 18.4 với ICU Unicode. Có kiểm tra cả năm role, OTP trước/sau đổi email, thu hồi phiên, uniqueness/concurrency, rollback và retry thư cũ. Nhóm này giao nhau với nhóm Auth; không cộng hai số như tổng test khác nhau.
- Chrome: 12 tổ hợp theme ký/tài chính/SePay, 12 tổ hợp form Manager render thật, 12 tổ hợp chat/staff/accountant và 36 tổ hợp dashboard đạt. Kiểm tra độ tương phản, theme hệ điều hành khác theme web, không tràn ngang, hai thẻ bằng nhau và chân thẻ thẳng hàng.
- Diễn tập nâng cấp 6 schema: áp dụng SQL idempotent hai lần, giữ tài khoản/challenge và các dữ liệu cũ; bảng thư mới rỗng. Fixture diễn tập tự xóa.

Hai ca Excel từng thất bại trên cluster QA locale `C` do phép chuyển chữ hoa tiếng Việt của PostgreSQL. Tạo lại QA với ICU và chạy lại toàn bộ nhóm 66 ca đều đạt; không sửa ứng dụng để che lỗi môi trường.

Log ở `artifacts/main-*.log` tại workspace gốc; TRX và ảnh đã được giữ tại `artifacts/feature-transfer-20261204-163645/`. Không gửi SMTP thật, không sửa email dữ liệu thật. Browser theme dùng CSS build thật và form render thật trong harness riêng; chưa phải thao tác end-to-end qua toàn bộ website đã đăng nhập. CI trên `main` còn phải chạy các gate Docker/API/Web/browser hiện có. Kết quả này không phải cam kết tuyệt đối mọi lỗi có thể xảy ra đều đã được loại bỏ.

## Chủ dự án push và merge

Mở PowerShell tại thư mục gốc PropFlow, chạy:

```powershell
git log -1 --oneline
git push -u origin feature/fe02-resident-management
```

Tạo PR với **base: main**, **compare: feature/fe02-resident-management**, xem diff và merge. Không deploy từ nhánh code; không dùng `git add .` tại workspace gốc đang có công việc khác.

Lấy SHA sau merge mà không cần đổi nhánh workspace:

```powershell
git fetch origin main
git rev-parse origin/main
```

## Chạy workflow trên main

Mở [Verified PropFlow release](https://github.com/Quana02/PropFlow/actions/workflows/verified-release.yml) → **Run workflow**:

1. **Use workflow from: main**.
2. **release_commit**: SHA đầy đủ 40 ký tự vừa lấy từ `origin/main`.
3. **publish_images: false** cho lượt kiểm tra. Chờ toàn bộ job xanh; nếu đỏ phải xử lý nguyên nhân.
4. Chạy lại cùng SHA với **publish_images: true**. Job kiểm tra lại trước khi publish chính image đã kiểm.
5. Giữ link run xanh và artifact `verified-release-<SHA>-<run-id>` chứa digest API/Web, `source-commit.txt`, `migrations.json`, SQL và TRX.

Workflow đã thêm nhóm đổi email/outbox/audit và browser theme/dashboard. Bundle nay có schema `auth` và migration `20261204082251_UnifyResidentEmailAndDetachNotices`; script apply đã thêm kiểm tra và quyền DML cho `auth.email_change_notice_outbox`. Không bỏ qua migration này khi deploy API mới.

Publish image chưa thay đổi AWS. Bước server dùng đúng hai digest và bundle của run xanh theo [runbook](../cicd-guided-release.md), có backup và kiểm tra dữ liệu/health. Chỉ bắt đầu apply sau khi đối chiếu đúng SHA trên `main`; không chạy script hoặc digest từ nhánh feature.

Kiểm tra dọn tiến trình: hai PostgreSQL QA do tác vụ tạo đã dừng; cổng 60970 và toàn bộ cổng browser harness đã giải phóng. Không còn API/Web/testhost/Chrome thuộc tác vụ. Evidence: `artifacts/main-process-cleanup.json`, `artifacts/main-browser-port-cleanup.json`.
