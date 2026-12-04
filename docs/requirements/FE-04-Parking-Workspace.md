# FE-04 — Mở rộng quản lý sơ đồ bãi đỗ

Phần mở rộng FE-04 bao gồm dựng, xuất bản sơ đồ bãi đỗ và giao dịch mua ô đỗ. Phần vận hành sau mua quản lý phương tiện đăng ký cho từng ô đã bán.

## Luồng và quyền

1. Manager tạo bãi đỗ và bắt đầu vẽ thủ công ngay, không cần tệp hoặc AI. Upload PNG/JPG/PDF (tối đa 8 MB) nằm trong mục tùy chọn; với PDF, chọn số trang bắt đầu từ 1.
2. AI đọc trang gốc, phân biệt vạch ô với hình xe và đường kích thước, rồi dựng các đối tượng hình học độc lập bằng cùng hợp đồng công cụ của editor. Mỗi ô là một đối tượng riêng có thể chọn, di chuyển và chỉnh sửa; đường cong có điểm điều khiển riêng.
3. Manager đối chiếu tệp gốc, sửa bản nháp bằng trình vẽ: thêm/xóa/di chuyển/đổi kích thước/xoay/đổi nhãn, hoàn tác/làm lại, zoom và kéo khung nhìn.
4. Lưu nháp giữ nguyên sơ đồ đang quản lý. Manager xác nhận xuất bản để đưa bản đã kiểm tra sang màn hình quản lý riêng ngoài trình vẽ.
5. Trên sơ đồ đã xuất bản, Manager chọn ô và cập nhật thủ công Trống / Đang sử dụng / Bảo trì; không suy ra xe hiện diện từ hình ảnh hoặc cảm biến.
6. Manager có thể xác nhận **Xóa sơ đồ đã xuất bản** trên màn hình quản lý. Thao tác gỡ bản đang hiển thị và lưu trữ các ô cũ, giữ bản nháp, tệp gốc và lịch sử để tiếp tục chỉnh sửa hoặc xuất bản lại. Cần chuyển tất cả ô đang sử dụng hoặc bảo trì về Trống trước. `DELETE /api/v1/parking-areas/{id}/published?expectedVersion=…` dùng cùng quyền và kiểm tra phiên bản như khi xuất bản.

7. Cư dân mở **Dịch vụ cư dân → Bãi đỗ xe** để xem STT, giá và tình trạng. Ô đủ điều kiện mở bán có nút gửi yêu cầu mua. Ô đã bán hiển thị màu đỏ; người mua theo dõi ô và hợp đồng trong **Yêu cầu mua và ô đỗ của tôi**.
8. Manager xem được mọi ô, đặt giá cho ô còn đủ điều kiện và bật hoặc tắt mở bán. Giao dịch kiểm soát trạng thái giữ chỗ và đã bán. Trạng thái niêm yết và trạng thái vận hành được lưu riêng.
9. Sơ đồ đã xuất bản tự vừa theo biên các đối tượng. Chọn ô hoặc cuộn trang giữ nguyên khung nhìn. Chú giải hiện các trạng thái và ký hiệu có trên sơ đồ, cùng với chú thích đã vẽ.
10. **Đặt giá cho tất cả ô** cập nhật giá niêm yết của các ô đủ điều kiện trên sơ đồ đã xuất bản. Ô đang giữ chỗ và ô đã bán giữ nguyên giá. `PUT /api/v1/parking-areas/{id}/spaces/prices` kiểm tra phiên bản và lưu giá cùng lịch sử trong một giao dịch.
11. **Xóa bản nháp** yêu cầu xác nhận và chỉ áp dụng khi bãi chưa có sơ đồ đang xuất bản. `DELETE /api/v1/parking-areas/{id}/draft?expectedVersion=…` ẩn bãi khỏi danh sách, lưu dấu thời gian lưu trữ và giữ lại lịch sử cùng tệp gốc trong cơ sở dữ liệu.

Thao tác Manager yêu cầu vai trò MANAGER có `MANAGE_OPERATIONS`, qua policy `property-assets.manage`. Bản đồ Resident chỉ chứa sơ đồ đã xuất bản. Quyền mua và vận hành áp dụng riêng theo từng giao dịch. Một deployment vẫn là một chung cư.

## Giao dịch mua ô đỗ

- Ô phải được mở bán, có giá dương và đang trống. Hệ thống kiểm tra cư trú đang hoạt động và ghi snapshot cư dân, căn hộ, giá tại lúc gửi yêu cầu. PostgreSQL khóa theo bãi và áp dụng chỉ mục duy nhất cho giao dịch chưa giải phóng theo ô. Gửi trùng từ cùng tài khoản trả lại yêu cầu hiện có.
- Hạn giữ và ký ban đầu là 48 giờ từ lúc cư dân gửi yêu cầu trực tiếp đến Admin. Tại **Hợp đồng ký từ xa → Yêu cầu mua ô đỗ xe**, Admin đại diện chủ đầu tư từ chối yêu cầu hoặc tải PDF để tạo hợp đồng cho cư dân đã giữ chỗ. Với bản nháp, Admin có thể chọn hai bên ký hoặc PDF đã được chủ đầu tư ký sẵn. Admin chỉ sửa tên/hạn ký khi hợp đồng còn hiệu lực và chưa gửi cư dân, chưa có chữ ký cư dân hoặc phiên ký hoạt động; hạn giữ ô đồng bộ theo hạn ký. Hợp đồng đã gửi cư dân, bị từ chối/hủy, hết hạn hoặc hoàn tất không được sửa metadata qua UI hay API. Quy tắc mới được chủ dự án xác nhận ngày 03/12/2026.
- Không chuyển cư dân hoặc gửi lại hợp đồng đã bị từ chối; API/UI reassign-resident đã được loại bỏ theo quyết định trên. Gia hạn hợp đồng hết hạn vẫn dùng luồng gia hạn riêng và kiểm tra giữ ô. Admin có thể hủy hợp đồng parking hết hạn với lý do 1–400 ký tự: contract chuyển REJECTED, lưu audit và giải phóng giao dịch cũ nếu còn giữ chỗ. Nếu giao dịch cũ đã giải phóng thì chỉ đóng hồ sơ lịch sử, không ảnh hưởng ô đang được người khác giữ hay trạng thái bãi đã lưu trữ. Giao dịch đã có hóa đơn không được hủy qua luồng này.
- Admin từ chối, người mua hủy trước khi Admin tạo hợp đồng hoặc hết hạn khi hợp đồng chưa hoàn tất đều giải phóng ô. Cư dân có thể từ chối hợp đồng đã được gửi trong module ký. Sau khi ký xong và phát hành hóa đơn, yêu cầu tiếp tục giữ ô để đối soát thanh toán.
- Admin có thể gia hạn hợp đồng hết hạn từ danh sách. Hợp đồng quay lại đúng bước ký trước khi hết hạn. Giao dịch và ô được gia hạn cùng hợp đồng nếu cư dân còn ở căn hộ đã đăng ký và ô vẫn giữ cho họ hoặc còn trống, đang mở bán với giá đã chốt. Nếu ô đã được giữ, đã bán hoặc đổi giá, việc gia hạn không thực hiện được.
- Admin có thể xóa hợp đồng bản nháp chưa có chữ ký từ danh sách hợp đồng. Theo sửa lỗi ngày 04/12, việc xóa và hủy yêu cầu/giải phóng ô hoàn tất trong cùng giao dịch trước khi API trả thành công; giữ lịch sử xóa để lượt thử lại không tạo lại hợp đồng cũ. Hợp đồng đã ký không được xóa. Tác vụ nền tiếp tục đối soát lịch sử cũ chưa đồng bộ.
- Tác vụ nền đối chiếu PDF hoàn tất và chữ ký theo chế độ ký đã chọn, phát hành một hóa đơn `PARKING_PURCHASE` cho đúng người mua và theo dõi số tiền đã xác nhận. Hệ thống chuyển sang `SOLD` khi đã thanh toán đủ. Hồ sơ mua đã hoàn tất lưu người sở hữu và căn hộ. Ô đang giữ chỗ hoặc đã bán được bảo vệ khi sửa hoặc gỡ sơ đồ.
- Khi hợp đồng hoàn tất, Admin có thể bấm **Phát hành và gửi hóa đơn** từ danh sách hợp đồng. Hệ thống sử dụng lại hóa đơn đã phát hành và chống gửi trùng thông báo. Cư dân mở hóa đơn trong mục Hóa đơn hoặc Yêu cầu mua và ô đỗ của tôi.
- Cư dân đăng ký biển số cho ô đã mua. Manager phân công Staff. Staff được giao ghi nhận bàn giao, xác minh phương tiện, xe vào/ra và nội dung xử lý vi phạm. Xe ra chỉ cập nhật trạng thái vận hành; giao dịch và quyền sở hữu giữ nguyên.

## Lưu trữ và tính toàn vẹn

- Chủ sở hữu: PropertyAssets, schema `property_assets`. Có bãi đỗ, trạng thái từng ô, nguồn upload riêng tư, lịch sử thao tác và snapshot mỗi lần xuất bản. GUID đối tượng giữ ổn định khi sửa để giữ trạng thái ô.
- Bản nháp và bản xuất bản lưu riêng; không tự xuất bản kết quả AI. Không bỏ/đổi loại ô đang sử dụng hoặc bảo trì khỏi bản xuất bản; phải đưa ô về Trống trước. Xóa ô trống khỏi sơ đồ chỉ lưu trữ ô cũ, giữ lịch sử.
- Mỗi thao tác ghi có `ExpectedVersion`; thay đổi đồng thời trả 409. PostgreSQL khóa theo bãi trong giao dịch; không giữ giao dịch trong lúc gọi AI. Xuất bản, đồng bộ các ô, snapshot và audit commit cùng giao dịch.
- Tối đa 1.000 đối tượng quản lý và 6.000 đối tượng gồm nét gốc; khung nhìn không giới hạn thao tác vẽ. Kiểm tra tọa độ hữu hạn, loại đối tượng và ID/nhãn không trùng. `InfiniteCanvas=true` cho phép tọa độ âm và ngoài khung cũ; giới hạn số học tuyệt đối 1 tỷ chỉ bảo vệ tính hữu hạn khi lưu. Bản cũ không có cờ này tiếp tục kiểm tra trong biên khung 100–10.000. Khi xuất bản phải có ít nhất một đối tượng ngoài chú thích/contour. Các ô `SPACE`, nếu có, không được chồng lên nhau (separating axis theorem, cho phép tiếp giáp). Bản vẽ chỉ gồm vạch, vật cản và ký hiệu vẫn xuất bản được; không tự suy số ô từ vạch chữ T hoặc tạo bản ghi ô giả.
- Tệp gốc nằm trong bảng nguồn riêng dưới dạng `bytea`, giới hạn 8 MB và kiểm tra MIME/signature ở server. Không đưa vào wwwroot/public bucket, không trả byte trong danh sách/bản vẽ. Download chỉ qua endpoint Manager được xác thực, `no-store`, `nosniff`. Ứng dụng không tự tạo file ngoài transaction; tệp multipart tạm do ASP.NET Core quản lý và dọn sau request. Giữ tệp các phiên bản đã lưu để đối chiếu lịch sử; chưa có malware scanner tự động.

## Trình vẽ thủ công

