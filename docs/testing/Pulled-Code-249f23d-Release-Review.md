# Kiểm tra code pull 249f23d — 02/12/2026

**LOCAL TARGETED QA PASS. GITHUB CI / GHCR / AWS DEPLOYMENT BLOCKED, chưa thực hiện.** Đây là kết quả mới, không dùng receipt deploy tháng 11 để xác nhận bản hiện tại.

## Phạm vi

HEAD và upstream tại thời điểm kiểm: `249f23d3ed5b10d238d6e762bb4a5227e48a9683`, branch `feature/fe02-resident-management`. Baseline review `32b0e4a...HEAD`: commit baseline đã bao gồm các sửa lỗi của bản AWS trước. Review parking purchase/contract/invoice, emergency call Answer/RINGING, utility outbox/insights và UI/nav liên quan. Không tìm thấy conflict marker. Không nâng package/runtime.

## Standards

Hai vị trí mới dùng native select thay shared control đã được đổi sang `PropFlowSelect`: chọn nhân viên bàn giao ở ParkingPurchases và chọn tháng UtilityInsights. Giữ nguyên xử lý nghiệp vụ và cơ chế bấm Áp dụng. Review backend độc lập không tìm thấy blocker có bằng chứng trong ownership, locking/unique constraints và outbox thuộc phạm vi mới. Runtime DB role cần quyền trên ba bảng mới; tooling release đã đưa grant vào cùng transaction migration.

## Spec

Review độc lập không tìm thấy blocker có bằng chứng trong các yêu cầu FE-13/utility đã đối chiếu. Migration cuộc gọi chủ động đổi CONNECTING chưa ConnectedAt sang RINGING, tăng revision và xóa media flags; đã rehearsal bằng PostgreSQL thật. Test signaling không chứng minh thoại xuyên hai mạng; TURN/audio inter-network chưa được xác minh trong đợt này.

## Sửa test cũ

Test chat vẫn đòi gửi nội dung draft riêng cho Manager trái với hotfix bảo mật trước đây: sửa kỳ vọng để xác nhận draft không lọt ra, giữ test message/typing/revocation. Các test cuộc gọi cũ được thêm bước Manager Answer trước media-connected/signal. Cập nhật metadata index RINGING, số project/hub mới, fixture DI của shell, weather/tooltip assertions theo UI hiện tại. Deadline cố định 01/12 trong test ký hợp đồng được thay bằng ngày tương lai tính từ UtcNow. Không sửa production logic để làm test cũ xanh.

## Kết quả mới

| Nhóm | Kết quả | Bằng chứng local |
|---|---:|---|
| Build sau sửa | PASS, 0 lỗi | artifacts/pull-249-fixed-build2.log; các build fixture tiếp theo PASS |
| Unit | 1.505 PASS, 1 SKIP | artifacts/pull-249-unit-pass.log; artifacts/excel-qa/pull-249-unit-pass.trx |
| Architecture | 64 PASS | artifacts/pull-249-architecture-green.log |
| PostgreSQL integration chọn theo thay đổi | 253 PASS, 1 SKIP | artifacts/pull-249-integrations-green.log |
| Bảo vệ mail/queue | 9 PASS | artifacts/pull-249-mail-safety.log |
| Phân quyền thanh toán/cấu hình SePay | 6 PASS | artifacts/pull-249-payment-authorization-retry.log |
| JavaScript | 105 PASS | artifacts/pull-249-js-final.log |
| Migration bốn context, chạy SQL hai lần | PASS, fixture đã drop | artifacts/pull-249-migration-rehearsal.log |
| Browser Web/API/PG thật | PASS | artifacts/excel-real-e2e/run-20261202T004459Z-1752c028/receipt.json và browser-result.json |
| Workflow YAML/actionlint | PASS cú pháp | .github/workflows/verified-release.yml; không tương đương chạy Actions |
| Python deploy script | PASS AST Python 3.10 và streamed checksum | Chưa thực thi Docker/server deployment |

SKIP: SePay database flow opt-in trong unit suite; temporary database interruption opt-in trong integration suite. Không tính hai bài này là PASS. Đây là targeted regression, không tuyên bố đã chạy mọi bài toàn repository hay hệ thống hoàn toàn không còn bug.

