# FlowVideo Studio v0.17.0 — bản chạy

Gói này có sẵn giao diện web và .NET runtime, không cần cài SDK, Node.js hoặc npm. Chọn đúng gói Windows x64 hoặc Linux x64. **FFmpeg/ffprobe không nằm trong ZIP và cần cài riêng.**

## Windows x64

1. Giải nén toàn bộ ZIP vào thư mục, ví dụ `D:\FlowVideo`. Không chạy trực tiếp từ cửa sổ ZIP.
2. Cài FFmpeg nếu chưa có: mở Terminal và chạy `winget install --id Gyan.FFmpeg --exact`. Mở lại Terminal sau khi cài để nhận PATH mới. Có thể tải FFmpeg từ https://www.gyan.dev/ffmpeg/builds/ rồi thêm thư mục `bin` vào PATH.
3. Bấm đúp **Start-FlowVideo.cmd**. Trình duyệt sẽ mở http://127.0.0.1:5080 khi ứng dụng sẵn sàng.
4. Giữ cửa sổ chạy mở. Nhấn Ctrl+C để dừng ứng dụng.

Ứng dụng chưa ký số. Nếu Windows yêu cầu xác minh nguồn tải, kiểm tra đúng repository và SHA-256 trong Release; không cần tắt bảo vệ hệ thống. Không yêu cầu quyền administrator để chạy ứng dụng.

## Linux x64

Gói dành cho Linux glibc x64, khuyến nghị Ubuntu 22.04 trở lên. Cần các thư viện hệ thống thông thường của .NET 10 (ICU/OpenSSL/libstdc++); không dùng gói này cho Alpine/musl hoặc ARM.

```bash
sudo apt update
sudo apt install ffmpeg fonts-dejavu-core
chmod +x start-flowvideo.sh Studio.Api
./start-flowvideo.sh
```

Mở http://127.0.0.1:5080 nếu trình duyệt chưa tự mở.

## Dữ liệu và cập nhật

- Windows: mặc định `%LOCALAPPDATA%\FlowVideoStudio`.
- Linux: mặc định `${XDG_DATA_HOME:-$HOME/.local/share}/FlowVideoStudio`.
- Dữ liệu nằm ngoài thư mục ứng dụng để thay bản build không xóa dự án. Vẫn nên backup dự án trước khi cập nhật.
- Nếu đã dùng bản trước có dữ liệu trong thư mục `data`, đặt `STUDIO_DATA` tới thư mục cũ trước khi chạy launcher, hoặc dùng Backup/Restore trong ứng dụng. Launcher không tự di chuyển/xóa dữ liệu cũ.
- Nếu cổng 5080 đang có ứng dụng khác, đặt `STUDIO_PORT` thành số khác (ví dụ 5081).
- Không mở hai instance cùng lúc trên một thư mục dữ liệu.

## AI tùy chọn

Cắt ghép, loop và xuất video chạy offline, không cần API key. Các tính năng AI cần API key và có thể tính phí. Không gửi key trong chat, không đưa key vào GitHub hoặc file chia sẻ.

Đặt biến môi trường trong cửa sổ chạy trước khi khởi động:

Windows (Command Prompt):
```bat
set OPENAI_API_KEY=YOUR_OPENAI_KEY
set GEMINI_API_KEY=YOUR_GEMINI_KEY
Start-FlowVideo.cmd
```

Linux:
```bash
export OPENAI_API_KEY='YOUR_OPENAI_KEY'
export GEMINI_API_KEY='YOUR_GEMINI_KEY'
./start-flowvideo.sh
```

Ứng dụng không tự đọc `.env`. Tạo video theo nhân vật: vào **Viết kịch bản → Một prompt → video với nhân vật của bạn**, tạo hồ sơ và chọn 1–3 ảnh/người, tối đa 2 nhân vật.

Nguồn, hướng dẫn đầy đủ và giới hạn: https://github.com/Trung27012003/flowvideo-studio