- Trang quản lý `/operations/parking` giữ layout ứng dụng. Mở/chỉnh sửa hoặc tạo bãi mới chuyển sang `/operations/parking/{id}/editor`, dùng `ParkingEditorLayout` riêng: không render header, menu điều hướng, footer hay danh sách bãi đỗ. Cả hai route giữ `MANAGER` + policy `property-assets.manage`; dùng chung `Components/ParkingWorkspace` cho nghiệp vụ, không nhân đôi luồng lưu/xuất bản.
- Công cụ có icon và chia nhóm Điều khiển / Vẽ hình / Bãi đỗ / Vật cản / Ký hiệu ở bên trái. Khung vẽ ở giữa, thuộc tính và mục nâng cao ở bên phải, hoàn tác/làm lại/lưu/xuất bản ở thanh thao tác trên; lưới và zoom ở thanh dưới. Chỉ hai thanh bên cuộn riêng; trang và khung công cụ không cuộn ra ngoài viewport. Trên tablet/điện thoại, thuộc tính mở bằng nút **Thuộc tính**, thanh công cụ chuyển thành icon.
- **Về quản lý** giữ đúng bãi đang mở qua query `area`. Thay đổi chưa lưu có xác nhận giữ/bỏ; xuất bản thành công tự về trang quản lý. Hệ thống vẫn giữ kết nối chat Manager bằng dịch vụ hiện có trong layout riêng; không hiển thị thẻ trạng thái chat. Theme dùng các biến thiết kế chung, không ép đổi chế độ sáng/tối của ứng dụng.
- Công cụ: đường thẳng (`LINE`), đường cong Bézier bậc hai (`CURVE`), chữ nhật (`RECT`), vuông (`SQUARE`), phân cách chữ T (`DIVIDER`), vật cản chữ nhật (`WALL`)/vuông (`WALL_SQUARE`)/tròn (`WALL_CIRCLE`), lối vào (`ENTRANCE`), lối ra (`EXIT`), cổng (`GATE`). Giữ các công cụ ô đỗ, lối đi và chú thích hiện có.
- Kéo trên khung để tạo một đối tượng độc lập; vẽ xong tự chuyển về **Chọn** để di chuyển, nhân bản, xóa hoặc đổi kích thước ngay. Đường thẳng có hai điểm kéo, đường cong có ba điểm kéo để thay hai đầu và độ cong. Chữ T có điểm ở đuôi riêng: kéo dài theo hướng đang xoay, giữ cố định thanh ngang; chiều dài theo lưới, góc kéo làm tròn 0,1° để tránh số lẻ do sai số chuột.
- **Chọn vùng** trong nhóm Điều khiển: kéo khung theo bất kỳ hướng nào, các đối tượng nằm trọn trong khung được tô sáng và hiện số lượng. Bấm **Xóa vùng đã chọn** hoặc Delete/Backspace để xóa cả nhóm trong một thao tác hoàn tác; Ctrl+Z khôi phục và Ctrl+Y làm lại. Escape/Bỏ chọn không đổi bản vẽ. Chỉ chọn không đánh dấu nháp có thay đổi; đối tượng chỉ bị cắt ngang được giữ lại. Đường cong dùng biên thực theo các điểm cực trị, hình xoay dùng tọa độ sau xoay; không chọn ảnh nền, nét TRACE cũ hoặc đường hiệu chuẩn. Xóa chỉ đổi bản nháp; các kiểm tra ô đang sử dụng khi xuất bản giữ nguyên.
- Mỗi đối tượng có tay nắm xoay 360°; giữ Shift để xoay theo bước 15°. Nhập 360° được chuẩn hóa về 0°. Hình vuông và vật cản tròn luôn giữ tỷ lệ 1:1. Không gian vẽ cho phép kéo/vẽ vượt vùng trang cũ và tọa độ âm; số liệu không hữu hạn hoặc vượt khả năng xử lý báo lỗi, giữ bản trước.
- Vật cản dùng pattern gạch chéo, có đường viền và màu theo theme; pattern/nhãn/tay nắm giữ kích thước đọc được theo zoom. Lối vào/ra là hai ký hiệu mũi tên đối hướng với nhãn riêng; cổng dùng biểu tượng barie hai trụ. Mọi ký hiệu có thể xoay lại theo hướng mặt bằng.
- `ParkingShape.ControlPoints` là trường tùy chọn mới, chỉ dùng cho `LINE` (hai điểm) và `CURVE` (ba điểm). Điểm số hữu hạn trong khung cục bộ 0–1; không nhận SVG/path script tùy ý, không cho trùng hai đầu hoặc trộn với contour/outline. Server kiểm tra giống client. Các bản vẽ cũ không có trường này vẫn đọc được; lưu JSONB/snapshot hiện tại, không cần migration.
- **Bản vẽ trống** có popup xác nhận, chỉ đổi bản đang sửa; phải lưu nháp và xuất bản rõ ràng để cập nhật sơ đồ quản lý. Không tự xóa nguồn cũ hoặc sơ đồ đã xuất bản. Bản chỉ có đường/ký hiệu hiển thị tổng đối tượng, không hiện các thống kê 0/0 ô hoặc gợi ý cập nhật trạng thái ô không tồn tại. Không đổi quyền Manager hay thêm quản lý xe.

## Số hóa từ nguồn và AI hỗ trợ đọc

Luồng hiện tại dùng nhận diện ngữ nghĩa trước, kiểm tra hình học sau; không dùng các vùng kín của cửa kính/thân xe làm danh sách ô cố định:

1. Đọc PNG/JPG hoặc tách đúng trang PDF bằng PDFsharp 6.2.4 MIT. PDF được raster hóa bằng PDFtoImage 5.4.0 (MIT, .NET 8, PDFium + SkiaSharp, kèm native assets Windows/Linux). Giữ tỷ lệ/crop/rotation trang, cạnh dài tối đa 2.000 pixel; ảnh đầu vào tối đa 32 triệu pixel trước giải mã và 8 MB file. Không tải tệp/ảnh ngoài từ URL do model trả về.
2. Tạo ảnh tham chiếu cùng tỷ lệ với lưới tọa độ xanh; không sửa tệp gốc và không lưu lưới vào bản vẽ. Gemini đọc toàn cảnh và vị trí từng đối tượng, trả `kind`, nhãn, bằng chứng và các điểm chuẩn hóa `[y,x]` trên toàn ảnh. Chỉ `SPACE` có bằng chứng `BAY_MARKINGS` được dựng thành ô; loại `VEHICLE`, `DIMENSION`, `TEXT`, `UNKNOWN` bị bỏ. Xe chỉ giúp phân biệt nét minh họa, không sinh phương tiện hoặc trạng thái ô đang sử dụng.
3. `ParkingVisionGeometry` chuyển kết quả sang đúng các công cụ editor: ô nghiêng dùng chữ nhật có góc xoay hoặc tứ giác lồi; `LINE` có hai đầu, `CURVE` ba điểm Bézier, `DIVIDER` theo thanh ngang và đuôi chữ T; tường, tròn, ký hiệu và các loại khác giữ hợp đồng hiện có. Kiểm tra loại/điểm hữu hạn, phạm vi ảnh, tứ giác tự cắt và giới hạn số hình; kết quả thiếu/không hợp lệ bị từ chối. Các ô đều `NeedsReview=true`. Không tạo ảnh chụp hay lớp TRACE giả làm đối tượng.

   Chi tiết hạ tầng/cảnh quan chưa có công cụ chuyên biệt được biểu diễn bằng khối gần hình gốc nhất và nhãn mô tả gắn trực tiếp vào `ParkingShape.Label`: cây xanh bằng `WALL_CIRCLE`, bồn cây/công trình/mặt nước bằng `RECT` hoặc tứ giác `RECT`. Nhãn ưu tiên chữ trên bản gốc; nếu không có, cho phép mô tả ngắn tiếng Việt theo chi tiết thực sự thấy, không bịa tên riêng hoặc công năng. Model có thể trả `OTHER` khi không chọn được khối; đây chỉ là loại nội bộ của nhận diện, server chuyển sang `RECT`, giữ hình học/nhãn và dùng “Chi tiết cần kiểm tra” khi thiếu tên. `OTHER` chỉ nhận bằng chứng `STRUCTURE`; xe, chữ, watermark và đường kích thước vẫn bị loại, không tạo ô đỗ từ khối thay thế. Không thêm loại editor/API hoặc thay đổi định dạng lưu trữ; các khối và nhãn vẫn kéo/sửa/lưu như hình thủ công.
4. Hai lượt đọc: dựng hình rồi đối chiếu lại với ảnh gốc và lỗi kiểm tra hình học. Ngân sách tổng mặc định 75 giây; lượt đầu tối đa 40 giây, lượt đối chiếu tối đa 35 giây trong ngân sách còn lại, áp dụng cả tinh chỉnh cạnh. Cấu hình riêng `ReadTimeoutSeconds` (kẹp 5–60), `ReviewTimeoutSeconds` (5–45), `TotalTimeoutSeconds` (10–75) dưới `Parking:Ai`; HTTP client vẫn giới hạn 90 giây mỗi request. Chỉ thử lại một lần khi 429/5xx, chờ 1 giây, vẫn trong hạn; tối đa bốn request provider. Nếu không có bản hợp lệ, giữ nháp hiện tại và tệp tham chiếu, không quay về các vùng pixel giả làm ô. Nếu đã có bản hợp lệ nhưng lượt đối chiếu lỗi/hết giờ hoặc trả hình học không hợp lệ, giữ bản đó kèm cảnh báo chưa đối chiếu xong; không làm trắng bản đầu hợp lệ. `ParkingObjectReconstruction` chỉ tinh chỉnh cạnh ô khi sai lệch góc so với đề xuất ngữ nghĩa không quá 2,5% cạnh ngắn; không tự bổ sung các ô từ nét xe. Hết ngân sách tinh chỉnh thì giữ bản hình học đã kiểm tra, không xóa kết quả.

   Với mặt bằng phức tạp, lượt đầu trả thêm `planBounds=[yMin,xMin,yMax,xMax]` để chọn mặt bằng nhìn từ trên xuống, bỏ mặt cắt/phối cảnh/khung tên. Hệ thống đọc tiếp tối đa ba dải ảnh có phần chồng nhau, đồng thời và trong hạn 75 giây; nếu lượt đầu đã phải thử lại thì chỉ đọc hai dải. Mỗi vùng dùng tọa độ cục bộ 0–1000, server tự chiếu về khung gốc; chỉ dung sai làm tròn ±2 ở rìa ảnh cắt, không nới validation toàn ảnh. Không quá bốn request provider cho cả tác vụ. Mặt bằng đơn giản 6–12 ô, chỉ có đường/tường không nhãn, giữ lượt đối chiếu toàn ảnh để tránh cắt qua hàng ô.

   Ghép vùng giữ các khối hạ tầng toàn cảnh; ô đỗ trong phần lõi mỗi dải ưu tiên kết quả chi tiết. Vùng lỗi/rỗng giữ ô toàn cảnh và báo chưa hoàn tất; không coi một response 200 rỗng là vùng đã đọc xong. Phần chồng ảnh được chọn theo bề rộng ô đề xuất, có giới hạn; khử trùng theo tâm/kích thước/nhãn và chỉ lấy ô thuộc phần lõi, không tự tăng số ô từ pixel. Mọi ô vẫn cần Manager đối chiếu. Số vùng thành công là tiến độ đọc, không phải tỷ lệ chính xác hay bảo đảm mọi chi tiết đã có.
5. AI chỉ đề xuất tỷ lệ khi đọc rõ số CÙNG đơn vị mm/cm/m và hai điểm tham chiếu gần nét nguồn. Tỷ lệ này chưa được áp dụng cho kích thước thực cho đến khi Manager xác nhận. Khi thiếu đơn vị hoặc đọc không rõ, Manager dùng **Hiệu chuẩn kích thước**, bấm hai đầu đường kích thước, nhập chiều dài/đơn vị và xác nhận. Hệ thống quy đổi kích thước theo tỷ lệ đã xác nhận; không tự mặc định mm/m. Đây là hiệu chuẩn tỷ lệ ảnh, chưa phải giải ràng buộc CAD, hiệu chỉnh ảnh méo hoặc bảo đảm độ chính xác thi công.
6. Manager kiểm tra từng ô hoặc xác nhận tập ô qua popup trước khi xuất bản. Server từ chối xuất bản khi còn ô `NeedsReview`; vẫn kiểm tra chồng ô, phiên bản và bảo toàn ô đang sử dụng như trước. Không tự xuất bản hoặc thay sơ đồ đang quản lý.

### Hợp đồng và dữ liệu

- `ParkingShape.Outline` hỗ trợ tứ giác lồi. `Contours`/`TRACE` chỉ được giữ trong hợp đồng để đọc lịch sử cũ; quá trình dựng mới không tạo chúng và canvas không hiển thị chúng. Khi mở editor, loại lớp `TRACE` cũ khỏi bản đang sửa; chỉ lưu sau thao tác lưu rõ ràng của Manager, không thay snapshot đã xuất bản. Dữ liệu qua API chỉ gồm điểm số hữu hạn, không nhận SVG/JavaScript tùy ý.
- Tối đa 6.000 đối tượng tổng, trong đó tối đa 1.000 đối tượng quản lý; tối đa 300.000 điểm contour. Bản quá nhiễu/phức tạp bị từ chối rõ ràng, không lặng lẽ cắt bỏ đường nét.
- `ParkingDrawing.Scale` lưu hai điểm, chiều dài, đơn vị và cờ xác nhận; `Digitization` lưu kích thước ảnh xử lý, ngưỡng và số vùng tìm thấy. Trường độ phủ nét cũ không còn được tính/hiển thị; không công bố phần trăm chính xác dựa trên số điểm ảnh.
- Các trường bổ sung đều tùy chọn/có giá trị mặc định. Hình chữ nhật/bản nháp cũ tiếp tục đọc được. Dữ liệu JSON bản vẽ và snapshot lưu như trước; không cần migration mới.
- Undo/redo giữ bản chụp các đối tượng trong ngân sách bộ nhớ giới hạn. Kéo một ô chỉ cập nhật ô được chọn; tệp gốc không thay đổi. **Dựng lại từ bản gốc** tạo lại các đối tượng sau khi xác nhận bỏ thay đổi chưa lưu; không tự xuất bản kết quả.
- Nhãn chỉ hiện khi có kích thước đọc được trên màn hình; chọn ô hoặc phóng to để xem nhãn. `title` và tên truy cập của ô vẫn giữ nguyên khi nhãn bị ẩn. Trình vẽ cập nhật nhãn và tay nắm theo zoom/resize, tháo listener khi đóng.
- Lịch sử mới dùng `SOURCE_DIGITIZED`; lịch sử `AI_DRAFT_IMPORTED` cũ vẫn hiển thị được.

