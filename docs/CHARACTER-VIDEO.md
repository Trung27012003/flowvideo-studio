# Video theo ảnh nhân vật — v0.17

**Tải ảnh → chọn nhân vật → nhập một prompt → tự phân cảnh, tạo video, lời dẫn, phụ đề và MP4.** Bộ ảnh được gửi thật trong API, không chỉ lưu trong hồ sơ hoặc thêm mô tả vào prompt.

## Cách dùng

1. Tạo/chọn dự án rồi vào **Viết kịch bản**. Mở mục **Một prompt → video với nhân vật của bạn**.
2. Bấm **Thêm / sửa ảnh nhân vật**. Tạo hồ sơ cho mỗi người, nhập tên/mô tả và chọn hoặc tải **1–3 ảnh PNG/JPEG** (nên có chính diện, nghiêng, toàn thân). Bấm **Tạo hồ sơ** hoặc **Cập nhật hồ sơ** để lưu.
3. Quay lên phần video nhân vật, bấm **Tải lại danh sách nhân vật**, chọn một hoặc hai người.
4. Nhập prompt, ví dụ: “An mặc áo vàng xuất hiện ở cảnh đầu; Bình mặc áo xanh xuất hiện sau; cuối cùng cả hai đi dạo ở Đà Lạt. Phong cách điện ảnh, lời dẫn tiếng Việt.”
5. Chọn số cảnh/giây mỗi cảnh, khung dọc/ngang và giọng. Mặc định 3 cảnh × 5 giây, 720p. Các thiết lập này xác định thời lượng cơ sở; không tự suy ra mọi thiết lập từ câu chữ trong prompt.
6. Bấm **Kiểm tra lượt và dự toán**, rồi **Tạo video với nhân vật**. Nếu bật **Dừng để tôi duyệt kịch bản**, hệ thống chỉ viết kịch bản và chờ **Duyệt và tạo các cảnh**; chưa gửi tạo video.
7. Theo dõi lịch sử, xem/tải MP4 khi hoàn tất. Có thể hủy hoặc tải lại trạng thái nếu mất kết nối.

Mỗi lần bắt đầu chụp lại version/nội dung/bộ ảnh của hồ sơ. Sửa/xóa hồ sơ sau đó không thay đổi workflow đang chạy. Bản nháp storyboard hiện tại được giữ nguyên; workflow có snapshot và kết quả riêng.

## Phân vai và truyền ảnh

- Tối đa **2 nhân vật, mỗi người 3 ảnh**, tổng tối đa **6 ảnh/20 MiB**, mỗi ảnh tối đa **10 MiB**.
- Server gửi danh sách cast có mã cố định cho bước phân cảnh. Mỗi cảnh phải trả đúng mã nhân vật xuất hiện hoặc `NONE`. Mã lạ bị từ chối trước khi gọi tạo video.
- Cảnh có An nhận bộ ảnh An; cảnh có Bình nhận bộ ảnh Bình; cảnh có cả hai nhận cả hai bộ ảnh. Cảnh không có nhân vật đã chọn dùng text-to-video. Prompt ảnh/video có thông tin thứ tự ảnh tương ứng với từng tên.
- Gemini nhận các phần `{type:"image", mime_type, data}` theo thứ tự đã chụp, tiếp theo là prompt; không thay ảnh bằng collage hoặc mô tả.
- Ảnh phải là tài nguyên thuộc cùng dự án, còn file, đúng giới hạn và có header PNG/JPEG. Kiểm tra này không phải đánh giá chất lượng ảnh hoặc nhận diện người.
- Với storyboard thông thường, gắn hồ sơ vào cảnh rồi lưu cũng tự chuyển ảnh nhân vật khi tạo ảnh/video. Tạo ảnh có tham chiếu dùng OpenAI `/v1/images/edits` với multipart `image[]`; không có ảnh vẫn dùng `/v1/images/generations`. Video có thể thêm ảnh riêng bằng bộ chọn cũ, nhưng tổng vẫn tối đa 6.

## Nhà cung cấp và chi phí

- `OPENAI_API_KEY`: phân cảnh và TTS. Giọng mặc định `alloy`; narration/phụ đề theo từng cảnh, chưa phải giọng riêng của từng nhân vật.
- `GEMINI_API_KEY`: video. Workflow này hiện dùng **`gemini-omni-1.2-flash`**, hỗ trợ nhiều ảnh qua Interactions API. Video AI có thể từ chối một số ảnh/nội dung tùy quyền tài khoản và chính sách provider.
- Tạo ảnh thông thường mặc định mới **`gpt-image-1.5`**; vẫn tôn trọng `OPENAI_IMAGE_MODEL` do người dùng cấu hình. Đổi mặc định vì tài liệu OpenAI ghi `gpt-image-1` đã ngừng hoạt động ngày 23/10/2026. Model mới làm thay đổi cache key; ảnh/video đã lưu vẫn dùng được.
- Workflow một prompt dùng **một lượt phân cảnh + số lượt video theo cảnh + tối đa một TTS/cảnh**; không phát sinh bước tạo ảnh AI trung gian. Giá cần người dùng tự nhập trong ngân sách dự án, không lấy hóa đơn tự động.
- Giữ trước dự toán toàn batch, gồm tối đa **2.000 ký tự TTS/cảnh**, trước khi lưu hàng đợi. Đây là mức giữ tối đa, không phải lượng ký tự thực tế hay hóa đơn. Hạn mức phân cảnh/video/TTS dùng chung với các công cụ cũ.
- Cache tạo ảnh/video thông thường có tính đến bộ ảnh và thứ tự ảnh. Cùng RequestId workflow không tạo thêm công việc/giữ tiền; bắt đầu một lượt mới có thể phát sinh phí mới.
- Hủy/lỗi/Unknown không tự hoàn dự toán. Đối soát thủ công các khoản chưa gửi/được hoàn theo thực tế provider; ảnh/video đã gửi có thể vẫn hoàn tất vào thư viện.

