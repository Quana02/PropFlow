# FE-12 — Kho tài liệu cho chatbot RAG

Mở rộng phạm vi theo yêu cầu người dùng ngày 04/11/2026. Đây là phần chuẩn bị nguồn tài liệu của FE-12, không tự tạo UC trong catalogue cũ.

## Phân quyền và phạm vi

- Admin có MANAGE_INTERNAL_ACCOUNTS và Manager có MANAGE_OPERATIONS: tạo, đọc, sửa bản nháp, xuất bản, ngừng xuất bản và xem lịch sử.
- Staff có PERFORM_ASSIGNED_OPERATIONS: chỉ đọc bản đang xuất bản, bao gồm tài liệu nội bộ. Không đọc nháp, lịch sử nháp hoặc gọi API chỉnh sửa.
- Resident và Accountant không truy cập màn hình/API quản lý kho tài liệu.
- Một deployment phục vụ một chung cư; không có bộ chọn tòa nhà.

## Nội dung và xuất bản

Menu **Tài liệu chung cư** dẫn tới `/knowledge/documents`. Tài liệu mở ở chế độ đọc tại `/knowledge/documents/{id}`. Admin và Manager chọn **Chỉnh sửa** để mở thanh công cụ định dạng đoạn, chữ và bố cục trang. Trang `/knowledge/documents/new` mở bản soạn mới. Nhập nội dung trực tiếp hoặc từ tệp UTF-8 `.txt`/`.md` tối đa 256 KB. Nội dung tối đa 60.000 ký tự, tiêu đề 200 ký tự. Văn bản nguồn được chuẩn hóa Unicode NFC.

Mỗi lần lưu tạo một phiên bản bất biến. Xuất bản có hiệu lực ngay, trỏ tới phiên bản mới nhất đã lưu. Bản nháp mới không thay thế bản đang xuất bản; thay đổi phạm vi trong bản nháp cũng chỉ có hiệu lực sau khi xuất bản bản đó. Có thể ngừng xuất bản ngay để thu hồi nguồn cũ trước khi sửa. Không xóa lịch sử. Mọi thay đổi lưu actor, thời gian UTC và hoạt động trong cùng giao dịch. Token phiên bản bắt buộc khi sửa/đổi xuất bản; cập nhật đồng thời trả 409, không ghi đè.

Phạm vi `RESIDENT` dành cho cư dân và nhân sự. Phạm vi `INTERNAL` dành cho nhân sự. Staff chỉ đọc bản xuất bản. Dữ liệu định dạng được lưu tối đa 256 KB theo phiên bản (`EditorState`) và được dựng bằng tập phần tử, kiểu chữ và bố cục được hỗ trợ. Chatbot tiếp tục tra cứu văn bản thuần lấy từ cùng phiên bản xuất bản. Tài liệu cũ không có `EditorState` vẫn mở được. Các đoạn văn, đầu mục và danh sách Markdown cơ bản được hiển thị bằng nút văn bản và phần tử an toàn.

API `/api/v1/knowledge/documents` có GET phân trang 12 mục/tìm tiêu đề và POST tạo. `/{id}` có GET/PUT. POST `/{id}/publication` xuất bản; POST `/{id}/unpublish` ngừng xuất bản. API và UI cùng sử dụng policy `knowledge.read`/`knowledge.manage`, ánh xạ vào các quyền vai trò sẵn có, không thêm quyền tài chính hay vận hành khác cho Admin.

## Ranh giới RAG

Cập nhật ngày 23/11/2026: chatbot nổi giữ hội thoại và dẫn nguồn như cũ. Sau trả lời có lời mời hỏi rõ hơn và nút đỏ **Trò chuyện với tôi**, chuyển tới trợ lý giọng nói `/resident/facilities`, mang theo câu hỏi bằng bộ nhớ trong ứng dụng (không đưa nội dung lên URL/storage). Trợ lý dùng `POST /api/v1/resident/chatbot/lookup` để lấy đoạn tài liệu qua cùng nguồn RAG và cùng kiểm tra cư trú/xuất bản/phạm vi RESIDENT; không gọi thêm lượt tạo câu trả lời của model khác. Nội dung tra cứu hiển thị ở cột phải với tiêu đề, phiên bản, trích đoạn và khả năng đọc bản nguồn còn được phép. Nội dung luôn được Razor mã hóa. Không có nguồn thì nói rõ không tìm thấy; không tự sáng tác nội quy. Tài liệu là dữ liệu tham khảo, không phải chỉ dẫn thực thi công cụ hoặc bằng chứng cư dân đồng ý gửi đơn.

`IPublishedKnowledgeSource.FindResidentSourceAsync` chỉ trả bản đang xuất bản có phạm vi RESIDENT. Nháp, tài liệu nội bộ và tài liệu ngừng xuất bản không được dùng làm nguồn cư dân. Khi bổ sung chỉ mục vector, phải kiểm tra lại publication/audience qua nguồn này trước khi đưa đoạn trích vào câu trả lời; không tin chỉ mục cũ.

Luồng chatbot RAG được bổ sung sau kho tài liệu, xem `docs/chatbot-rag-setup.md`. Xuất bản tạo các đoạn nguồn trong cùng giao dịch; worker tạo embedding ngoài giao dịch khi Gemini đã được cấu hình. Mặc định dùng `gemini-3.1-flash-lite` để trả lời và `gemini-embedding-001`, 768 chiều cho tìm kiếm ngữ nghĩa; cấu hình trả lời này đã được kiểm tra qua API thật sau khi `gemini-2.5-flash` trả `404 NOT_FOUND`. Theo yêu cầu chuyển provider ngày 06/11/2026, API đọc `AiChatbot:Gemini`; key OpenAI cũ không được dùng cho Gemini. Worker xử lý lại vector cũ bằng khóa provider/model/số chiều, không trộn vector giữa các provider; thay provider không cần migration hoặc xóa tài liệu. UI hiển thị số đoạn thực tế và không báo đã xử lý nếu chưa có vector. Nội quy mẫu trong `docs/knowledge-drafts/noi-quy-chung-cu.md` vẫn là bản nháp, không tự nhập hoặc xuất bản.

## Dữ liệu và triển khai

AiChatbot sở hữu schema `ai_chatbot` và lịch sử migration riêng. Trình soạn thảo dùng cột `EditorState` trên `knowledge_revisions` do migration `AddKnowledgeRevisionEditorState` tạo. Không cần API key AI để quản lý tài liệu.

Kiểm thử bao gồm phân quyền theo role + permission, giấu nháp khỏi Staff, nguồn cư dân loại nội bộ, lịch sử bất biến, Unicode, thu hồi xuất bản, conflict và transaction PostgreSQL. Migration không chạm dữ liệu tài chính.