### Cấu hình và giới hạn

Giữ API key, BaseUrl và công tắc bật AI trong `AiChatbot:Gemini` trên máy chủ. `Parking:Ai:Model` chọn model riêng cho bãi đỗ, mặc định `gemini-3.5-flash` sau kiểm tra lỗi thật trên `Test.jpg`; có thể ghi đè bằng `Parking__Ai__Model` khi deploy. Request nhận diện bãi đỗ dùng `thinkingLevel=LOW` cho model này và họ `gemini-4-`; các model khác không tự thêm trường này. `GeminiStructuredClient` chỉ nhận cấu hình suy luận như tùy chọn của lời gọi media; các lời gọi text/AI khác giữ nguyên JSON generation config. Không đổi model các AI khác, không đưa key xuống client. Model phải khả dụng với key/project đang triển khai; không tự dò/thay model khi lỗi. Giữ giới hạn 4 yêu cầu nhận diện/10 phút/tài khoản qua `Parking:Ai:RequestsPerTenMinutes`; mỗi yêu cầu tối đa bốn request provider như trên. Chỉ log model/status/token usage, thời gian và số lượt, không log key, file, ảnh hay prompt.

Bản raster nhỏ/mờ vẫn mất chi tiết trước khi hệ thống đọc. PNG/JPG được dựng thành đối tượng từ raster, PDF được render ở giới hạn trên; chưa nhập trực tiếp DXF/DWG hay bảo toàn đường CAD gốc. Cần đối chiếu bản rõ/PDF gốc nếu muốn dùng các số kích thước làm tham chiếu chính xác.

