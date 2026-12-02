# Kiểm tra pull 0728c24 và tiếp tục CI — 02/12/2026

**LOCAL TARGETED QA PASS trên Windows/Linux và browser thật. Chưa chạy GitHub CI cho các sửa mới, chưa publish GHCR hoặc deploy AWS.**

HEAD local/upstream của nhánh `feature/fe02-resident-management`: `0728c24a7fccdfb1e8ca625ae96172dafe7e8dab`. Diff từ `ea3f6eb...HEAD` có chín file, thêm tour Manager/Staff/Admin và dùng chung tour với Resident. Không đổi backend, migration hay package trong phần pull. Main đọc từ GitHub vẫn `345b3f9dfa97e4173bed43d34bb3fff64e2e4a09`; code mới và các sửa chưa commit phải merge vào main trước phát hành.

## Standards

Review độc lập: **0 blocker có bằng chứng**. Tour dùng `openDialog` chung cho Escape, Tab và trả focus; lifecycle bỏ đăng ký Navigation.LocationChanged và dispose JS. Scope selector theo shell; chỉ Manager/Staff/Admin được bật trong AppShell, Accountant không nhận nút tour rỗng. Không thêm quyền hoặc dependency. Browser vẫn cần xác minh các mục nav ngoài viewport và đóng khi đổi route.

## Spec

Review độc lập: **0 finding có bằng chứng**, giới hạn theo ý định commit và hành vi Resident trước đó. Các selector khớp route/menu hiện có, mục không hiển thị bị bỏ khỏi tour. Không có đặc tả onboarding chính thức hoặc `docs/agents/issue-tracker.md`, nên không báo fully verified theo spec. Có thể bổ sung cấu hình skill bằng `/setup-matt-pocock-skills` để có nguồn issue/spec chuẩn cho các review sau; đây không phải điều kiện chặn việc kiểm thử hiện tại.

## Lỗi OCR Linux được giữ lại và sửa

CI lần2 đã build/container PASS nhưng một unit test ảnh thất bại. Đã tái hiện cùng SDK8.0.314 trên Ubuntu: font hệ thống Skia có GlyphCount0/MeasureText0 và không vẽ pixel chữ, làm cả test raster và template OCR thiếu glyph. Bản sửa nhúng font DejaVu regular/bold vào PropertyAssets, giữ thêm installed-font templates khi có. License/hash trong `src/Modules/PropertyAssets/Fonts/`. Không đổi public API, schema, nghiệp vụ hay package/runtime.

Ảnh tổng hợp trong test dùng font nhúng, có assertion chữ có độ rộng dương và nằm gọn trong crop; giữ nguyên nhãn A01–A05 và toàn bộ kiểm tra hình học/review. Production OCR không phụ thuộc OS font manager rỗng nữa.

## Kiểm thử mới

| Nhóm | Kết quả | Bằng chứng |
|---|---|---|
| Build code mới + sửa OCR | PASS, 0 lỗi; 42 warning có sẵn | artifacts/pull-0728-build.log |
| Unit Windows | 1.505 PASS, 1 SKIP | artifacts/pull-0728-unit-windows.log |
| Unit Ubuntu24.04 WSL | 1.505 PASS, 1 SKIP | artifacts/pull-0728-unit-linux.log |
| Parking vision trên Linux | 68 PASS | artifacts/pull-0728-parking-linux.log |
| JavaScript | 105 PASS | artifacts/pull-0728-js.log |
| API publish | PASS | artifacts/pull-0728-api-publish.log |
| Web publish sạch | PASS | artifacts/pull-0728-web-clean-publish.log |
| Browser thật Web/API/PostgreSQL | PASS | artifacts/pull-0728-real-browser.log |

SKIP là SePay database flow opt-in; không tính PASS. Hai suite Windows/Linux gồm cùng tập test, không cộng để suy diễn số kịch bản độc lập. Không gọi Gemini/SePay/SMTP thật, không thử quota Gmail, không viết DB demo.

Lượt publish đầu từ artifact cũ fail vì còn manifest chỉ tới ResidentQuickGuide.razor.js đã được chuyển sang Shared/Feedback. Đã publish vào artifacts/pull-0728-clean mới hoàn toàn, không sửa/xóa bin/obj của người dùng và không bỏ asset cần thiết. CI checkout/build mới sẽ dùng đường dẫn mới.

Browser receipt mới: `artifacts/excel-real-e2e/run-20261202T053829Z-aafe7672/receipt.json` và `browser-result.json`. Đăng nhập thật năm role; hoàn tất từng bước bốn tour Manager/Staff/Admin/Resident tại 390/768/1440px light/dark (24 tổ hợp), Back/Complete, Escape, Tab, reopen, Skip và đổi route bằng link nội bộ khi tour đang mở. Accountant không có nút tour. Kiểm card/footer nằm trong viewport, focus trả về trigger; không JS/console errors. Đã xem screenshot Manager mobile dark. Không tuyên bố pixel QA toàn bộ ảnh hoặc mọi loại bàn phím/trình duyệt.

Trong cùng hành trình, parking/contract/utility regression PASS. Không API doubles/request interception. 25 bảng bảo vệ giữ nguyên; fixture `propflow_excel_e2e_8ecfa50df4864971a4fcec3ed0d6fe7b` đã drop, host/browser đã dừng, cổng56945/56946 được giải phóng. Đây không phải full Excel import E2E dù tên method fixture chứa Excel; không gửi OTP/SePay/email thật.

## File cần commit khi xác minh hoàn tất

```text
.github/workflows/verified-release.yml
src/Modules/PropertyAssets/Infrastructure/Parking/ParkingPlanText.cs
src/Modules/PropertyAssets/PropFlow.Modules.PropertyAssets.csproj
src/Modules/PropertyAssets/Fonts/DejaVuSans.ttf
src/Modules/PropertyAssets/Fonts/DejaVuSans-Bold.ttf
src/Modules/PropertyAssets/Fonts/DejaVu-LICENSE.txt
src/Modules/PropertyAssets/Fonts/README.md
tests/PropFlow.UnitTests/ParkingVisionRecognitionTests.cs
tests/frontend/directory-excel.real-e2e.cjs
tests/frontend/quick-guide-real-qa.cjs
docs/testing/Pulled-Code-249f23d-Release-Review.md
docs/testing/Pulled-Code-0728c24-Release-Review.md
```

Chủ dự án tự commit/push và merge dev → main. Không stage toàn bộ file untracked cũ. Workflow chỉ nhận ref main và commit thuộc main; thêm feature `guide` vào browser gate. Sau merge lấy SHA mới, chạy workflow mới với publish_images=false. Chỉ sau CI đạt mới publish exact images và dùng digests để triển khai AWS.
