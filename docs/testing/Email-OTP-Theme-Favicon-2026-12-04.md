> Cập nhật cuối: quy trình email hai bước riêng đã được thay bằng một quy trình trong form hồ sơ. PostgreSQL thật đã được kiểm thử; xem [bàn giao cuối](../deployment/releases/2026-12-04-email-theme-dashboard-handoff.md). Các giới hạn thiếu PostgreSQL ở phần lịch sử dưới đây không còn là trạng thái cuối.

# Email nhận OTP, chế độ sáng/tối và favicon — 04/12/2026

> Phương án tách thao tác đổi email trong báo cáo lượt đầu dưới đây đã được thay thế theo yêu cầu tiếp theo của người dùng. Xem [luồng email hợp nhất](Unified-Resident-Email-Change-2026-12-04.md) cho hành vi hiện hành và migration mới.

## Kết luận

Người dùng xác nhận đã sửa email tại chi tiết hồ sơ cư dân của Manager. API FE-02 chỉ cập nhật `residents.residents.email`, trong khi OTP ký hợp đồng lấy `auth.users.email`. Hai email được tách riêng theo đặc tả FE-01/FE-02. Không tự đồng bộ một email liên hệ chưa xác minh sang thông tin xác thực.

Đã đổi nhãn thành “Email liên hệ trên hồ sơ”, thêm giải thích và nút “Đổi email nhận OTP” dẫn đến đúng tài khoản cư dân. Dialog gợi ý email liên hệ nếu khác email tài khoản. Manager khởi tạo yêu cầu; cư dân xác nhận mật khẩu và mã gửi đến email mới. Các vai trò nội bộ ADMIN/MANAGER/STAFF/ACCOUNTANT tự đổi email qua FE-01.6. Hộp OTP ký hiển thị `maskedEmail` từ kết quả yêu cầu thực tế.

Phát hiện bổ sung bằng kiểm thử logic thật: mã đặc quyền gửi trước khi đổi email vẫn được chấp nhận sau khi tài khoản đổi email. Đã gắn hash OTP với email hiện hành, kiểm tra trạng thái/email xác minh/lockout lúc xác nhận và dùng cùng khóa tài khoản với thao tác đổi email. Hủy challenge nếu đưa thư vào hàng đợi thất bại. Không thay đổi schema. Mã đặc quyền tạo trước bản sửa phải được yêu cầu lại.

## Sáng/tối

Tái hiện lỗi ảnh đính kèm bằng CSS isolation thực tế: media query theo hệ điều hành làm nền phần thông tin OTP tối khi web đang chọn sáng; modal dùng các biến màu không được khai báo trong ngữ cảnh cư dân nên vẫn sáng ở dark mode.

Đã bỏ toàn bộ media query màu theo hệ điều hành trong CSS thành phần ký hợp đồng, chuyển sang theme web và các token dùng chung. Sửa modal OTP/chữ ký, danh sách và không gian ký; giữ nền giấy sáng cho bản vẽ chữ ký/PDF. Đồng thời sửa màu cố định ở cấu hình phí, đơn giá thuê, nhập tiền, lỗi xuất chứng từ, kết nối SePay, điều hướng và scrollbar/link/validation dùng chung. Tăng phiên bản cache stylesheet để tải bản mới.

Kiểm tra browser dùng HTML fixture và CSS isolation do Blazor build thực tế; không phải kiểm thử đăng nhập mọi trang với database ứng dụng. Bao gồm 12 tổ hợp desktop/điện thoại × theme hệ điều hành × theme web cho ký, tài chính và SePay; đo chữ tối thiểu 4,5:1, nền đúng theme, không tràn ngang. Kiểm thử chat/kế toán/staff có thêm 12 tổ hợp, gồm cả `data-theme` không có class `dark`.

## Logo

Hai kết quả tách nền bằng công cụ ảnh còn nhiễu nên không sử dụng. Dựng SVG theo logo gốc, nền trong suốt, giữ tòa nhà trắng/xanh, cửa sổ, mái nhà và dải vòng cung. SVG dùng cho tab; PNG 48px dự phòng và Apple Touch Icon 180px được render từ cùng SVG bằng trình duyệt. Favicon có phiên bản cache mới. Kiểm tra alpha của PNG và xem trực tiếp ảnh xuất.

## Kết quả kiểm tra

- `dotnet build PropFlow.sln --no-restore -m:1 -nr:false`: đạt, 0 warning/error.
- Unit tests liên quan Authentication, OTP, ký hợp đồng, tài chính và hồ sơ cư dân: **229 đạt**. Có kiểm thử render việc mở đúng tài khoản và gợi ý email liên hệ mà chưa đổi email xác thực.
- Architecture tests: **64 đạt**.
- `node --test tests/frontend/*.test.cjs`: **109 đạt**.
- Browser theme ký/tài chính/SePay: **12 tổ hợp đạt**.
- Browser theme chat/kế toán/staff: **12 tổ hợp đạt**.
- `git diff --check`: đạt.

Các bài logic OTP mới đã chạy đỏ trước sửa (5 lỗi, gồm mã email cũ vẫn hợp lệ), sau sửa đạt; bổ sung kiểm tra sai người/mục đích/payload, hết hạn, số lần thử, gửi lại và dùng một lần. Không gửi email thật khi chạy test.

## Giới hạn

Đã thêm integration test HTTP/PostgreSQL cho cả 5 role nhưng chưa chạy được: thiếu cấu hình PostgreSQL test riêng; Docker daemon chưa chạy. Build integration project đã đạt trong solution build. Không dùng database ứng dụng để thay thế database test, không thay email dữ liệu thật, chưa triển khai lên server.

Log và ảnh kiểm tra ở `artifacts/`: `solution-build.log`, `relevant-unit-tests.log`, `architecture-tests.log`, `frontend-tests.log`, `remote-theme-before.log`, `remote-theme-after.log`, `shared-theme-after.log`, `theme/remote-light.png`, `theme/remote-dark.png`, `theme/logo-transparent.png`. Test browser tự ghi PID/cổng, đóng trình duyệt và HTTP server khi kết thúc.

Kiểm tra kết thúc: không còn browser thuộc profile kiểm thử, không còn listener trên các cổng đã ghi nhận. Compiler server PID 7572 do lượt build tạo đã được dừng riêng sau khi kiểm tra tiến trình cha và thời điểm tạo; không để API/Web hay server xem trước chạy nền.