Tài liệu thư viện: [PDFtoImage](https://github.com/sungaila/PDFtoImage), [SkiaSharp](https://github.com/mono/SkiaSharp).

### Nâng cấp phân biệt hình xe và vạch ô (25/11/2026)

- Nguyên nhân: luồng cũ chốt vùng kín từ ảnh trước rồi chỉ cho Gemini đổi nhãn. Vì thế cửa kính/thân xe và đường kích thước bị biến thành ô, model không thể sửa vị trí hoặc dựng nét cong. Luồng nhận diện ngữ nghĩa thay cơ chế đó; không khóa AI vào danh sách vùng pixel cũ.
- Thử đúng ảnh `kich-thuoc-bai-do-xe-o-to-cheo-goc-45-do.jpg` được người dùng cho phép gửi: model chat nhẹ trả tọa độ sai và bị từ chối. Model riêng `gemini-4-hydrogen` có lượt HTTP 200 dựng được 8 ô nghiêng (hai dãy, mỗi dãy bốn ô), cùng ba đối tượng hạ tầng; đã đối chiếu ảnh kết quả bằng mắt. Lượt kiểm tra thứ hai trả 503, nên kết quả thật được ghi nhận là **chưa hoàn tất đối chiếu AI**, không phải hai lượt thành công. Lần gọi lại khác cũng gặp 503; không coi kết quả thử này là bảo đảm độ chính xác/khả dụng cho mọi sơ đồ.
- Kiểm tra trình duyệt dùng lại dữ liệu hình học từ phản hồi thật đã lưu, không gọi lại provider: kéo riêng một ô chỉ thay một đối tượng; undo/redo, lưu/mở lại giữ tám ô và các loại hình. Không tràn ngang tại 1440/820/390 px ở cả sáng/tối. API giả lập trong bộ nhớ; không sửa database ứng dụng.
- Test nhận diện kiểm tra tám ô có xe minh họa, loại bỏ nét xe/kích thước, ô nghiêng, đường cong, chữ T/đường thẳng/vật cản tròn, tỷ lệ chưa xác nhận, đầu ra không hợp lệ, đối chiếu sửa đề xuất, lỗi 429/503 và giữ bản hợp lệ khi lượt đối chiếu lỗi. Ảnh tham chiếu giữ tỷ lệ và cạnh dài tối đa 2.000 pixel, tránh phình bộ nhớ khi ảnh rất dài/hẹp.
- Kết quả: 50 unit test bãi đỗ, 5 integration test HTTP/Swagger và 24 test hình học JavaScript đạt. API/Web build thành công, không warning/error; project unit test còn warning BL0006 có sẵn ở `MaintenanceReviewUiTests`. Tiến trình và cổng trình duyệt/máy chủ kiểm thử đã dừng sau khi chạy.
- Cần khởi động lại API để nhận cấu hình model, build lại Web cho thông báo tiến độ mới; Manager chủ động nhận diện lại và đối chiếu trước khi xuất bản. Không tự thay bản vẽ đã lưu hoặc snapshot đang quản lý; không cần migration cho thay đổi này.

### Khối có nhãn thay cho chi tiết thiếu ký hiệu (25/11/2026)

- Theo yêu cầu tiếp theo của người dùng, không bỏ chi tiết hạ tầng chỉ vì thiếu công cụ chuyên biệt. Dùng công cụ có sẵn và nhãn đi cùng khối; nhãn không phải một đối tượng chữ rời nên khi di chuyển/xoay/sao chép khối, nhãn theo cùng.
- Kiểm chứng bằng phản hồi provider giả lập: giữ tám ô riêng, chuyển cầu đi bộ thành tứ giác `RECT`, mặt nước thành `RECT`, cây xanh thành `WALL_CIRCLE`; khối thiếu tên được gắn nhãn cần kiểm tra. Bản chỉ có khối mô tả vẫn xuất bản được mà không tạo ô quản lý giả. Bằng chứng xe/chữ/kích thước bị bỏ; tọa độ vượt biên, tứ giác tự cắt và `OTHER` mang bằng chứng vạch ô bị từ chối. Tổng 55 unit test bãi đỗ đạt; đây không phải kết quả Gemini thật trên ảnh `Test.jpg`.
- API/Web build thành công (không warning/error), 5 integration test HTTP/Swagger đạt. Browser dùng fixture khối có nhãn bổ sung vào bản tám ô: nhãn nằm trong chính đối tượng, giữ nguyên sau lưu/mở lại và tại 1440/820/390 px sáng/tối; kéo riêng một ô/undo/redo vẫn đạt. Dữ liệu thử nằm trong bộ nhớ; máy chủ, trình duyệt thử và hai cổng đã dừng/giải phóng.

### Chẩn đoán hết giờ trên Test.jpg (25/11/2026)

- Người dùng đồng ý riêng việc gửi `Test.jpg` tới Gemini. Tái hiện thật với `gemini-4-hydrogen`: lượt đầu 503 sau 17,1 giây; lần thử lại bị hạn đọc 35 giây cắt ngang sau thêm 16,8 giây. Luồng cũ dùng chung thông báo “chưa hoàn tất lượt đối chiếu” cho lỗi ở bước đầu, dẫn tới hiểu nhầm. `gemini-3.8-flash` và Hydrogen ở mức LOW cũng trả 503; không suy lỗi từ các log role của menu phía WASM.
- Model riêng bãi đỗ đổi sang `gemini-3.5-flash`, đã trả được JSON bản nháp trên đúng ảnh. Tăng hạn đọc/đối chiếu có cấu hình như trên, đặt LOW riêng cho lời gọi nhận diện tương thích. Lượt kiểm tra cấu hình mới trả 200/STOP cả hai lần: đọc 28,3 giây, đối chiếu 21,6 giây, tổng cả tinh chỉnh khoảng 62,3 giây, 30 đối tượng (28 khối SPACE do model đề xuất và 2 RECT). Đây là bản nháp chỉnh sửa, chưa xác nhận 28 là số ô thật; kết quả còn thiếu một số cây xanh/lối đi/cảnh quan. Không coi số đối tượng hay HTTP 200 là phần trăm chính xác hoặc đầy đủ.
- Sửa thông báo theo đúng bước đang chạy; giữ trạng thái 429/5xx gốc nếu lần thử lại hết giờ thay vì ghi đè thành lỗi đối chiếu. Log bước/model/thời gian/trạng thái cuối và việc có bản hợp lệ, không log ảnh/prompt/key. Khi đối chiếu trả hình học lỗi hoặc hết giờ, giữ bản đầu hợp lệ với cờ các ô cần Manager đối chiếu. Hủy từ người dùng vẫn được truyền ra ngoài; không chuyển thành thành công.
- Browser thật dùng dữ liệu hình học của phản hồi `Test.jpg` đã lưu, không ghi database: hiển thị đủ 30 đối tượng/nhãn, kéo riêng ô chỉ thay một hình, undo/redo, lưu/mở lại giữ dữ liệu. Kiểm tra sáng/tối tại 1440/820/390 px đạt. Thư viện client chung vẫn giữ nguyên JSON của các lời gọi text/AI khác khi không truyền tùy chọn suy luận.
- Kiểm chứng cuối: 105 unit test thuộc bãi đỗ và các AI dùng client chung đạt, gồm hạn đọc cấu hình, hủy từ người dùng, lỗi 503 rồi lần thử lại hết giờ, giữ bản đầu khi đối chiếu lỗi; 5 integration test HTTP/Swagger đạt. API/Web build không warning/error. Tiến trình kiểm tra và cổng 58328/59757 đã giải phóng; không để API/Web chạy nền.
- Tham khảo cấu hình suy luận: [Gemini thinking](https://aistudio.google.com/docs/thinking). Đổi model trong settings phải build/deploy và khởi động lại API; nếu server có `Parking__Ai__Model` ghi đè thì cần kiểm tra giá trị đó. Không tự thay bản nháp hoặc bản xuất bản trong database khi chạy kiểm chứng.

### Sửa hướng hàng ô và bỏ sót vùng (25/11/2026)

- Tái hiện bằng test thất bại: model trả góc 45° cho cả hai hàng, dù ảnh nguồn có hàng dưới 135°. `ParkingBayEdgeAlignment` so sánh cạnh nguồn với giả thuyết xoay thêm 90°, chỉ đổi khi cả cạnh dài và mức tăng bằng chứng đạt ngưỡng; không lấy hướng của hàng trên làm hướng hàng dưới.
- `ParkingBayRowAlignment` dành cho 6–16 ô có các hàng thẳng lặp lại (ít nhất ba ô/hàng, nhịp gần đều, đa số là hình chữ nhật). Khớp tịnh tiến, kích thước, nhịp và hai giả thuyết hướng từng hàng với nét nguồn; dùng cả viền và chênh lệch nền trong/ngoài để tránh khớp vào nét xe. Chỉ nhận khi độ khớp tăng rõ, kiểm chứng lại bằng nhiều điểm hơn và geometry hợp lệ. Không tạo thêm ô, không áp dụng rập khuôn lên hàng cong hoặc hình học không đủ căn cứ. Nhãn trong editor được lật 180° khi góc sẽ làm chữ úp ngược; vị trí tâm/góc khối vẫn giữ độc lập.
- Phản hồi thật từ ảnh tám ô sau chia vùng vẫn có sai số tọa độ và một vùng trả điểm -1 do làm tròn; vì vậy không coi chia vùng hay HTTP 200 là đủ. Bản kiểm tra cuối dùng lại phản hồi đã lưu trên đúng ảnh nghiêng: giữ tám ô, hai hàng có hướng đối nhau sau khớp nét; đã xem ảnh đối chiếu. Đây là kiểm chứng replay, không phải một lượt AI mới sau khi đổi thuật toán.
- Lượt thật trên `Test.jpg` nhận diện được một số vùng nhưng hai vùng trả 429. Thử riêng hai vùng bị lỗi, dùng lại các phản hồi đã thành công để tiết kiệm request, xác nhận `RESOURCE_EXHAUSTED`, quota `GenerateRequestsPerDayPerProjectPerModel-FreeTier`, metric `generativelanguage.googleapis.com/generate_content_free_tier_requests`. Đã dừng gọi provider; chưa xác nhận được độ đầy đủ của cả sơ đồ lớn với luồng vùng mới. Không tự đổi model/project để né quota.
- `GeminiStructuredClient` chỉ nhận biết quota ngày từ `error.details[].violations[].quotaId`, không suy từ chuỗi thông báo. Lời gọi media trả cờ nội bộ `DailyQuotaExceeded`; luồng bãi đỗ dừng thử lại khi hết quota ngày và báo rõ. Vùng lỗi quota giữ bản toàn cảnh, không báo hoàn tất cả mặt bằng. Không thêm trường API công khai, quyền, migration hoặc seed database.
- Kiểm chứng cuối: 114 unit test của bãi đỗ và các AI dùng client chung đạt; 5 integration test HTTP/Swagger đạt; API/Web build không warning/error (project unit còn warning BL0006 có sẵn). Browser dùng bản tám ô từ replay kiểm tra hai hướng và chữ không úp ngược, kéo riêng ô/undo/redo/lưu/mở lại; hồi quy đầy đủ 11 công cụ thủ công, chọn vùng/nhóm, xoay nhóm, sao chép, căn khoảng cách, khung tự do và sáng/tối ở 1440/820/390 px đạt. Tiến trình thử và cổng 54717/54719/55426/55428 đã giải phóng. Không ghi database ứng dụng khi kiểm chứng.

## Thứ tự triển khai và kiểm chứng

1. Contracts/domain/validation → kiểm thử quy tắc hình học và bảo toàn ô.
2. Store, API, migration, adapter Gemini → build API; kiểm thử phân quyền, tệp, concurrency, rollback, AI fallback.
3. SVG editor và trang quản lý trong Blazor hiện tại → build Web; kiểm thử thao tác chuột/phím, nguồn tham chiếu, sáng/tối và màn hình nhỏ.
4. Kiểm thử luồng upload → nháp → xuất bản → trạng thái → sửa/xuất bản lại. Migration chỉ thêm bảng/chỉ mục, không seed hoặc thay dữ liệu hiện có. Chỉ áp dụng database khi được yêu cầu, không dùng database thật để chạy test nghiệp vụ.

## Kết quả kiểm chứng ngày 24/11/2026

- Build API/Web thành công. Toàn bộ unit suite: 1.173 đạt, 1 test payment database đã bỏ qua do không thuộc fixture đang bật. Architecture: 64 đạt.
- `ParkingHttpTests` và `ParkingPostgresTests`: 2 đạt; xác minh Manager/permission, source riêng tư, upload/xuất bản/trạng thái, migration PostgreSQL, 8 cập nhật đồng thời chỉ 1 thắng, rollback và lịch sử. Database fixture được tạo với tên/marker riêng và xóa sau test.
- Browser chạy trang WASM thật: kéo vẽ, nhân bản/hoàn tác, xác nhận bỏ nháp, import, lưu, popup xuất bản, ô chọn trạng thái dùng chung, giữ trạng thái khi mở lại editor; 1440/820/390 px × sáng/tối, không tràn ngang.
- Migration local `AddParkingWorkspace` đã áp dụng riêng sau khi xác minh không có migration khác chờ. Số bản ghi tòa nhà/cơ sở vật chất/thiết bị giữ nguyên; không seed dữ liệu bãi đỗ mẫu vào database ứng dụng.
- Provider thật: đã thử với sơ đồ synthetic 16 ô, nhưng Gemini trả HTTP 503 quá tải nên chưa xác nhận độ chính xác nhận diện ảnh/PDF thật. Các test media/PDF/structured response/fallback dùng fixture; không coi đây là kết quả AI thật. Không đổi key/model của các AI khác để che lỗi này.

Lệnh kiểm tra giao diện: `node tests/frontend/parking-runtime.browser.cjs` (Web đã build cấu hình `LiveVerification`). Test PostgreSQL bật bằng `PROPFLOW_PARKING_POSTGRES=1` cùng cấu hình `ConnectionStrings:PropFlowTestDatabase` trỏ `propflow_test` trên loopback; fixture tạo database riêng có kiểm tra quyền sở hữu, không ghi nghiệp vụ vào database ứng dụng.

### Sửa lỗi Swagger cùng ngày

Khai báo `[FromForm] IFormFile file` ở action import làm Swashbuckle 6.6.2 phát sinh `SwaggerGeneratorException` và toàn bộ `/swagger/v1/swagger.json` trả 500. Bỏ attribute trên riêng tham số `IFormFile` để ASP.NET Core tự nhận binding `FormFile`; các trường `expectedVersion` và `page` vẫn nhận từ form như trước. Không đổi field multipart hoặc nghiệp vụ upload.

Đã tái hiện test thất bại trước sửa, rồi xác nhận 3 test trong `ParkingHttpTests` đạt: luồng upload/phân quyền/xuất bản; Swagger mô tả file binary cùng version/trang; Swagger toàn bộ controller của API sinh thành công. Các test Swagger chạy bằng TestServer, không khởi động database hoặc worker của ứng dụng.

### Kiểm chứng sửa dựng hình cùng ngày

- Chẩn đoán đọc riêng bản nháp và nguồn thật, không ghi dữ liệu: ảnh 800×445, bản cũ có khung 10.000×5.580 nhưng chỉ 15 đối tượng/12 ô; phạm vi Y chỉ 235–860, thể hiện tọa độ/khung không nhất quán và thiếu các khối phía dưới.
- Kiểm thử chuyển tọa độ nguồn, tỷ lệ ảnh, giá trị kích thước không lẫn vào tọa độ, mở rộng lưới xiên, SAT cho đa giác, outline tự cắt/NaN, giới hạn số ô và JSON tương thích; thêm kiểm thử lượt đối chiếu sửa hàng thiếu và giữ nháp khi provider lỗi.
- 3 HTTP/Swagger tests đạt, bao gồm outline qua import/xuất bản. Browser WASM thật đạt kéo từng đỉnh, chồng/tắt ảnh nguồn, lưu/xuất bản/trạng thái; sáng/tối tại 1440/820/390 px không tràn ngang. Web build thành công (cảnh báo NU1900 khi môi trường không truy cập được nguồn dữ liệu lỗ hổng NuGet).
- Kiểm tra cuối: 21 test bãi đỗ đạt; toàn bộ unit suite 1.181 đạt, 1 test payment database bỏ qua như baseline. Các tiến trình Web/trình duyệt/probe do agent tạo đã dừng, cổng kiểm thử đã giải phóng; mã nguồn và output build của harness tạm đã được dọn.
- Thử provider thật với sơ đồ giả lập 46 ô: lần đầu trả 44 ô. Lượt đối chiếu bị HTTP 503 nên chưa chứng minh khắc phục việc đếm thiếu trên ảnh thật. Sau khi người dùng đồng ý gửi ảnh gốc tới Gemini, lần thử đúng ảnh gốc cũng trả 503 ở cả hai lần gọi; lượt thử lại bằng model đang cấu hình hết ngân sách 80 giây. Giới hạn chính xác nhận diện vẫn tồn tại; không công bố kết quả kiểm thử fixture là nhận diện ảnh thật thành công. Không thay bản vẽ hoặc trạng thái bãi trong database khi kiểm chứng.

### Lịch sử kiểm chứng phiên bản contour (đã thay thế)

- Đã thay phần sinh lưới/tọa độ trong các lần thử trên bằng `ParkingPlanGeometry`. Test tái hiện ảnh 46 ô nhưng model trả 44 thất bại trước sửa (expected 46, actual 44); cùng đầu vào và phản hồi model sai nay vẫn tìm đủ 46 vùng từ đường nét nguồn.
- Đối chiếu ảnh người dùng 800×445 trên máy: 24 thành phần nét vector, 186 **vùng đề xuất cần kiểm tra**, không phải xác nhận có 186 ô thật. Loại hai vùng hình học chồng nhau trước khi đưa lên lớp đề xuất. Bản đã xác nhận vượt qua validator xuất bản, không có ô chồng nhau.
- Render contour về bitmap gốc để so với mask nét tối: giữ 99,99% điểm nét sau lọc, pixel F1 0,99997. Fixture nhân tạo giữ đủ điểm nét, F1 1,0. Đây là độ giữ nét sau chuyển đen trắng, không phải độ chính xác AI, độ đúng phân loại ô hay độ chính xác kích thước thực.
- 22 test bãi đỗ đạt, bao gồm model không thêm/di chuyển ô, không cấu hình AI, provider lỗi, ảnh bị cắt hỏng, hướng EXIF của JPG, đúng trang PDF, contour có lỗ, hiệu chuẩn, giới hạn/hình học, cờ đối chiếu và JSON round-trip. Toàn bộ unit suite: 1.182 đạt, 1 test payment database bỏ qua theo baseline; architecture 64 đạt.
- 3 HTTP/Swagger test đạt: contour/tỷ lệ qua request và response, server chặn xuất bản khi còn ô cần đối chiếu, phân quyền và Swagger toàn API. Fixture PostgreSQL riêng đạt: JSONB/snapshot giữ contour và tỷ lệ, 8 cập nhật đồng thời chỉ một thành công, rollback nghiệp vụ và audit đúng. Database có marker của fixture được xóa sau kiểm tra; không ghi nghiệp vụ bãi đỗ vào database ứng dụng.
- Browser WASM thật với vector từ ảnh gốc đạt: xem lớp nét nguồn riêng, bật đề xuất ô, Alt-kéo đỉnh nét và hoàn tác, kéo góc ô, hiệu chuẩn qua hai điểm/đơn vị, xác nhận ô, lưu/xuất bản/trạng thái. 1440/820/390 px × sáng/tối không tràn ngang. Web build cuối không có warning/error.
- Lượt gọi Gemini thật dùng đúng cấu hình hiện có chưa đọc được nhãn; vector và vùng đề xuất vẫn được trả về đầy đủ, đánh dấu cần Manager đối chiếu. Không đổi key/model các AI khác. Chưa xác nhận chất lượng phân loại nhãn bằng provider thật; chưa có solver CAD hoặc hiệu chỉnh phối cảnh kích thước thực.
- Đã xác minh output API có `libpdfium.so` và `libSkiaSharp.so` cho Linux; kiểm thử runtime thực hiện trên Windows, chưa chạy ứng dụng trong Linux. Khi deploy cần giữ đầy đủ native assets trong output publish.
- Không cần migration mới cho các trường JSON thêm vào. Các tiến trình Web/trình duyệt/probe đã dừng và cổng thử đã giải phóng. Harness tạm đã dọn; ảnh đối chiếu và log giữ trong `artifacts/` được gitignore.

### Kiểm chứng bản dựng đối tượng độc lập (hiện tại)

- Bỏ bộ tạo contour khỏi `ParkingPlanGeometry`, thay bằng `ParkingObjectReconstruction`. Test hồi quy thất bại trên bản cũ có `TRACE`, nay đạt: 46 ô trong fixture là 46 ID riêng, mỗi ô bốn đỉnh, không có `TRACE`/`Contours`. Fixture ba ô có hình xe/cửa kính bên trong vẫn cho ba ô, không biến cửa kính thành ô mới.
- Ảnh nguồn thực 800×445 cho 102 vùng đề xuất và 6 đoạn tường; đây **không phải số ô đã được xác minh**. Bản raster còn nhận diện thiếu hoặc nhầm ở vùng nhỏ/mờ, toàn bộ ô cần Manager đối chiếu. Không gọi provider ngoài hoặc thay model trong lần sửa này; không ghi dữ liệu ứng dụng.
- Browser dùng đối tượng dựng từ ảnh nguồn, API giả lập trong bộ nhớ: hiện tất cả ô ngay, không có lớp ảnh/contour mặc định; kéo đúng một ô chỉ đổi hình học của một ID, hoàn tác khôi phục toàn bộ và lưu giữ số ô. Kéo đỉnh, chồng/tắt ảnh đối chiếu, hiệu chuẩn, xác nhận và xuất bản, trạng thái ô và mở lại editor đều đạt. 1440/820/390 px × sáng/tối không tràn ngang.
- 23 test bãi đỗ đạt; toàn bộ unit suite 1.183 đạt, 1 payment database test bỏ qua theo baseline. Ba HTTP/Swagger test đạt. Build Web thành công, không warning/error. Các tiến trình Web/trình duyệt/probe và cổng kiểm thử đã dừng.
- Không cần migration mới. Với bản nháp cũ, dùng **Dựng lại từ bản gốc** để tạo lại các đối tượng; sơ đồ đã xuất bản chỉ đổi khi Manager xuất bản rõ ràng.

### Căn đều theo dãy và làm gọn nhãn

- Ba hồi quy mới: ảnh quét bị lệch nhẹ vẫn có kích thước ô cùng dãy đồng đều; dãy ô nhỏ có khe đứt nét vẫn được nhận diện; giữ riêng các nhóm kích thước khác nhau và không thêm ô vào lối đi. Hai lỗi đầu đã tái hiện thất bại trước sửa. Tổng 26 test bãi đỗ được kiểm tra trong toàn bộ suite: 1.186 đạt, 1 test payment database bỏ qua như baseline.
- Web build đạt, không warning/error; ba HTTP/Swagger test đạt. Browser với hình học dựng từ ảnh nguồn đạt chọn/kéo đúng một ô, hoàn tác/lưu, hiệu chuẩn, đối chiếu/xuất bản và cập nhật trạng thái; 1440/820/390 px × sáng/tối không tràn ngang. Nhãn quá nhỏ được ẩn, vẫn đọc được khi chọn hoặc zoom.
- Đối chiếu cục bộ ảnh nguồn 800×445: 108 vùng cần kiểm tra, không phải số ô thực đã xác minh. Một lượt dựng hình khoảng 3,8 giây trên máy kiểm tra (không gồm Gemini; đây là đo thời gian cục bộ, không phải benchmark nhiều môi trường). Ảnh còn có vùng nhận diện thiếu/nhầm; không tuyên bố kết quả giống hoàn toàn thiết kế hoặc phục hồi kích thước thi công từ ảnh mờ.
- Chỉ áp dụng căn chỉnh trong luồng dựng lại rõ ràng; không tự sửa bản nháp người dùng đang vẽ, không ghi database khi đo thử. Không đổi model/khóa AI, không cần migration. Tiến trình kiểm thử và mã harness tạm đã được dọn.

### Kiểm chứng bộ công cụ thủ công

- 36 trường hợp bãi đỗ trong toàn bộ unit suite: 1.196 đạt, một test payment database bỏ qua theo baseline. Có kiểm tra biểu tượng xoay, xuất bản không có ô quản lý, JSON giữ điểm đường cong, từ chối NaN/điểm ngoài khung/đầu trùng/hình vuông méo và giữ các bản vẽ cũ.
- Bốn HTTP/Swagger test đạt, gồm lưu/xuất bản/đọc lại đường thẳng, đường cong, chữ T và vật cản tròn qua API thật trên TestServer. Bốn bài kiểm tra hình học JavaScript đạt: nét ngang/dọc/ngược ở biên trang, tỷ lệ vuông/tròn, đuôi T giữ thanh ngang qua 24 góc xoay, đường cong và ký hiệu hữu hạn. Dùng `node --test tests/frontend/parking-shapes.test.cjs`.
- Browser WASM thật, `PARKING_MANUAL_ONLY=1 node tests/frontend/parking-runtime.browser.cjs`: vẽ 11 công cụ, tự trở về Chọn, kéo điểm cong, tăng chiều dài T theo lưới, xoay và nhập 360°, nhân bản/hoàn tác, lưu/xuất bản không tạo ô giả, popup bản vẽ trống giữ nguyên sơ đồ đã xuất bản. 1440/820/390 px × sáng/tối không tràn ngang; kiểm tra trực quan hatch, đường nét và chữ ở cổng.
- Luồng browser cũ cũng đạt: tạo/nhân bản/hoàn tác ô, mở mục AI tùy chọn, nhập/lưu/xuất bản, kéo riêng một ô và đỉnh, hiệu chuẩn, ảnh đối chiếu và giữ trạng thái khi sửa lại. Web build không warning/error. Không chạy AI bên ngoài hoặc ghi nghiệp vụ vào database ứng dụng trong kiểm thử; các tiến trình và cổng thử đã dừng.

### Kiểm chứng trang trình vẽ riêng

- Toàn bộ unit suite: 1.197 đạt, một payment database test bỏ qua theo baseline. Test mới xác minh route editor giữ đúng role/policy và layout riêng. Web build không warning/error.
- Browser xác minh tạo bãi đi vào editor, không có DOM của app header/nav/footer/danh sách bãi; 11 công cụ, kéo điểm cong, đuôi T, xoay, lưu/xuất bản, quay về đúng bãi. Cảnh báo quay lại khi chưa lưu và popup bản vẽ trống đều giữ sơ đồ đã xuất bản.
- Editor và trang quản lý được kiểm tra riêng tại 1440/820/390 px × sáng/tối: khung vẽ chiếm viewport, thanh trên và zoom dưới không bị khuất, không tràn ngang; ngăn thuộc tính thu gọn mở/đóng được. Đã đối chiếu ảnh chụp giao diện sáng/tối. Luồng sơ đồ cũ, đối chiếu nguồn, hiệu chuẩn và quản lý trạng thái vẫn đạt. Không sửa backend/database; không cần migration. Các tiến trình thử và cổng đã giải phóng.

### Kiểm chứng chọn vùng và xóa nhóm

- Sáu test JavaScript đạt, bổ sung khung kéo xuôi/ngược, không chọn hình chỉ bị cắt ngang, hình xoay, hình tròn và biên thực đường cong. Toàn bộ unit suite 1.197 đạt, một payment database test bỏ qua theo baseline; Web build không warning/error.
- Browser thật chọn đúng ba đối tượng, xóa bằng nút và Delete; một lần hoàn tác khôi phục cả nhóm đúng ID/hình học, làm lại đúng; Escape bỏ chọn. Chọn không đánh dấu dữ liệu đã sửa. Đã xác nhận xóa nhóm rồi lưu/mở lại nháp còn tám đối tượng, trong khi bản đã xuất bản vẫn giữ 11 đối tượng; chỉ thay bản đang quản lý sau xuất bản rõ ràng.
- Luồng vẽ thủ công và luồng sơ đồ cũ đều đạt, bao gồm sáng/tối ở 1440/820/390 px. Không đổi API/database hoặc quyền; không ghi dữ liệu ứng dụng khi thử. Các tiến trình kiểm thử và cổng đã giải phóng.

Các file chính: `ParkingContracts.cs`, `ParkingDrawingRules.cs`, backend `ParkingWorkspace.cs`, `ParkingPlanGeometry.cs`, `ParkingObjectReconstruction.cs`, `GeminiParkingPlanRecognition.cs`, frontend `Pages/ParkingManagement.razor`, `Pages/ParkingEditor.razor`, `Components/ParkingWorkspace.razor(.cs/.css)`, `ParkingEditorLayout.razor(.css)`, `ParkingCanvas.razor(.css)`, `parking-editor.js`, `parking-shapes.js`; kiểm thử tại `ParkingWorkspaceTests`, `ParkingHttpTests`, `ParkingManualDrawingTests`, `ParkingPostgresTests`, `parking-shapes.test.cjs` và `parking-runtime.browser.cjs`. `Fixtures/parking-46.png` là ảnh giả lập do agent tạo, không đưa ảnh gốc của người dùng vào source kiểm thử.

### Sao chép, dán và di chuyển nhóm

- Thêm nút **Sao chép**, **Dán** ở đầu thanh công cụ, trạng thái số đối tượng trong bộ đệm; hỗ trợ Ctrl/Cmd+C, Ctrl/Cmd+V và Ctrl/Cmd+D (nhân bản một hình hoặc nhóm). Phím tắt chỉ áp dụng khi khung vẽ có tiêu điểm, không chiếm thao tác sao chép văn bản trong ô nhập liệu.
- Sao chép không sửa bản nháp hoặc lịch sử hoàn tác. Bộ đệm là ảnh chụp độc lập trong bộ nhớ của phiên editor, không đọc/ghi clipboard hệ điều hành, không lưu browser storage. Dán lặp tạo ID mới và mã ô đỗ không trùng; giữ nguyên loại hình, điểm cong, góc xoay, đường bao và cờ cần đối chiếu. Sau khi dán, cả nhóm được chọn; dùng công cụ Chọn để kéo một hình và dịch chuyển toàn bộ nhóm.
- Giữ khoảng cách tương đối giữa các hình, giới hạn cả nhóm trong khung kể cả khi xoay; từ chối toàn bộ lượt dán nếu quá giới hạn đối tượng hoặc nhóm không vừa khung. Dán, nhân bản nhóm và di chuyển nhóm mỗi thao tác có thể hoàn tác một lần. Bản xuất bản chỉ thay đổi qua quy trình xuất bản hiện có; không thay API, database hoặc phân quyền.
- Kiểm chứng: 10 test hình học JavaScript và 37 test bãi đỗ đạt; Web build không warning/error. Browser WASM kiểm tra nút/phím tắt, mã ô mới, sao chép không đánh dấu sửa, dán lặp, nhân bản nhóm, kéo nhóm và hoàn tác; luồng sơ đồ cũ và kiểm tra sáng/tối tại 1440/820/390 px đạt. API giả lập chỉ trong bộ nhớ kiểm thử, không ghi database ứng dụng.
- Các bổ sung đề xuất tiếp: tạo nhanh dãy ô kèm đánh số, khóa đối tượng/lớp, xuất PNG/PDF. Căn hàng/giãn đều đã được bổ sung trong phần dưới.

### Shift chọn nhóm, căn chỉnh và đo khoảng cách

- Trong công cụ Chọn, Shift + nhấp thêm/bỏ từng hình khỏi nhóm; Shift + Enter cũng hỗ trợ chọn/bỏ hình đang có tiêu điểm. Thả Shift rồi kéo một hình đã chọn để dịch chuyển cả nhóm, giữ khoảng cách tương đối. Chọn/bỏ chọn không thay đổi dữ liệu hoặc lịch sử hoàn tác.
- Khi chọn từ hai hình, hiển thị thước đo khe hở ngay trên canvas và bảng **Căn chỉnh và khoảng cách** trong ngăn thuộc tính. Có hướng Ngang/Dọc, nhập khe hở chính xác, **Cùng hàng** (mép trên và xếp tách theo ngang), **Cùng cột** (mép trái và xếp tách theo dọc). Với từ ba hình, **Giãn đều** chia khoảng hở giữa các mép và giữ vị trí hai hình ngoài cùng, kể cả kích thước hình khác nhau.
- Đo theo khung bao chiếu lên trục đã chọn, có tính xoay, đỉnh đường bao và cực trị đường cong; khe âm được ghi rõ là chồng khung theo trục đo. Khoảng cách hiển thị bằng m/cm. Bản thủ công mới dùng tỷ lệ 100 bước tọa độ = 1 m; bản cũ chưa biết tỷ lệ cần đặt kích thước thực trước khi đo/căn theo khe hở. Không coi khoảng cách giữa hai hình là một bài toán giãn đều: dùng ô nhập khe hở, nút Giãn đều cần ít nhất ba hình.
- Căn chỉnh là một thao tác hoàn tác, giữ ID, nhãn, loại, kích thước, góc và điểm điều khiển. Không cập nhật một phần khi kết quả vượt khung hoặc không đủ chỗ. Dữ liệu hình học dùng hợp đồng lưu nháp/xuất bản hiện có; không thêm API, migration hoặc tự cập nhật bản đã xuất bản.
- Kiểm chứng: Web build không warning/error; 14 bài hình học JavaScript và 37 bài bãi đỗ đạt. Browser thật kiểm tra Shift thêm/bỏ hình, kéo nhóm, thước đo, nhập khe, căn hàng, giãn đều, hoàn tác và đổi hướng đo; lưu khe hở rồi mở lại vẫn giữ hình học, bản xuất bản không đổi. Ngăn thuộc tính mới kiểm tra tại 820/390 px; đối chiếu ảnh sáng/tối và luồng sơ đồ cũ đạt. Không ghi database thật hoặc gọi Gemini khi kiểm thử; tiến trình và cổng thử đã giải phóng.

### Không gian vẽ tự do và kích thước thực (25/11/2026)

- Bổ sung trường tùy chọn `ParkingDrawing.InfiniteCanvas=false` để giữ tương thích JSON/API/bản xuất bản cũ. Editor dùng không gian tự do, cho phép vẽ/kéo/đổi kích thước/nhân bản/căn chỉnh ngoài vùng cũ và tọa độ âm; lăn chuột kéo khung nhìn, Ctrl + lăn chuột thu/phóng. **Xem toàn bộ** lấy biên nội dung thay vì biên trang. Không tăng kích thước trang giả hoặc dịch lại mọi hình khi đi qua tọa độ âm.
- Bản thủ công mới dùng tỷ lệ 100 bước tọa độ = 1 m; UI nhập X/Y/rộng/cao bằng m, khe hở và thước đo chuyển đổi m/cm. Không hiển thị số “đơn vị vẽ” cho Manager. Bản cũ chưa có tỷ lệ hiện mục **Đặt kích thước thực**: chọn hình có chiều rộng đã biết, nhập m, xác nhận; hoặc dùng hiệu chuẩn hai điểm trên bản gốc. Chưa đặt tỷ lệ thì không tự giả số đo vật lý, thao tác căn theo khoảng cách bị khóa.
- **Cùng hàng/Cùng cột** vừa căn trục vừa xếp tách các hình theo khe hở, sửa trường hợp sáu chữ T chồng thanh ngang. `LABEL`, `ENTRANCE`, `EXIT`, `GATE`, `LANE` là lớp ký hiệu/chú thích được phép đè; không lấy chúng làm mốc chia khe hở. Giữ hình học, ID, nhãn, quay, điểm điều khiển và hoàn tác. Khe hở mặc định 0,3 m; đổi sang cm giữ cùng khoảng cách thực.
- Không gian tương tác không có mép trang; lưu trữ vẫn kiểm tra tọa độ hữu hạn trong ±1 tỷ để tránh tràn số, tối đa 1.000 đối tượng quản lý như trước. Bản nháp và bản xuất bản giữ tách biệt, phân quyền/concurrency/audit không đổi. Dùng JSONB và snapshot hiện có, không cần migration hoặc sửa dữ liệu thật.
- Kiểm chứng hồi quy: test sáu T ban đầu cho khe -90 thay vì 30, sau sửa đúng cả năm khe. 17 test hình học và 38 test bãi đỗ đạt; năm HTTP/Swagger test đạt, gồm lưu/xuất bản/đọc lại tọa độ âm và xa hơn 10.000 qua API thật trên TestServer. Browser kiểm tra sáu T tách 25 cm, đổi m/cm, xếp vượt trang cũ, kéo cả nhóm sang tọa độ âm, lưu/mở lại, pan bằng bánh xe, ngăn thuộc tính responsive và sáng/tối. Không gọi AI hoặc ghi database ứng dụng khi thử.

### Xoay đồng loạt nhóm đối tượng (25/11/2026)

- Khi chọn từ hai hình bằng Shift hoặc Chọn vùng, ngăn thuộc tính có **Xoay cả nhóm**: trái/phải 90°, 180° và góc xoay thêm tùy ý. Góc là phần xoay thêm so với bố trí hiện tại, không ghi đè góc riêng của mỗi hình. Không yêu cầu hiệu chuẩn vì góc không phụ thuộc đơn vị chiều dài.
- Canvas hiện khung chọn, tâm chung và tay nắm xoay phía trên. Kéo để xoay cả nhóm, giữ Shift theo bước 15°; tay nắm có thể nhận tiêu điểm, trái/phải xoay 1°, Shift + trái/phải xoay 15°. Hình chữ T, ô đỗ, đường cong, tường và ký hiệu xoay theo cùng phép biến đổi cứng: đổi vị trí tâm và góc của từng hình quanh tâm nhóm, không kéo giãn hoặc đổi khoảng cách tương đối.
- Giữ ID, nhãn, kích thước, góc tương đối, Outline, ControlPoints và cờ đối chiếu. Chỉ hình đang chọn thay đổi; thao tác xoay ghi một bước hoàn tác, hủy kéo khôi phục ảnh chụp trước thao tác. Giữ kiểm tra tọa độ hữu hạn/biên đối với bản cũ và không ghi một phần khi xoay không hợp lệ. Lưu/xuất bản dùng hợp đồng hình học hiện có, không thêm API, migration hoặc quyền.
- Kiểm chứng: 19 test hình học JavaScript đạt, gồm so sánh từng điểm thế giới của nhóm hỗn hợp sau các góc -90/90/180/37,5/360°, không sửa nguồn, bảo toàn dữ liệu đường cong, từ chối xoay vượt biên hoặc góc không hữu hạn. Browser WASM kiểm tra xoay 11 loại hình cùng lúc, nhập 37,5°, tay nắm 90°, phím Shift + phải 15°, undo/redo chính xác và lưu/mở lại nhóm sáu chữ T 180°. Luồng sao chép, căn khoảng cách, khung tự do, sáng/tối, ngăn thuộc tính trên 1440/820/390 px vẫn đạt. Dữ liệu kiểm thử nằm trong bộ nhớ, không gọi AI hoặc ghi database ứng dụng.

### Đường căn thông minh khi kéo/vẽ (25/11/2026)

- Bật mặc định **Căn thông minh** trong thanh công cụ; áp dụng mọi loại đối tượng chỉnh sửa, kể cả vật cản, ô đỗ, đường vẽ và ký hiệu. Khi kéo hình hoặc nhóm đến gần các mép/tâm của hình khác, hiện nét đứt tím và bắt dính trong ngưỡng 6 pixel màn hình. Ngưỡng theo màn hình, không theo mét, để cảm giác kéo ổn định khi thu/phóng. Bỏ chính các hình đang kéo và lớp TRACE cũ khỏi tập mốc căn.
- Khi đang kéo, hiện số đo khoảng hở tới các hình gần nhất theo ngang/dọc bằng m/cm, dùng tỷ lệ đã xác nhận. Đánh dấu cùng màu và dấu bằng khi đặt giữa hai hàng xóm có khe bằng nhau hoặc nối tiếp nhịp khoảng cách của hai hình trước. Chưa có tỷ lệ vẫn có đường căn hình học, không tự gán số đo vật lý.
- Hỗ trợ đầu mút khi tạo hình mới; hình vuông/tròn chỉ giữ đường chỉ dẫn trùng với mép/tâm thật sau khi khóa tỷ lệ. Giữ Alt để tạm bỏ cả bắt dính và lưới; tắt Căn thông minh để chỉ giữ cơ chế lưới. Nhóm được dịch bằng một độ lệch chung, không thay khoảng cách nội bộ, góc hoặc kích thước.
- Đường căn/số đo trực tiếp chỉ là lớp SVG tạm, không chặn thao tác chuột, không tạo đối tượng hay ghi lịch sử. Chỉ chốt một bước hoàn tác khi thả chuột; bỏ lớp tạm khi kết thúc/hủy kéo hoặc đổi thao tác. Không sửa database/API, không tự chỉnh lại bản vẽ cũ khi mở trang.
- Kiểm chứng: 24 test JavaScript đạt, gồm hai vật cản ở xa, căn mép/tâm, ngưỡng theo zoom, khe bằng nhau ở giữa và đầu dãy, giữ cấu trúc nhóm, bỏ mốc tự tham chiếu và toàn bộ loại hình (có góc xoay). Browser thật kiểm tra nét đứt nối hai vật cản, khe 6 m, Alt kéo tự do, bật/tắt bắt dính, hai khe 2,5 m bằng nhau, kéo nhóm và lưu/mở lại. Luồng thủ công/xoay/sao chép/khung tự do và luồng nguồn cũ đều đạt tại 1440/820/390 px sáng/tối. API chỉ giả lập trong bộ nhớ kiểm thử, không gọi AI hoặc ghi dữ liệu ứng dụng.

### Khắc phục hồi quy B2 → B3 (25/11/2026)

- Đối chiếu read-only hai bản nháp thật: cùng SHA-256 nguồn `5CF243BB4F09B13A3A6F5F85DD6904B06657DD8D4DB2CD07A50456722AAB4643`. B2 có 8 SPACE, 2 WALL, 1 LANE và qua kiểm tra không chồng ô; B3 có 8 SPACE, 4 LINE và vi phạm chồng ô. Không cập nhật hai bản nháp hoặc bản xuất bản khi kiểm chứng.
- Kiểm thử hồi quy trước bản sửa tái hiện việc luồng cũ nhận B3 chồng ô và chia lại bản B2 thành 35 đối tượng. Lấy B2/B3 cùng ảnh gốc làm fixture để kiểm tra đường nhận diện thật qua HTTP provider giả lập, không khẳng định đó là một lần Gemini nhận diện mới.
- Bỏ `ParkingBayRowAlignment` và bước remap từ nét ảnh sau nhận diện; không tự dịch, co giãn hay xoay ô để khớp nét xe. Chỉ chuyển sang hình chữ nhật chuẩn khi bốn góc thực sự tạo hình chữ nhật; tứ giác xấp xỉ giữ nguyên đường bao. Kiểm tra hướng chỉ phát hiện mâu thuẫn rõ để yêu cầu AI đọc lại, không tự đổi hình học.
- Khôi phục model riêng bãi đỗ `gemini-4-hydrogen` và suy luận mặc định, thay cấu hình `gemini-3.5-flash`/LOW của lượt sửa trước. Biến môi trường/secret `Parking:Ai:Model` nếu có vẫn được ưu tiên. Không tự xoay model khi hết quota hoặc gặp 503. Cần khởi động lại API sau khi đổi cấu hình.
- Prompt phân biệt tường có bề rộng/gạch chéo WALL, nét đơn LINE và vùng lối đi LANE. Sơ đồ đơn giản có LANE được đối chiếu toàn khung hai lượt, không chia vùng lại. Nếu lượt đối chiếu bỏ hết tường/lối đi hoặc trả hình học lỗi thì giữ bản đầu hợp lệ, báo chưa đối chiếu xong.
- Dùng cùng kiểm tra giao nhau hình xoay/tứ giác ở nhận diện, ghép vùng, application boundary và xuất bản. Kết quả AI chồng ô không được ghi đè bản nháp; AI có một lượt đọc lại để sửa. Ghép vùng gây chồng ô giữ bản tổng quan hợp lệ. Bản vẽ thủ công vẫn cho chỉnh nháp dang dở; xuất bản vẫn kiểm tra nghiêm.
- Browser dùng snapshot B2 qua API giả lập trong bộ nhớ: đúng 8 SPACE/2 WALL/1 LANE, tường dùng mẫu gạch chéo, kéo riêng từng ô, undo/redo, lưu/mở lại, 1440/820/390 px sáng/tối đạt. Đây là kiểm tra giao diện và dữ liệu B2 đã lưu, không phải bằng chứng độ chính xác của một lượt AI mới.
- Thử lại ảnh gốc đã được người dùng cho phép gửi Gemini: Hydrogen trả 503 sau 5,2 giây, retry hết hạn đọc 40 giây; không có bản mới để đánh giá độ khớp ảnh. Giữ lỗi dịch vụ và bản nháp hiện tại. Vì vậy chưa xác nhận khả năng dựng mới B2 hay sơ đồ phức tạp khi dịch vụ hoạt động trở lại.
- Kiểm chứng cuối cho bản sửa hồi quy: API/Web build không warning/error; 139 unit test thuộc bãi đỗ và các AI liên quan, 64 architecture test, 5 integration test HTTP/Swagger và 24 test JavaScript đạt. Sửa thêm nhãn ô trong trình vẽ dùng màu chữ theo theme, tránh xanh đậm khó đọc trên nền tối; browser xác nhận màu chữ và sáu tổ hợp kích thước/sáng tối. Các tiến trình probe và Web/Chrome kiểm thử đã dừng, các cổng kiểm thử đã giải phóng.

### Loading và kết quả nhận diện giữa màn hình (25/11/2026)

- Tải tệp/nhận diện lại dùng hộp thoại modal ở giữa màn hình, theo thành phần thông báo chung PropFlow; có vòng chờ, mô tả thao tác và nền mờ. Không hiển thị thanh tiến độ nhỏ phía trên trong các thao tác AI này; không hiển thị phần trăm/tiến độ giả.
- Trong lúc xử lý, khóa thao tác lặp và đóng ngoài/Escape. Khi nhận kết quả, chuyển cùng hộp thoại sang thông báo; kết quả `Recognized=false`, lỗi API và lỗi xử lý công cụ trong luồng này hiện popup, không lặp lại banner đầu trang. Nút Tiếp tục chỉnh sửa đóng popup để trở lại bản vẽ. Không tự gọi lại Gemini hoặc tự sửa bản vẽ khi đóng thông báo.
- Dùng cờ `Recognized` trong API hiện có, không suy trạng thái từ nội dung câu thông báo. Không thay backend, dữ liệu, API contract hay thuật toán nhận diện. Hủy khi rời trang không phát sinh popup lỗi. Sửa thuộc tính `aria-busy` của hộp thoại chung thành token `true`/`false` đúng chuẩn để chuyển trạng thái chờ và quy tắc hiển thị footer hoạt động nhất quán.
- Web build đạt, không warning/error. Browser thật với phản hồi kiểm thử trong bộ nhớ xác nhận modal đúng giữa tại 1440/820/390 px sáng/tối, không tràn khung, Escape không đóng loading, chỉ một lượt gửi, kết quả thành công/AI không nhận diện/lỗi HTTP 503 đều hiển thị đúng; đóng lỗi giữ bản vẽ và bật lại thao tác. Luồng vẽ, tải tệp, xuất bản, đổi trạng thái ô, sửa lại, hiệu chuẩn và đối chiếu nguồn vẫn đạt. Kiểm tra giao diện không gọi Gemini hoặc ghi database thật.
- 14 unit test về hộp thoại/thông báo đạt; các Web/Chrome do agent tạo đã dừng và cổng thử đã giải phóng.

### Đối chiếu ảnh B3 vẫn sai sau cập nhật (25/11/2026)

- Đọc lại database bằng giao dịch read-only: JSON B3 giống nguyên byte bản hồi quy trước sửa (SHA-256 JSON `B50D28B3901369E5B21DCF2E50A4925F1F7D0110EE031F6F71067EC6FCB81E96`). B2 cũng chưa đổi. Đây là bản nháp cũ giữ lại, không phải bằng chứng một lượt AI mới vẫn tạo cùng hình.
- B3 hiện có 8 SPACE và 4 LINE, không có WALL/LANE; các đối tượng vẫn là công cụ vector của editor nhưng chọn sai loại/hình học. Kiểm tra nhận diện với đúng B3 bị từ chối bởi code hiện tại; B2 giữ nguyên hình học. Hai kiểm thử hồi quy chạy lại đạt.
- Thử lại đúng ảnh nguồn đã được người dùng cho phép gửi: `gemini-4-hydrogen` trả 503/UNAVAILABLE cả lượt đầu 5,6 giây và lần thử lại 7,4 giây. Không có drawing mới; không ghi database. Chưa thể khẳng định chất lượng nhận diện mới đã khắc phục khi dịch vụ chưa trả bản vẽ hợp lệ. Không khôi phục B3 bằng cách ghi đè B2 hoặc gọi đó là kết quả AI mới.

### Nâng cấp nhận diện có kiểm chứng hình học (25/11/2026)

Phạm vi được người dùng đồng ý: tách đọc ý nghĩa/đối chiếu hình học, đọc tổng thể và từng vùng, kiểm tra đường bao, sửa riêng vùng có vấn đề, tạo bộ dữ liệu đánh giá. Giữ module PropertyAssets, Manager phê duyệt bản nháp; không đổi trạng thái bãi đang quản lý, không tích hợp xe/cảm biến và không ghi đè B2/B3 để giả làm kết quả AI mới.

#### Đối chiếu đường nét

- `ParkingSourceGeometry` đo đường bao SPACE/WALL/LINE/CURVE trên ảnh gốc trước lớp lưới tham chiếu. Tách biên nhị phân để mảng tô đặc không được coi là vạch hình học ở mọi vị trí. LANE, chữ, khối mô tả/cây/cổng không bị kiểm tra giả như bốn cạnh có mực.
- Kiểm tra sai hướng, cạnh thiếu bằng chứng, giao nhau; dùng AABB sweep làm broad phase và SAT chính xác cho các đa giác lồi/hình xoay. Một cặp LINE bao dải có nét tô/gạch chéo được cảnh báo có thể phải là WALL; không tự đổi mọi cặp nét song song thành tường.
- Đường bao lớn hơn khép kín quanh một SPACE được cảnh báo khả năng bắt nhầm nét xe bên trong (chỉ khi có đủ bằng chứng hình học); không tự khẳng định loại phương tiện hoặc suy ra xe hiện diện. Không cam kết bắt được mọi trường hợp nhầm xe/ô.
- Chỉ các đối tượng được đánh dấu chưa chắc chắn mới được thử chỉnh cạnh; tối đa 24 đối tượng/lượt kiểm tra. Dịch cạnh trong 3% cạnh ngắn và tối đa 2,5 pixel nguồn, góc thử ±1°, cả bốn cạnh sau chỉnh phải có hỗ trợ raster mạnh hơn, diện tích thay đổi tối đa 3%, không tạo chồng ô. Nếu không đủ điều kiện thì giữ nguyên và cảnh báo. Không dùng mẫu hàng để co giãn/ép đều/xoay 90° cả dãy.

#### Đọc nhiều vùng và sửa có giới hạn

- Lượt đầu được yêu cầu đọc tổng quan. Với sơ đồ dày (khoảng trên 30 ô), provider có thể trả khung mặt bằng và hạ tầng chính với `complete=false`; khi khung hợp lệ, chuyển sang ba vùng chi tiết. Không đưa ô đại diện của cả dãy vào SPACE. JSON bị cắt/trả thiếu trường vẫn không được chấp nhận.
- Chia theo trục dài thực của mặt bằng, có chồng mép và khung sở hữu riêng cho tâm đối tượng. Chiếu từ ảnh cắt về tọa độ gốc có xử lý sai số pixel nhỏ; không tráo x/y hoặc dùng tỷ lệ ảnh vuông cho ảnh dọc.
- Giữ các ô đã có bằng chứng đường biên tốt; lỗi của một vùng không bỏ các vùng hợp lệ khác. Kiểm tra xung đột của các đối tượng thay đổi, giữ ID/nhãn khi ghép được với đối tượng cũ, làm duy nhất mã ô trước kiểm tra từng vùng. Nếu không làm bước này, nhiều vùng cùng trả P-001 sẽ khiến vùng sau bị bỏ dù hình học hợp lệ — đã có test sơ đồ dọc bắt lỗi đó.
- Sau đối chiếu chung, chỉ cắt lại cụm có lỗi giao nhau/hướng/công cụ tường hoặc cạnh chưa chắc chắn có bằng chứng cần sửa. Không tự cắt lại mọi khối mô tả chỉ vì AI nói chưa chắc loại khối. Ô mới trong lượt sửa vùng thiếu bằng chứng nét nguồn không được thêm để thay cho vùng đã đúng.
- Tối đa bốn request provider cho một thao tác (kể cả retry và đọc vùng), không quay model/key để né quota. Giữ thời hạn cấu hình tổng 75 giây. Hết quota ngày dừng các lượt chưa bắt đầu; các request đang chạy song song vẫn được giới hạn bởi ngân sách. Vùng không đọc/ghép được có số đếm riêng và cần Manager kiểm tra. Không coi số vùng thành công là tỷ lệ chính xác.

#### Giao diện và dữ liệu

- Thêm `ParkingDrawing.RecognitionReview` tùy chọn: số đối tượng đã đo, số đã chỉnh cạnh, vùng chưa ghép, danh sách cảnh báo với ID đối tượng và trạng thái báo cáo đã cũ. JSON cũ vẫn đọc được; không đổi bảng và không cần migration. Đây là metadata tư vấn, không phải quyền phê duyệt, không thay kiểm tra xuất bản phía server.
- Khung “Kiểm tra bản dựng” đặt đầu bảng thuộc tính, hiện các cảnh báo đầu tiên và cho chọn thẳng một/nhóm đối tượng. Viền nét đứt đánh dấu đối tượng cần đối chiếu. Không hiển thị phần trăm chính xác do AI tự chấm.
- Sửa thủ công làm báo cáo chuyển sang trạng thái cũ, bỏ highlight đo nét cũ và nhắc cần đối chiếu lại; undo/redo khôi phục đúng snapshot. Lưu/mở lại giữ metadata. Các ô AI vẫn cần Manager đối chiếu trước xuất bản như luồng hiện có.

#### Dữ liệu đánh giá và giới hạn bằng chứng

- `Fixtures/parking-b2`: ảnh thật cùng hai snapshot được người dùng đối chiếu. Báo cáo phát hiện B3 thiếu 2 WALL + 1 LANE và có 6 cặp SPACE giao nhau; B2 giữ nguyên loại khối và góc.
- Dữ liệu sinh có 400 ô với nét xe bên trong tại 0°, 17°, 45°, 135°: kiểm tra biên, không đổi góc/cạnh, giao nhau và thời gian xử lý. Có thêm test đi qua toàn bộ reader: tổng quan thiếu chi tiết → ba ảnh cắt → ghép đủ 400 ô trong bốn request giả lập.
- `Fixtures/parking-quality/complex-source.jpg` là Test.jpg của người dùng. Annotation chỉ đánh dấu hai vùng mặt nước, KHÔNG phải ground truth đầy đủ của các ô đỗ, cây, đường hoặc cổng. Không suy phần trăm chính xác toàn ảnh từ hai vùng này.
- `ParkingGeometryDatasetTests` xuất JSON khi đặt `PROPFLOW_PARKING_EVALUATION_DIR`. Kết quả là đo hình học/replay và benchmark; không phải kết quả Gemini trực tiếp hoặc độ chính xác trên mọi bản thiết kế. Cần bổ sung annotation độc lập của các bản vẽ thật chưa dùng khi chỉnh thuật toán trước khi công bố số liệu độ chính xác.

#### Kết quả kiểm chứng của bản nâng cấp

- Bản cuối: 172 unit test thuộc bãi đỗ, client AI dùng chung và hộp thoại đạt; trong đó có 104 ca bãi đỗ (103 ca trước bổ sung kiểm tra mảng tô đặc). 5 integration test HTTP/Swagger, 64 architecture test và 24 test JavaScript đã đạt trong lượt triển khai. API/Web build thành công, không warning/error ở các build ứng dụng; warning BL0006 trong các bộ test renderer cũ và CS0618 của công cụ probe không thuộc build ứng dụng.
- Browser thật: báo cáo đặt ngay đầu bảng thuộc tính, nằm trong viewport ở 1440/820/390 px sáng/tối, chọn đúng nhóm theo cảnh báo, sửa thủ công đánh dấu báo cáo cũ, undo khôi phục, save giữ metadata. Luồng vẽ/nhân bản/import/đối chiếu/xuất bản/trạng thái ô/hiệu chuẩn vẫn đạt. Dữ liệu browser và HTTP test cô lập, không ghi database ứng dụng.
- Benchmark cuối cho bộ kiểm tra 400 ô ở bốn góc: khoảng 59,8–88,9 ms trên máy chạy kiểm thử; đây là xử lý hình học, không phải thời gian gọi AI hoặc tỷ lệ chính xác nhận diện.
- Thử thật lại ảnh chéo đã được người dùng cho phép gửi: `gemini-4-hydrogen` trả 503/UNAVAILABLE sau 11,6 giây, retry tiếp tục 503 sau 3,3 giây; tổng khoảng 16,9 giây, không trả drawing. Chưa có bằng chứng chất lượng sinh mới từ Gemini sau nâng cấp. Không ghi đè các bản nháp B2/B3 hay bản xuất bản để thay thế bằng dữ liệu kiểm thử.
- Các thay đổi là code/JSON tùy chọn; cần build lại và khởi động lại cả API và Web. Agent chỉ chạy cấu hình LiveVerification và tự dọn các tiến trình kiểm thử, không dừng phiên Debug do người dùng mở.

### Chẩn đoán lỗi không nhận diện được ảnh và thử lại có giới hạn — 25/11/2026

- Kiểm tra thật bằng cùng khóa/cấu hình: metadata của `gemini-4-hydrogen` và một câu hỏi chữ tối thiểu trả 200 (khoảng 1,5 giây). Ảnh chéo đã được người dùng cho phép gửi vẫn gặp timeout 40 giây hoặc 503. Tăng chờ đọc lên 60 giây hay giảm output xuống 8.192 token trong công cụ chẩn đoán chưa tạo được bản dựng. Không áp dụng hai thay đổi này vào cấu hình sản phẩm vì chưa có bằng chứng hiệu quả.
- Yêu cầu ảnh tối thiểu trên endpoint Interactions cũng trả 503, với thông điệp model đang có nhu cầu cao. Đối chứng `gemini-3.8-flash` trả cùng thông điệp 503; `gemini-2.5-flash` trả 404 không còn khả dụng cho người dùng mới dù xuất hiện trong metadata. Không chuyển model sản phẩm theo danh sách metadata, không tự hạ chất lượng và không đổi khóa để né quota. Lỗi này chưa được chứng minh là hết token/quota; quota ngày 429 là nhánh xử lý riêng.
- `GeminiStructuredClient` bổ sung metadata `RetryAfter` tùy chọn cho media, đọc dạng giây hoặc HTTP-date, bỏ giá trị không hợp lệ và chuẩn hóa ngày đã qua về 0. Không đưa thông điệp lỗi thô của provider vào giao diện/log; lời gọi chữ dùng chung không tự thêm retry.
- Reader thử lại tối đa hai lần cho HTTP 408/429/5xx, lùi thời gian 1 rồi 2 giây kèm jitter khi server không chỉ định chờ. Nếu có `Retry-After`, không gọi sớm hơn chỉ định; nếu không còn đủ ngân sách chờ thì dừng ngay và thông báo thời gian yêu cầu. Vẫn tối đa bốn request gồm cả đối chiếu/cắt vùng, deadline đọc/đối chiếu và tổng 75 giây. Hết quota ngày dừng ngay; HTTP 400/401/403/404 không retry. Không retry lỗi hình học như lỗi dịch vụ.
- Popup nhận diện phân biệt 503 quá tải/gián đoạn với quota ngày và cấu hình. Bản nháp hiện có vẫn được giữ khi không tạo được kết quả hợp lệ. Nếu lượt đầu đã hợp lệ nhưng đối chiếu lỗi, giữ kết quả đó với cảnh báo chưa hoàn tất.
- Ba ca hồi quy ban đầu tái hiện thất bại: không hồi phục sau hai lần 503 ngắn, chỉ thử một lần rồi bỏ, và bỏ qua `Retry-After: 120`. Đã bổ sung kiểm tra hồi phục, dừng đúng ngân sách, chờ thật theo header, HTTP-date/giá trị sai, không retry lỗi cấu hình và giữ bản dựng đầu khi đối chiếu lỗi.
- Thử lại ảnh thật sau sửa: HTTP 503 sau khoảng 34,9 giây, chờ khoảng 1,16 giây, retry tiếp tục 503 sau khoảng 3,6 giây; hết ngân sách đọc gần 40 giây nên không gọi thêm. Không có drawing mới và không ghi database. **Đã sửa khả năng chịu lỗi phía ứng dụng; chưa thể xác nhận nhận diện ảnh hoạt động trở lại khi provider vẫn quá tải.** Khôi phục dịch vụ Gemini là điều kiện còn thiếu để kiểm chứng chất lượng sinh hình thật.

Tham chiếu cơ chế retry: [Google Gemini troubleshooting](https://aistudio.google.com/docs/troubleshooting#retry-strategy). Kết quả HTTP và thời gian ở trên là đo trực tiếp trong tác vụ, không suy từ tài liệu.

Kiểm chứng sau sửa: tập hồi quy chọn 173 ca; 172 ca đạt trong lượt tổng, ca còn lại được cập nhật kỳ vọng số request từ 3 lên 4 do chính sách hai retry và chạy lại đạt. 5 integration test HTTP/Swagger và 64 architecture test đạt. API build cấu hình LiveVerification thành công, 0 warning/error. Không sửa giao diện/hợp đồng HTTP, không cần migration, không thay model/secret đang cấu hình. Cần khởi động lại API sau khi build để dùng cơ chế mới.

Ngày 27/11/2026, cùng ảnh thật nhận 503 hai lần từ Hydrogen; lần thứ ba chỉ còn khoảng 5,4 giây và bị hủy. Đối chứng Gemini 3.8 Flash cũng nhận ba lỗi 503. Reader chỉ gửi lại khi sau thời gian chờ còn ít nhất 10 giây, giữ nguyên giới hạn tổng và hiển thị mã 503 nếu lượt thử lại hết giờ. Đây là sửa cách xử lý yêu cầu khi dịch vụ gián đoạn; lượt thử thực tế chưa nhận được bản dựng mới.

#### Mở bản AI vừa tạo để chỉnh các ô chồng

Nếu Gemini đã trả hình học đúng định dạng nhưng sau đối chiếu vẫn còn ô chồng, Manager có thể mở bản AI trực tiếp trong trình vẽ và chọn các ô được đánh dấu. Bản này được trả riêng dưới dạng bản để đối chiếu, giữ bản nháp đã lưu và sơ đồ xuất bản. Manager có thể chọn **Lưu nháp**, hoặc sau khi đối chiếu các ô, chọn **Xuất bản sơ đồ → Lưu nháp và xuất bản**. Máy chủ kiểm tra giao nhau khi xuất bản và trả ID của hai ô chồng để Manager chọn đúng đối tượng cần chỉnh. Lỗi dịch vụ, dữ liệu sai định dạng và nhận diện không tạo ra đối tượng vẫn không có bản để mở.

### Cổng kiểm chứng nhận diện trước khi phát hành hoặc demo

1. Tái hiện bằng phản hồi mô phỏng trước. Ghi bước lỗi (`đọc`, `đối chiếu` hoặc `đọc vùng`), mã HTTP và số lượt gọi. `503` thuộc nhóm dịch vụ gián đoạn; `429` quota ngày có nhánh riêng; JSON sai, sai hướng và chồng ô là lỗi dữ liệu nhận diện. Giữ ca lỗi thành kiểm thử chạy được mà không gửi ảnh ra ngoài.
2. Chạy các test tên `Parking` trong `PropFlow.UnitTests` và các test HTTP `ParkingHttpTests` trong `PropFlow.IntegrationTests`. Xác nhận các ca bên dưới cùng với hai hồi quy B2/B3, hình xoay, ảnh nhiều vùng và quyền xuất bản. Khi có sửa giao diện, chạy thêm `node tests/frontend/parking-runtime.browser.cjs`. Build API và Web trước khi kiểm tra môi trường demo.
3. Chỉ dùng lượt Gemini thật làm kiểm tra cuối. Chạy một lần trên môi trường demo với ảnh được phép gửi. So sánh ảnh gốc với số ô, chiều nghiêng, tường, lối đi và vùng còn thiếu. Kết quả yêu cầu là bản vừa dựng và chỉnh được từng đối tượng; chạy lại ca nhiều vùng nếu demo có giới thiệu khả năng đó. Ghi tổng thời gian, tổng lượt gọi và `TotalTokens` nếu Gemini trả chỉ số sử dụng. Dừng các lần thử live khi gặp 503/429; một lượt 200 chỉ xác nhận môi trường đã hoạt động tại thời điểm kiểm tra.

| Ca kiểm chứng | Tiêu chí đạt |
| --- | --- |
| Gemini liên tục trả 503 ở bước đọc | Nhiều nhất hai lần gửi ảnh. Lần thử lại duy nhất phải tôn trọng `Retry-After` và còn đủ thời gian. Khi kết thúc với 503, thao tác mới trong thời gian chờ không gửi thêm ảnh. |
| 503/timeout ở bước đối chiếu | Lượt đối chiếu lỗi dừng luôn. Bản dựng hợp lệ từ lượt đọc vẫn mở được và được ghi là chưa đối chiếu xong. |
| Hết quota ngày | Dừng thử lại. Thông báo rõ hạn mức ngày. |
| Hình học sai, thiếu vùng hoặc chồng ô | Báo phần cần kiểm tra. Bản dựng chồng ô chỉ mở để chỉnh; bản nháp cũ còn nguyên đến khi lưu, và kiểm tra xuất bản vẫn chặn ô chồng. |

Thời gian chờ sau 503 mặc định 30 giây, chỉnh bằng `Parking__Ai__OverloadCooldownSeconds` từ 1 đến 120 giây. Khi `Retry-After` của Gemini dài hơn, dùng thời gian Gemini yêu cầu. Thời gian chờ dùng chung theo model trong mỗi tiến trình API. Một thao tác có tối đa bốn request gồm cả đọc vùng và giới hạn tổng mặc định 75 giây. Chi tiết request và số token dựa trên chỉ số Gemini trả về. Thời gian chờ giới hạn tiêu hao lượt gọi; khả năng sinh bản vẽ live vẫn phụ thuộc dịch vụ Gemini khả dụng. [Hướng dẫn thử lại của Gemini](https://aistudio.google.com/docs/troubleshooting#retry-strategy)

### Công cụ vẽ được phép và bản nhận diện một phần

Gemini chọn loại đối tượng từ danh sách công cụ của trình vẽ. Với chi tiết thực sự nhìn thấy nhưng thiếu ký hiệu, dùng khối có sẵn kèm nhãn, ví dụ chữ nhật ghi “Mặt nước”. `OTHER`, `TRACE` và các loại ngoài thanh công cụ bị loại. Nếu AI trả một phần bản vẽ hoặc vài đối tượng sai định dạng, Manager có thể mở những hình hợp lệ để chỉnh. Bản này cần lưu nháp chủ động và qua kiểm tra xuất bản như các bản khác. Nếu dịch vụ báo lỗi trước khi trả đối tượng, sơ đồ vẫn chưa có dữ liệu AI để mở.

Các mẫu sân đỗ và tầng hầm được dùng để bổ sung ba nhóm công cụ:

| Nhóm | Công cụ |
| --- | --- |
| Giao thông | Vạch qua đường, lối đi bộ/vỉa hè, mũi tên lưu thông, vạch đứt, biển báo, vòng xuyến |
| Dải phân cách và vật cản | Vùng cấm đỗ, gờ chặn bánh, cột kết cấu, đảo/dải cây xanh, cây bóng mát |
| Hạ tầng | Thanh chắn barie, chốt bảo vệ, dốc, thang bộ, thang máy, đèn chiếu sáng |

Hướng dẫn Gemini có ví dụ phân biệt vạch đỗ, hình xe, gờ chặn, đường kích thước và ký hiệu tầng hầm. Đây là hướng dẫn nhận diện qua ví dụ trong prompt. Với trang có nhiều mặt bằng, AI được yêu cầu chọn một mặt bằng chính. Trường hợp ô dành cho người khuyết tật vẫn dùng `SPACE` và có thể giữ ký hiệu trên nhãn. Chỉ `SPACE` sinh ra ô quản lý và gắn giá khi xuất bản.

Khi Gemini trả 503 hoặc gián đoạn ở lượt đọc và máy chủ dựng được hình từ nét ảnh, trả bản dựng cục bộ ngay. Lượt mới trong thời gian chờ hoặc khi Gemini chưa được cấu hình dùng xử lý cục bộ. API trả cờ `localPreview` kèm bản xem trước để trình vẽ mở thẳng trên khung vẽ và ghi rõ nguồn. Thuật toán giữ các đường bao dưới dạng hình chữ nhật và các nét dài dưới dạng đường thẳng, không tự gán chúng thành ô đỗ. Kết quả chưa lưu, có thể kéo/chỉnh/xóa và đối chiếu ảnh gốc trước khi chọn loại đối tượng và lưu. Máy chủ giới hạn độ phân giải phân tích và thời gian xử lý cho nhánh này. Ảnh không có nét đủ rõ có thể vẫn không cho kết quả. Có thể tắt nhánh cục bộ bằng `Parking__Ai__EnableLocalFallback=false`.

Với hai dãy ô nghiêng đối diện, nhánh cục bộ kiểm tra cặp vạch biên, nhịp ô lặp, độ khớp của bốn cạnh từng ô và khoảng trống giữa hai dãy. Khi các dấu hiệu cùng đạt, dùng `SPACE` cho từng ô, `WALL` cho hai dải biên và `LANE` cho lối đi. Hai dãy khớp góc riêng để giữ hướng nghiêng ngược nhau. Nếu thiếu dấu hiệu hoặc các ô giao nhau, dùng lại hình học xem trước `RECT`/`LINE`. Ô từ nhánh này vẫn cần xác nhận trước xuất bản.

Sơ đồ có vạch hở dùng bản dựng nét bên cạnh phần khối kín đã nhận diện. Với bản vẽ ít mảng tối, thuật toán làm mảnh nét, lần theo các nhánh nối nhau rồi chuyển thành đoạn chỉnh sửa được. Nét có cùng phương và trùng phần lớn được gộp. Giao điểm chữ T được dựng bằng `DIVIDER` khi hình sau khi căn khớp vẫn bám nét gốc. Mốc kích thước phía trên chỉ được bỏ khi phát hiện cặp biên dọc và trục đo có vạch chia. Khi chưa đủ đường bao, giữ vạch bằng `LINE` để Manager đối chiếu thay vì đoán số ô đỗ. Giữ `RECT` cho các vùng kín chưa phân loại được.

Vạch kết thúc ngắn có hai nhánh đối xứng được dùng làm đầu của `DIVIDER` khi các điểm ảnh xác nhận đây là đầu vạch. Với ô hở, kết hợp cạnh đáy, hai vạch bên và dấu kết thúc ở miệng ô để đề xuất `SPACE`. Loại đề xuất nằm trong vùng kín hoặc giao với ô đề xuất khác. Manager xác nhận các ô trong bản nháp và xuất bản, rồi mới đặt giá và trạng thái hiển thị cho cư dân.

Dãy có ít nhất ba vạch phân cách song song với bước lặp và chiều dài tương đương có thể tạo ô hở bằng chính các vạch đó, kể cả khi không có đầu chữ T. Dải lưng chung cắt qua giữa nhiều vạch được dùng để tách hai dãy đối diện. Chỉ suy ra cạnh miệng ô khi phần giữa miệng thực sự hở và không có vạch chia xuyên tâm. Khi ô được dựng, hình chữ nhật tạm bị vùng ô bao phủ sẽ được bỏ để tránh hiện hai lớp cho cùng một vị trí. Ô hở thiếu bằng chứng tiếp tục hiện dưới dạng vạch để người dùng bổ sung.

Trên sơ đồ màu, nhánh cục bộ tìm dải cây liền khối, vạch qua đường, mũi tên theo trục ngang/dọc và ô có vạch trắng song song, cạnh sau và nhịp lặp. Gờ chặn bánh chỉ được đề xuất khi các thanh nhỏ cùng kiểu xuất hiện trong nhiều ô đã nhận diện. Với bản CAD nền tối, ưu tiên nét sáng trung tính để giảm ảnh hưởng của xe và đường kích thước có màu. Ký hiệu nhỏ và chi tiết chưa đủ nét có thể cần Gemini hoặc Manager bổ sung.

Hai hàng ô quay lưng vào nhau được tách khi có vạch ngang thật trên ảnh. Ô kín chỉ được đề xuất khi có đủ bốn cạnh và bằng chứng lặp lại theo dãy. Bộ nhận diện cục bộ cũng tìm biên bãi, vạch đứt, thanh chắn sọc đỏ trắng, dấu hiệu chốt bảo vệ, biển báo tròn, vòng xuyến và vùng gạch chéo vàng. Mã ô và chữ chỉ lối vào/ra được đọc từ vùng chữ có bằng chứng trên ảnh. Mã chưa đọc đủ rõ dùng mã tạm để Manager đối chiếu. Ghi chú ngoài các mẫu chữ cục bộ có thể dùng Gemini khi dịch vụ khả dụng.

Nếu các ô trong kết quả Gemini và bộ nhận diện cục bộ khớp về vị trí, hệ thống bổ sung các ký hiệu và ghi chú bám ảnh mà Gemini bỏ sót. Bước này không gọi thêm Gemini hay tự tạo ô mới trong bản dựng Gemini.
