# Triển khai qua GitHub Actions và GHCR

Ngày chuẩn bị: 02/12/2026. Workflow hiện là bản local đã kiểm cú pháp; chưa có lần chạy GitHub hoặc triển khai AWS bằng workflow này. Tài liệu này thay quy trình chuyển image build local cho các đợt tiếp theo.

## Chuẩn bị commit có phạm vi

Review `git diff` trước khi stage. Không dùng `git add .`: workspace còn nhiều tài liệu/dataset và script từ các tác vụ cũ. Không đưa secrets, SDK archive, artifact, backup hoặc dữ liệu Hiyori lên Git.

Các thay đổi tracked của đợt này: `.gitignore`, hai component `ParkingPurchases.razor`/`UtilityInsightsManagement.razor`, các test Architecture/Unit/AuthenticationFlow đã sửa, `tests/frontend/directory-excel.real-e2e.cjs` và `parking-real-qa.cjs`. Danh sách chính xác được ghi trong `docs/testing/Pulled-Code-249f23d-Release-Review.md`.

Các file mới cần đưa cùng commit:

```text
.dockerignore
.github/workflows/verified-release.yml
deploy/docker/Dockerfile
deploy/docker/prepare-sdk.ps1
deploy/docker/http-health.sh
deploy/server/apply-registry-release.py
tools/deployment/ReleaseVerification/ReleaseVerification.csproj
tools/deployment/ReleaseVerification/Program.cs
tests/frontend/utility-real-qa.cjs
docs/deployment/cicd-guided-release.md
docs/testing/Pulled-Code-249f23d-Release-Review.md
```

Không cần stage cả thư mục `deploy/` hoặc `tools/`. Chủ dự án tự commit/push bằng Visual Studio hoặc Git sau khi xem danh sách staged, sau đó merge các thay đổi cần phát hành vào `main` qua PR. Lấy full SHA của commit trên `main` sau merge; nếu squash/rebase thì SHA sẽ khác commit trên nhánh feature. Không dùng lại HEAD 249f23d trước khi commit.

## Đăng ký và chạy workflow

Chỉ phát hành từ `main`. Workflow từ chối khi chọn nhánh khác hoặc khi SHA chưa thuộc lịch sử `origin/main`; không build/publish nhánh feature/dev. Cho phép chọn một commit đã review trong lịch sử `main`, không phụ thuộc HEAD di chuyển trong lúc job chạy. Image, bundle và receipt server đều ghi nguồn `main`; server kiểm nhãn nguồn trước khi dừng API.

Workflow `workflow_dispatch` cần tồn tại trên nhánh mặc định `main` để có thể kích hoạt lần đầu. Đưa workflow và các file hỗ trợ lên `main` qua PR theo quy trình repository; không force-push hoặc tự đổi nhánh mặc định. [Hướng dẫn GitHub](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow).

1. Mở repository → Actions → **Verified PropFlow release** → Run workflow.
2. Chọn **Use workflow from: main** và nhập full SHA 40 ký tự của commit trên `main` cần triển khai vào `release_commit`.
3. Lần đầu để `publish_images=false`. Job phải build, test, rehearsal migration và chạy browser thật thành công. Nếu CI thất bại, sửa nguyên nhân rồi tạo commit mới; không bỏ gate để lấy image.
4. Sau khi đạt, chạy với cùng SHA và `publish_images=true`. Lần này build và kiểm lại, chỉ push chính các image đã được browser kiểm trong cùng job. Summary trả về hai tham chiếu `ghcr.io/quana02/propflow-{api,web}@sha256:...`.
5. Tải artifact của đúng run; xem TRX, receipt browser, `source-commit.txt`, `migrations.json`, `upgrade.sql` và image digests. Image publish xong chưa có nghĩa AWS đã deploy.

SDK 8.0.314, ASP.NET image 8.0.33, PostgreSQL image 18.4 và Node runner 24.22.3 giữ đúng baseline đang kiểm. GitHub actions được pin bằng commit SHA. Job dùng PostgreSQL fixture riêng và secrets tổng hợp; không nhận secrets AWS/SMTP/Gemini/SePay.

## Áp dụng trên AWS sau khi CI đạt

Chỉ dùng digests của run đã review. Nếu GHCR package private, chủ dự án đăng nhập registry trên server bằng credential có quyền đọc package; nhập trực tiếp trên server, không đưa token vào chat, Git, lệnh history hoặc file evidence. Dùng `DOCKER_CONFIG` tạm có quyền 0700 và xóa credential tạm sau khi pull/deploy xong. Registry quyền truy cập còn phải xác minh khi chạy thật.

Chuyển đúng `deploy/server/apply-registry-release.py` từ commit đã kiểm lên thư mục release server. Agent đối chiếu file với bundle trong API image khi kết nối được; không tải/chạy script từ nguồn khác.

Lệnh dưới là mẫu, **chỉ thay bằng SHA và hai digests thật sau CI**, không chạy nguyên placeholder:

```bash
sudo python3 /home/ubuntu/propflow/release/deploy/server/apply-registry-release.py \
  --commit FULL_40_CHARACTER_COMMIT \
  --api ghcr.io/quana02/propflow-api@sha256:API_DIGEST \
  --web ghcr.io/quana02/propflow-web@sha256:WEB_DIGEST
```

Script kiểm image labels/platform, migration baseline và checksum SQL trước khi dừng API. Sau đó backup custom archive và kiểm đọc toàn bộ archive, áp dụng migration trong transaction, cấp quyền runtime cho ba bảng mới, đối chiếu dữ liệu cũ theo projection migration đã duyệt, cập nhật image tag và kiểm health/HTTPS. Không restore DB, không thay secret/Nginx/runtime, không dọn Docker volumes. Script từ chối deploy khi còn cuộc gọi khẩn cấp đang hoạt động.

Nếu lỗi sau khi dừng API, script khôi phục cấu hình image trước và kiểm health; giữ additive migrations, không tự restore backup gây mất dữ liệu mới. Rollback chỉ là cơ chế giảm rủi ro: vẫn phải xem receipt và test nghiệp vụ, đặc biệt trạng thái cuộc gọi mới hoặc dữ liệu được tạo trong thời gian chuyển bản.

Sau PASS: kiểm từ bên ngoài HTTPS, đăng nhập các role, FE-15.8 contact/help, guard email mẫu, menu bãi đỗ/hợp đồng/thống kê. Không gửi email thật hoặc tạo giao dịch chỉ để smoke khi chưa được yêu cầu. Lưu receipt gồm commit/digests/backup/health. Không báo deploy xong chỉ dựa vào Actions xanh.

## Trạng thái đang chờ ngày 02/12

Local đã kiểm; chưa commit/push các bản sửa và workflow, chưa chạy GitHub Actions, chưa publish GHCR, chưa deploy AWS. SSH tới 18.139.80.247 vẫn timeout sau khi chủ dự án thêm 118.69.34.209/32. Website public vẫn trả 200. Có thể dùng Lightsail browser SSH cho bước server sau khi CI có artifact; không chuyển ngược sang deploy archive local để bỏ qua quy trình đã chốt.
