# CI release #26 — parking detail E2E

## Lỗi đã tái hiện

[Run 48516198113](https://github.com/Quana02/PropFlow/actions/runs/48516198113/job/149046803200), SHA `a4d9919630c32ccc812bd43267a53ba2345499e1`, lỗi tại bước Browser E2E. Build/unit/architecture/PostgreSQL, migration rehearsal và build/extract image trước đó đã đạt; publish bị bỏ qua do E2E lỗi.

Thông báo lỗi: `UI timeout (manager): !document.querySelector('.parking-progress')&&document.querySelector('.parking-notice[role=status]')?.textContent.includes('Đã cập nhật')`, tại `tests/frontend/parking-real-qa.cjs:28` trước sửa. Cảnh báo Node.js của action không phải bước gây thất bại.

Đã publish API/Web Release từ tree `f0ea3661` (khớp tree main trên), chạy lại test thật `DirectoryExcelRealE2ETests.Real_excel_download_upload_preview_commit_postgresql_export_and_independent_read` với PostgreSQL loopback, TLS và browser riêng. Trước sửa test lỗi đúng selector/thông báo như CI. Receipt xác nhận database fixture đã xóa, tiến trình và cổng đã giải phóng sau lượt lỗi.

## Nguyên nhân và sửa

Giao diện mới chuyển thao tác chọn ô sang `/operations/parking/{areaId}/spaces/{spaceId}`. Test vẫn chờ `.parking-notice` và form giá `.parking-space-price-editor` của trang cũ. Đây là lệch bài kiểm thử với UI đã được merge; không phải lỗi migration hoặc cập nhật trạng thái bị từ chối.

Chỉ sửa `tests/frontend/parking-real-qa.cjs`:

- Xác nhận đúng route chi tiết ô; chờ `.space-detail[aria-busy=false]` và `.space-notice[role=status]` sau cập nhật trạng thái.
- Mở **Chỉnh niêm yết → Cho bán**, nhập giá qua form `parking-offer-price`, lưu và chờ kết quả thật.
- Giới hạn selector từ chối Admin vào `.purchase-work .purchase-reject`, tránh chọn nhầm phần điều khoản có cùng class.
- Giữ kiểm tra API/DB trạng thái `IN_USE`, giá 12.500.000, listing, phiên bản cũ 409, truy cập Resident/Manager 403, lịch sử, responsive, lỗi kho lưu trữ 503, worker hết hạn, hủy và xóa bản nháp giải phóng ô tức thời. Không xóa assertion, không tăng timeout và không thay API bằng mock.

## Kiểm thử

- Cú pháp Node: đạt.
- JavaScript: 109/109 đạt.
- Parking-only real E2E sau sửa: đạt. API/Web Release thật, PostgreSQL thật, đăng nhập thật, không request interception/API doubles. Kiểm tra đủ Manager/Resident/Admin, lưu trạng thái/giá, tạo/từ chối/hủy/xóa draft và giữ chỗ. Không gọi thành công provider Cloudinary/SePay thật; kho lưu trữ chưa cấu hình được kiểm bằng lỗi 503 và khả năng thử lại.
- Lượt đủ năm nhóm CI `parking,remote,utility,guide,knowledge`: đạt, không skip; dùng cùng cờ lựa chọn nhóm như CI. Bao gồm thao tác theo vai trò, lọc/pagination, bảo vệ dữ liệu và kiểm tra phản hồi API thật.

Bằng chứng: `artifacts/release-48516198113-diagnosis/`, gồm lỗi CI, TRX trước/sau sửa và receipt. Chi tiết browser/server/database ở thư mục run được ghi bởi `artifacts/excel-real-e2e/latest-run.json`.

Hai receipt sau sửa đều xác nhận `passed`, `fixtureDropped`, `processesStopped`, `portsReleased`; không API doubles, không request interception. Bản sao receipt và kết quả đủ năm nhóm lưu trong `ci-all-after-receipt.json`, `ci-all-after-result.json`.

Không thay code nghiệp vụ, workflow hoặc package. Không ghi AWS hay dữ liệu demo; chưa deploy. Phần thông báo Accountant/Admin tiếp tục tạm dừng theo yêu cầu người dùng. Cần đưa bản sửa test vào main và chạy release cho SHA mới; chạy lại run #26 với SHA cũ sẽ vẫn dùng test cũ.
