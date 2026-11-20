# Giao diện dễ bắt đầu — v0.16

Giao diện mặc định chuyển sang nền sáng, thẻ trắng, chữ xanh đậm và nút hành động chính màu xanh dương. Áp dụng cho trang tạo video, thư viện, kịch bản, sắp xếp cảnh, giọng/phụ đề và các bảng công cụ AI.

## Luồng cho người mới

1. Bấm **Bắt đầu tạo video**, đặt tên và tạo dự án.
2. Bấm **Thêm ảnh hoặc video**, sau đó bấm các tệp muốn dùng. Dấu ✓ cho biết đã chọn; nút lên/xuống đổi thứ tự, điểm vào/ra dùng để cắt clip.
3. Giữ thiết lập ban đầu hoặc chọn video dọc/ngang và chất lượng. Các mục nhạc, phụ đề, hiệu ứng nằm trong **Thêm nhạc, phụ đề hoặc hiệu ứng**, không bắt buộc phải mở.
4. Bấm **Tạo video ngay** trên thanh hành động cố định. Trạng thái và video hoàn tất ở **3. Video của bạn**; chọn Xem hoặc Tải MP4.

Ba nút hướng dẫn đầu trang chuyển thẳng đến chọn nội dung, thiết lập hoặc kết quả. Bàn phím cũng chuyển tiêu điểm tới đúng phần; tùy chọn giảm chuyển động của hệ điều hành được tôn trọng ở điều hướng này.

## Bố cục và thao tác

- Nội dung cần chọn xuất hiện trước thiết lập trong cả thứ tự HTML, thứ tự đọc và bố cục desktop. Trên điện thoại hai phần xếp dọc.
- Nút tạo video luôn nằm trong màn hình ở trang Tạo video. Khi chưa chọn tệp, thanh hành động nói rõ cần chọn ảnh/video; khi đang gửi yêu cầu, nút hiện trạng thái xử lý.
- Menu dùng nhãn Tạo video, Ảnh và video, Viết kịch bản, Sắp xếp cảnh, Giọng đọc & phụ đề, Hướng dẫn. Điện thoại vẫn có chữ, không chỉ còn biểu tượng.
- Tạo/mở dự án khác, đổi tên/sao chép và các bảng hồ sơ/backup/ngân sách được thu gọn hoặc đặt sau nội dung chính. Phần Hướng dẫn có các bước thao tác bằng tiếng Việt.
- Chữ nội dung/nhãn nhập chủ yếu 14 px, tiêu đề 18–32 px. Nút có vùng bấm tối thiểu 44 px; nút tạo video lớn hơn. Ô nhập có chiều cao thống nhất, đường viền và trạng thái focus rõ.
- Upload có thể nhận tiêu điểm bằng bàn phím; tệp đã chọn có `aria-pressed`. Các phần đích nhận focus sau khi bấm bước hướng dẫn.
- Màu chữ, nền, đường viền và nút được đổi ở cả component con. Các mã màu của phụ đề/đồ họa **trong video xuất** được giữ nguyên; thay theme không đổi màu video.

![Giao diện máy tính](white-workspace.png)

![Giao diện điện thoại](white-mobile.png)

## Kiểm chứng

Angular production build không có lỗi hoặc cảnh báo budget; không tăng ngưỡng budget. CSS bố cục workspace tách vào `workspace-light.scss`, vẫn nằm trong phạm vi component Angular.

Playwright chạy luồng thật từ tạo dự án, upload/cắt clip, render/tải/xem, các công cụ phiên bản trước đến hồ sơ/backup/khôi phục. Module `scripts/usability-browser.cjs` bổ sung kiểm tra nền trắng, thứ tự source trước settings, nút tạo video trong viewport, nhãn menu trên điện thoại, focus upload và điều hướng các bước ở 320/390/768/1440 px, không tràn ngang. Có chụp màn hình desktop/mobile và kiểm tra không có JavaScript page errors.

Backend vẫn là API và FFmpeg hiện có, không thêm dịch vụ hoặc dependency runtime. Đây là kiểm tra tự động và xem ảnh chụp; chưa phải nghiên cứu khả dụng với nhóm người dùng bên ngoài.