Lượt phân quyền thanh toán đầu tiên bị sandbox chặn kết nối testhost sau 90 giây, 0 bài thực thi (artifacts/pull-249-payment-authorization.log). Đã chạy lại ngoài sandbox trên cùng PostgreSQL fixture an toàn: cả 6 bài PASS, không gọi provider/SMTP thật.

Browser thật đăng nhập các role fixture, kiểm parking create/edit/publish/status/409/history, quyền Resident, Admin hợp đồng create/update/stale409/delete và chọn tháng utility của Manager/Accountant. Các trang liên quan kiểm 390/768/1440px, light/dark; không JS/console error hoặc tràn ngang trong receipt. Utility chọn tháng chưa tự gọi API, chỉ submit mới gọi query tháng được chọn. Không API double/request interception. 25 bảng bảo vệ giữ nguyên qua hành trình đọc; fixture bị drop, API/Web/browser đã dừng và cổng 58166/58167 được giải phóng.

Browser receipt này không chạy lại toàn bộ import Excel hoặc gửi OTP/SePay thật; không dùng tên method Excel để suy diễn các hành trình đã chạy. Không kiểm full purchase/handover có provider ký hợp đồng và thanh toán thật. Visual đã xem screenshot utility mobile/light; ảnh khác được tạo để đối chiếu, không cam kết toàn bộ chi tiết pixel.

## Mail guard

`FinanceEmailWorker` vẫn có guard địa chỉ reserved example/invalid và defer queue mà không nối SMTP/không fake SentAt. Các test mới chạy kiểm riêng công tắc FinanceEmail so với SMTP auth, địa chỉ reserved, queue và lỗi gửi. Không đổi SMTP/secret, không gửi email thật, không chứng minh Gmail hiện còn quota. Guard không chặn địa chỉ Gmail thật theo yêu cầu trước của chủ dự án.

## File của đợt sửa này

Tracked modifications:

```text
.gitignore
src/PropFlow.Web.Client/Features/Facility/Components/ParkingPurchases.razor
src/PropFlow.Web.Client/Features/UtilityInsights/Pages/UtilityInsightsManagement.razor
tests/PropFlow.ArchitectureTests/EfCoreMetadataTests.cs
tests/PropFlow.ArchitectureTests/ModuleBoundaryTests.cs
tests/PropFlow.IntegrationTests/AuthenticationFlowTests.ActiveCall.cs
tests/PropFlow.IntegrationTests/AuthenticationFlowTests.ActiveChat.cs
tests/PropFlow.IntegrationTests/AuthenticationFlowTests.CallPhases.cs
tests/PropFlow.IntegrationTests/AuthenticationFlowTests.cs
tests/PropFlow.UnitTests/AppShellLifetimeTests.cs
tests/PropFlow.UnitTests/AuthenticationUiTests.cs
tests/PropFlow.UnitTests/CompactNavigationTests.cs
tests/PropFlow.UnitTests/RemoteOnlineSignAuthorizationTests.cs
tests/PropFlow.UnitTests/UtilityInsightUiTests.cs
tests/frontend/directory-excel.real-e2e.cjs
tests/frontend/parking-real-qa.cjs
```

File mới cần commit cùng được liệt kê chính xác trong `docs/deployment/cicd-guided-release.md`. Không stage toàn bộ các file untracked cũ.

## Phần triển khai còn thiếu

Workflow CI được chuẩn bị vì repository chưa có pipeline tại đầu tác vụ. Chưa commit/push, chưa đăng ký workflow trên main, chưa có image GHCR hoặc Actions receipt. SSH AWS timeout dù đã thêm IP; public support contacts vẫn HTTP200. Không đổi AWS/DB demo/secrets trong tác vụ. Cần chủ dự án đưa commit có phạm vi lên GitHub, chạy workflow, rồi mới hướng dẫn dùng đúng digests trên server theo tài liệu deployment.

### Chốt nguồn phát hành: main

Checkpoint dưới đây ghi trạng thái trước lần chạy CI đầu tiên; kết quả mới được bổ sung ở cuối báo cáo.

