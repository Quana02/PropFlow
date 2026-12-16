# Kiểm tra code vừa pull — 10/12/2026

## Phạm vi

Mốc trước pull từ reflog: `bed4a55984cf67e159a1eefd1482e9b92803f7fd`; HEAD sau pull: `1513e0bf`. Diff `git diff bed4a559...HEAD`: 79 file, phần nghiệp vụ tập trung mua/thuê ô đỗ, chủ đầu tư duyệt, cọc, hóa đơn, ký và gia hạn. Không deploy hoặc ghi dữ liệu AWS trong tác vụ này. Các file local không liên quan đã có trước được giữ nguyên.

## Standards

- Sửa ô đã bán/đang thuê bị kẹt ở bảo trì. Domain chỉ cho phép thêm chuyển `MAINTENANCE → AVAILABLE`; listing, người mua/thuê và thời hạn giữ nguyên. Vẫn chặn Manager chuyển ô đã phân bổ sang `IN_USE`. UI cung cấp đường kết thúc bảo trì tương ứng.
- Sửa gate đối soát deployment chưa cập nhật migration: thêm projection cho 3 cột của `parking_spaces`, 13 cột của `parking_purchases` và `collection_closes_at` của hóa đơn. Chỉ bỏ cột chưa tồn tại trước nâng cấp; các cột đã tồn tại vẫn được bảo vệ ở lần phát hành sau.
- Thêm `parking_usage_renewals` vào allowlist bảng mới và cấp quyền runtime DML. Test PostgreSQL thực hiện INSERT/UPDATE/SELECT/DELETE dưới role runtime, không chỉ kiểm chuỗi SQL.
- CI rehearsal trước sửa thực sự lỗi `Old parking rows changed`. Sau sửa, nâng cấp sáu context hai lần liên tiếp đạt, fixture tự dọn.
- Test ký contract-only cũ thiếu nguồn kiểm tra thanh toán mới. Fixture hiện mô tả rõ giao dịch trực tiếp không cọc và ràng buộc đúng contract/buyer; production vẫn từ chối ký nếu thiếu nguồn kiểm tra thanh toán. Luồng cọc/thanh toán thật giữa các module được kiểm trong PostgreSQL test riêng.

Rà soát lại độc lập sau sửa: không phát hiện lỗi cụ thể mới trong các phần sửa trên.

## Spec

- Sửa nút **Thanh toán tiền cọc** bị đặt trong nhánh Manager/SOLD nhưng điều kiện con yêu cầu REQUESTED, nên không bao giờ xuất hiện. Chuyển về nhánh cư dân; có invoice thì mở đúng hóa đơn, chưa tạo thì hiện trạng thái chờ.
- Bốn ca regression mới đều fail trước sửa, pass sau sửa: hai ca render hóa đơn cọc đã có/chưa có; hai ca hoàn tất bảo trì ô đã bán/đang thuê. PostgreSQL kiểm thêm listing và snapshot giao dịch sau phục hồi.
- Giữ nguyên lựa chọn đăng ký trực tiếp hoặc đặt cọc. Không biến cọc thành bắt buộc. Thuê đang hoạt động không dùng phân công/bàn giao Staff là hành vi được bản pull kiểm thử chủ động, không tự thay đổi.
- Test trình duyệt cư dân được cập nhật selector ô đang mở đăng ký và chữ hoa/thường của trạng thái; test thực hiện gửi yêu cầu, thấy giữ chỗ và mở danh sách yêu cầu.

Giới hạn: `FE-04-Parking-Workspace.md` chưa mô tả đầy đủ nghiệp vụ thuê/cọc/duyệt/gia hạn mới. Phần mới được đối chiếu thêm theo API, UI, commit intent và test có trong bản pull; không tự bổ sung quy tắc nghiệp vụ chưa được quyết định.

## Kết quả kiểm thử

| Bộ kiểm tra | Kết quả |
|---|---|
| Unit toàn bộ sau sửa | 1.606 đạt, 1 bỏ qua do opt-in SePay DB |
| Unit bãi đỗ/ký hợp đồng sau sửa | 272 đạt, gồm 4 regression mới |
| Integration PostgreSQL bãi đỗ/ký/thanh toán HTTP | 28/28 đạt, không skip |
| BillingCycle đầy đủ, PostgreSQL + UI + mail loopback | 163/163 đạt, build 0 warning/error; khoảng 15 phút |
| Architecture | 64/64 đạt |
| JavaScript | 109/109 đạt |
| PostgreSQL deployment checksum/quyền runtime | 10/10 đạt |
| Rehearsal sáu schema, upgrade lặp hai lần | Đạt; owned fixture đã xóa |
| Browser Manager | Đạt; chọn ô/chi tiết, giá, bảo vệ bản đồ, mobile |
| Browser cư dân gửi yêu cầu | Đạt; request/giữ chỗ/danh sách yêu cầu |

Các build API/Web/integration/architecture dùng .NET SDK 8.0.314. Build integration không warning/error; unit còn warning BL0006 có sẵn ở MaintenanceReviewUiTests. Restore/build tool từng có cảnh báo truy cập dữ liệu NuGet audit; không nâng phiên bản package.

Một lượt payment-settings integration bị lệch fingerprint dữ liệu; lần chạy riêng, lần chạy lại cả nhóm và ba lượt riêng tiếp theo đều đạt. Đã đổi diagnostic snapshot thành fingerprint từng bảng để lần lỗi tiếp theo chỉ rõ bảng, không lộ nội dung. Chưa xác định được nguyên nhân gốc của hiện tượng không lặp lại; không coi đây là lỗi production đã được chứng minh hoặc hạ kiểm soát thanh toán để làm test xanh.

## Bằng chứng và giới hạn

TRX tại `artifacts/pull-review-1513e0bf/`; log `artifacts/pull-review-*.log`. Browser dùng API fixture và trình duyệt thật; PostgreSQL dùng database loopback riêng có marker sở hữu, tự tạo/xóa. Không gọi Gemini, SePay thật, không gửi email/notification thử cho cư dân thật và không thay hóa đơn/công nợ production.

Bộ BillingCycle bổ sung phát hiện fixture cũ thiếu IJSRuntime/DirectoryExcelApi/realtime và schema cư dân cho test HTTP giới hạn tầng; đã cập nhật fixture và assertion nhãn/link có icon theo UI hiện hành. Lượt đầu chạy rộng được dừng để chẩn đoán và database có marker sở hữu được xác minh rồi dọn; lượt cuối có giới hạn chờ từng ca hoàn tất đủ 163/163, không ca treo hoặc bị bỏ qua. Hai database cũ không marker tồn tại từ trước được giữ nguyên.

Đã dừng các MSBuild/compile worker do tác vụ tạo, kiểm tra các cổng ứng dụng/trình duyệt đã ghi nhận được giải phóng và không còn database BillingCycle có marker của lượt test. PostgreSQL dùng chung do người dùng chạy được giữ nguyên. Bằng chứng tổng hợp `artifacts/pull-review-1513e0bf/final-checks.json`.

Standards: 4 phát hiện chính về trạng thái vận hành và an toàn phát hành đã sửa; lỗi nặng nhất là gate deploy/migration không theo schema mới. Spec: 1 lỗi chính về nút thanh toán cọc đã sửa. Rà soát lại độc lập không còn phát hiện cụ thể trong các phần sửa. Giới hạn đặc tả và lần lệch snapshot không tái hiện lại được ghi ở trên.

Các sửa lỗi và kiểm thử được commit theo yêu cầu sau khi kiểm tra hoàn tất; chưa deploy.