## Trạng thái và khôi phục sau gián đoạn

`Queued → Planning → Review (nếu chọn) → Producing → Succeeded / Failed / Unknown / Canceled`.

Video được giữ lượt ở trạng thái `Reserved` khi chờ phân cảnh/duyệt, worker không gửi chúng tới provider. Tác vụ và khoản giữ dự toán được lưu nguyên tử. Bước TTS/render sử dụng production pipeline và QA hiện có. Giữ thời lượng cảnh cơ sở; nếu lời dẫn dài hơn thì kéo dài cảnh để không cắt lời, nên thời lượng cuối có thể tăng. Âm thanh gốc từ clip AI được bỏ, lời dẫn được ghép riêng như pipeline trước.

Nếu ứng dụng dừng trong lúc gửi AI, không tự replay. Bước phân cảnh đang chạy chuyển Unknown; video chưa gửi bị hủy. Các bước local của production pipeline tiếp tục theo cơ chế hiện có. Hủy muộn không đổi một production đã hoàn tất thành trạng thái Canceled.

## Dữ liệu và tương thích

- Hồ sơ thêm `ReferenceIds` tùy chọn, vẫn đọc ảnh đơn `ReferenceId` cũ. Snapshot, clone, import/export và kiểm tra phạm vi được cập nhật cho cả bộ ảnh.
- Gói hồ sơ JSON vẫn schema 1 và bỏ toàn bộ liên kết ảnh khi xuất/nhập; storyboard JSON portable cũng bỏ liên kết media như trước.
- Backup dự án mới xuất **schema 2** để ứng dụng cũ không âm thầm bỏ mất liên kết nhiều ảnh. v0.17 khôi phục được schema 1 và 2. Mọi ảnh được chép độc lập và ánh xạ ID.
- ZIP không đóng gói lịch sử CharacterVideoRun/hàng đợi/chi phí/API key, không tự chạy lại AI sau restore.
- Hai bảng generation thêm cột `ReferenceIdsJson` bằng upgrade idempotent, giữ dữ liệu cũ; bảng mới `CharacterVideoRuns` giữ request, snapshot hồ sơ, plan và ID con.

## API

| Endpoint | Công dụng |
|---|---|
| POST `/api/projects/{id}/character-videos/quote` | Kiểm tra bộ ảnh và dự toán, không giữ tiền/gọi AI |
| POST `/api/projects/{id}/character-videos` | Bắt đầu bằng CharacterVideoRequest |
| GET `/api/projects/{id}/character-videos` | 50 workflow gần nhất, snapshot, plan và renderId |
| POST `/api/projects/{id}/character-videos/{runId}/approve` | Duyệt plan đã chụp |
| POST `/api/projects/{id}/character-videos/{runId}/cancel` | Hủy các bước chưa gửi và render |

Request gồm `requestId`, `prompt`, `characterIds`, `sceneCount` (1–5), `seconds` (3–15), `ratio`, `speech`, `voice`, `reviewPlan`. Các profile CRUD/resolve hiện có nhận `referenceIds` tùy chọn; tổng ảnh khác nhau của một hồ sơ không quá 3.

![Giao diện workflow nhân vật trong bài test (ảnh màu minh họa)](character-video.png)

## Mức bảo đảm

Ảnh tham chiếu **hỗ trợ** giữ nhận diện; không bảo đảm khuôn mặt/trang phục đúng 100%, không có nhận diện sinh trắc học, LoRA, so sánh mặt tự động hoặc tự tạo lại cảnh sai. Người dùng cần xem video và có thể dùng bước duyệt kịch bản. Ảnh tải lên và nội dung vẫn phụ thuộc khả năng của model.

Test dùng HTTP provider mô phỏng để kiểm tra bytes/MIME/thứ tự ảnh, phân vai, quota/budget, cancel/restart và tạo MP4/SRT/QA thật bằng FFmpeg. Chưa gọi AI tính phí bằng key thật, chưa đo chất lượng giữ mặt thực tế. Browser dùng upload/profile/quote thật; các REST trạng thái AI được mock để kiểm tra UI, tải MP4 thật và bố cục mobile.

Tài liệu provider đã đối chiếu ngày 14/12/2026: [Gemini Omni, tối đa 6 ảnh](https://aistudio.google.com/docs/omni), [OpenAI Image Edits](https://platform.openai.com/docs/api-reference/images/createEdit).