Chủ dự án tự push. Workflow chỉ chấp nhận chạy từ `refs/heads/main` và SHA đã thuộc lịch sử `origin/main` (fetch đầy đủ lịch sử); image labels, release bundle và receipt server ghi `main`. Server từ chối image/bundle không có nguồn này trước khi dừng API. Đã chạy các block Bash thật trên Git fixture tạm: chấp nhận main/tổ tiên main; từ chối dev, SHA sai định dạng, feature chưa merge và checkout khác SHA. Fixture đã dọn. Actionlint và Python 3.10 syntax PASS. Chưa chạy workflow trên GitHub; kiểm nhãn không thay thế việc review đúng Actions run/digests.

### CI lần 1 — lỗi khởi tạo PostgreSQL đã sửa local

Main sau merge PR161: `a1ea3ecf5d5ba6d8d637e2ab428cc62cc869e622`. [Run 46785300896](https://github.com/Quana02/PropFlow/actions/runs/46785300896) thất bại tại Initialize containers; các bước checkout/build/test/publish chưa chạy, không có AWS deployment.

Log Docker gốc: `unknown shorthand flag: 'U' in -U`, exit125. Image PostgreSQL đã pull thành công. Nguyên nhân là `services.postgres.options` dùng nháy đơn quanh health command: runner truyền raw process arguments, khiến `-U` tách thành Docker create flag. Đổi sang nháy kép; không đổi image/phiên bản PostgreSQL hoặc giảm health check. Lỗi upload artifact sau đó là hệ quả chưa có output; chỉ chạy upload khi có artifact, vẫn giữ chế độ error nếu upload thực sự được yêu cầu mà không có file.

Kiểm thử hồi quy `tests/deployment/Verify-PostgresServiceOptions.ps1` dùng Docker CLI thật qua `ProcessStartInfo.Arguments`, thêm `--help` để không liên hệ daemon hoặc tạo container. Trước sửa tái hiện đúng exit125/unknown -U; sau sửa PASS. Actionlint và diff-check PASS. Chưa xác minh container healthy trên runner GitHub sau sửa; cần chủ dự án commit/push workflow, test và báo cáo, merge dev → main rồi chạy workflow mới với SHA mới, publish_images=false. Re-run jobs của run cũ không nhận file sửa mới.

### CI lần 2 — font OCR trên Linux

[Run 46786691028](https://github.com/Quana02/PropFlow/actions/runs/46786691028), main `345b3f9dfa97e4173bed43d34bb3fff64e2e4a09`: PostgreSQL/container, main guards, SDK và build PASS. Unit: 1.504 PASS, 1 FAIL, 1 SKIP. Test lỗi `Asphalt_plan_keeps_real_bay_rows_separate_from_zebra_crossings_and_planted_islands` chờ A01–A05 nhưng nhận P-001–P-005. Các gate sau unit chưa chạy; chưa publish/deploy.

Tái hiện cùng DLL/SDK8.0.314: Windows PASS, Ubuntu24.04 WSL FAIL đúng assertion. Probe Skia Linux cho Arial, Segoe UI và DejaVu Sans đều trả typeface rỗng, GlyphCount0, MeasureText0 và không có pixel chữ. Đây là ảnh hưởng của native font manager, không phải PostgreSQL hay quota AI. Test tự vẽ ảnh bằng font hệ thống nên đầu vào bị thiếu chữ; production OCR cũng tạo template qua cùng font manager rỗng.

Sửa: nhúng DejaVu Sans regular/bold có giấy phép vào PropertyAssets, nạp trực tiếp bằng SKData để luôn có template; giữ thêm font hệ thống khi có glyph. Test tạo ảnh bằng font nhúng, bảo đảm nhãn thực sự có chữ và vừa crop, giữ nguyên assertion A01–A05 và các kiểm tra hình học/human review. Không nâng package/runtime, không đổi endpoint/permission/schema/SMTP/SePay. Giấy phép và hash font nằm trong `src/Modules/PropertyAssets/Fonts/`.

Đã xác minh bản sửa cùng pull0728c24: unit suite Windows và Linux đều1.505 PASS/1SKIP, nhóm parking Linux68PASS và browser thật PASS; chi tiết tại `docs/testing/Pulled-Code-0728c24-Release-Review.md`. Chưa báo GitHub CI PASS cho commit sửa mới vì các sửa vẫn chưa commit/push.
