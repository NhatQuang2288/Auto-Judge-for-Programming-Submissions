# NQJudge – Hệ thống chấm bài lập trình thi đấu cho macOS

NQJudge là ứng dụng desktop (C# 14, .NET 10, giao diện **Avalonia**) chấm tự động bài thi lập trình trên **macOS**:
nạp bộ test (tương thích **Themis**), nạp bài làm của nhiều thí sinh, tự biên dịch, chạy từng test với giới hạn
thời gian/bộ nhớ trong **sandbox của macOS**, so sánh output và lập bảng điểm.

> Ứng dụng vẫn chạy được trên Windows (dùng Windows Job Object) vì Avalonia và phần lõi là đa nền tảng,
> nhưng macOS là nền tảng chính.

---

## 1. Chạy nhanh

### Dùng bản đóng gói `.app`

```bash
./build-macos-app.sh
```

```bash
open dist/NQJudge.app
```

Script build ra `dist/NQJudge.app`, tự chứa .NET runtime (không cần cài .NET), có sẵn helper `nqrun` và đã ký ad-hoc
để chạy trên máy build. Có thể kéo app vào thư mục **Applications**. Build cho Mac Intel: `./build-macos-app.sh osx-x64`.

Nếu chép app sang **máy khác**, macOS có thể báo “không xác minh được nhà phát triển” (app chưa được Apple công chứng).
Bấm chuột phải vào app → **Open**, hoặc chạy:

```bash
xattr -dr com.apple.quarantine /Applications/NQJudge.app
```

### Chạy từ mã nguồn

Cần [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (nếu cài vào `~/.dotnet` thì thêm vào PATH:
`export PATH="$HOME/.dotnet:$PATH"`).

```bash
dotnet run --project src/AutoJudge.Desktop
```

```bash
dotnet test
```

## 2. Cài compiler trên macOS

Bắt buộc có **Xcode Command Line Tools** (có `clang`/`g++`, và `cc` để biên dịch helper `nqrun`):

```bash
xcode-select --install
```

Các ngôn ngữ khác cài bằng [Homebrew](https://brew.sh):

| Ngôn ngữ | Lệnh cài | Ghi chú |
|---|---|---|
| C / C++ | `brew install gcc` *(khuyến nghị)* | App tự dò GCC thật của Homebrew (`g++-15`, `g++-14`...). Nếu không có thì dùng Apple clang (`g++` của Xcode) kèm file `bits/stdc++.h` do app cung cấp, nên `#include <bits/stdc++.h>` vẫn biên dịch được. |
| Pascal | `brew install fpc` | Free Pascal. |
| Python | có sẵn `python3` của Xcode CLT, hoặc `brew install python` | Lệnh mặc định: `python3`. |
| Java | `brew install openjdk` rồi làm theo hướng dẫn `brew info openjdk` để thêm vào PATH | Lớp chứa `main` phải trùng tên file (`SUM.java` → `public class SUM`). |

Sau khi cài, mở tab **Cài đặt** → **Kiểm tra tất cả** để xác nhận. Cài GCC sau khi đã mở app thì bấm
**Khôi phục mặc định** để app dò lại. App mở từ Finder vẫn tìm thấy compiler của Homebrew/conda
vì lúc khởi động app đọc PATH từ shell đăng nhập của bạn.

Placeholder trong lệnh biên dịch/chạy: `{src}` file nguồn, `{exe}` file chạy, `{dir}` thư mục build, `{name}` tên file
không đuôi, `{compiler}` đường dẫn compiler, `{mem}` giới hạn bộ nhớ (MB), `{include}` thư mục chứa `bits/stdc++.h`.
Mặc định C/C++ được link với stack luồng chính 256 MB (`-Wl,-stack_size,0x10000000`), nên đệ quy sâu chạy được.

## 3. Cấu trúc solution

```
NQJudge.slnx
├── src/AutoJudge.Core          Lõi (không phụ thuộc giao diện)
│   ├── Models/                 Problem, TestCase, Submission, kết quả, Contest, JudgeSettings
│   ├── IO/                     Đọc test (Themis, phẳng, zip, Settings.cfg), quét bài làm
│   ├── Execution/              ProcessRunner: MacProcessRunner (nqrun + sandbox), Job Object (Windows), dự phòng
│   ├── Native/                 nqrun.c (helper giới hạn tài nguyên cho macOS), include/bits/stdc++.h
│   ├── Compilation/            ICompiler: C++, C, Pascal, Python, Java
│   ├── Checking/               IChecker: byte, theo dòng, token, số thực, checker tùy chỉnh
│   ├── Grading/                GradingService (điều phối chấm), Scoreboard (xếp hạng)
│   ├── Persistence/            ContestRepository (kỳ thi .json), SettingsRepository
│   └── Export/                 Xuất Excel (ClosedXML) và CSV
├── src/AutoJudge.Desktop       Giao diện Avalonia (NQJudge)
├── tests/AutoJudge.Tests       Unit test xUnit cho Core
├── tests/AutoJudge.Desktop.Tests  Test giao diện headless (chụp ảnh màn hình vào bin/.../screenshots)
├── Samples/                    Bài mẫu SUM: 5 test + bài làm cố ý cho từng verdict + KyThiMau.json
└── build-macos-app.sh          Đóng gói NQJudge.app
```

## 4. Dữ liệu đầu vào

### Bộ test (tương thích Themis)

```
Tasks/
  SUM/
    Settings.cfg        (tùy chọn – file cấu hình của Themis, app tự đọc)
    Test01/ SUM.INP, SUM.OUT
    Test02/ SUM.INP, SUM.OUT
```

- Không phân biệt hoa thường; chấp nhận `.inp/.out`, `.in/.out`, `.in/.ans`, `.ok`, `input01.txt/output01.txt`.
- **Nạp test dạng phẳng**: chọn nhiều file `1.in, 1.out, 2.in, 2.out...` hoặc một file `.zip`. App ghép cặp theo tên
  rồi tạo `Tasks/<MÃ BÀI>/TestNN/<MÃ BÀI>.INP/.OUT`; file không ghép được sẽ được liệt kê trong nhật ký.
- `Settings.cfg` của Themis (XML nén zlib) được đọc: kiểu nhập/xuất, tên file, time limit, memory limit, điểm từng test
  (`Mark=-1` = dùng điểm mặc định của bài) và evaluator (vd `C1LinesWordsIgnoreCase` → so sánh token không phân biệt hoa thường).

### Bài làm

```
Submissions/
  ThiSinh01/ SUM.cpp, BAI2.py
  ThiSinh02/ SUM.pas
```

- Tên file (không đuôi) = mã bài; phần mở rộng xác định ngôn ngữ (`.cpp .cc .cxx .c .pas .pp .py .java`).
- Hỗ trợ thêm kiểu Themis phẳng: `ThiSinh01[SUM].cpp`.
- Có thể kéo-thả thư mục gốc, thư mục của một thí sinh hoặc file lẻ vào cửa sổ. File lẻ có tên không trùng mã bài nào
  thì app hỏi chấm như bài nào (nếu kỳ thi chỉ có một bài thì tự gán).

## 5. Sử dụng

1. **Đề bài** → *Nạp thư mục đề (Tasks)...* (hoặc *Thêm bài* rồi *Nạp bộ test ▾*). Double-click một bài để sửa
   giới hạn thời gian/bộ nhớ, stdin/stdout hay đọc/ghi file, chế độ so sánh, cách chia điểm, điểm/giới hạn riêng từng test.
2. **Bài làm** → *Thêm thư mục bài làm...* hoặc kéo-thả. *Chấm tất cả* (⌘R) / *Chấm mục đã chọn* (⌘⇧R; các mục được tick,
   hoặc mục đang chọn) / *Hủy* (⌘.). Thanh trạng thái hiện “Đang chấm ThiSinh03 / SUM / Test07”; nhật ký chấm cập nhật liên tục.
3. **Kết quả** → bảng điểm thí sinh × bài, tổng điểm, xếp hạng (đồng điểm đồng hạng), tô màu theo verdict:
   AC xanh lá, WA đỏ, TLE cam, MLE tím, RE nâu, CE xám (PC vàng, OLE hồng, IE xám đậm).
   Double-click một ô → chi tiết từng test và so sánh output với đáp án (tô sáng dòng khác, cuộn tới dòng khác đầu tiên).
4. Menu **Tệp** (trên thanh menu macOS): *Lưu / Mở kỳ thi* (.json, đường dẫn lưu tương đối), *Xuất Excel* (⌘E), *Xuất CSV*.
5. **Cài đặt** → compiler, lệnh biên dịch/chạy, số luồng chấm (mặc định = số nhân CPU / 2), *chấm tuần tự để đo thời gian
   chính xác*, sandbox, giới hạn output, hệ số wall-clock, giữ thư mục tạm.

Thử nhanh: *Tệp → Mở kỳ thi...* → `Samples/KyThiMau.json` → tab Bài làm → *Chấm tất cả*.

## 6. Chế độ so sánh (checker)

| Chế độ | Mô tả |
|---|---|
| Chính xác từng byte | So sánh nguyên văn file. |
| Bỏ khoảng trắng cuối dòng (mặc định) | So từng dòng, bỏ khoảng trắng cuối dòng và dòng trống cuối file. |
| Theo token | Tách theo khoảng trắng bất kỳ. Tùy chọn không phân biệt hoa thường. |
| Số thực | Như token; token là số thì đúng nếu sai số tuyệt đối **hoặc** tương đối ≤ epsilon. |
| Checker tùy chỉnh | Chạy `checker <input> <output thí sinh> <đáp án>`. Dòng đầu stdout là số trong [0, 1] → tỉ lệ điểm; ngược lại exit code 0 = đúng. |

File test đọc dạng UTF-8 (có/không BOM), chuẩn hóa CRLF/LF trước khi so sánh (trừ chế độ byte).

## 7. Cách chạy bài trên macOS (thay cho Windows Job Object)

macOS không có Job Object, nên NQJudge dùng helper C nhỏ **`nqrun`** (`src/AutoJudge.Core/Native/nqrun.c`). Bản `.app`
có sẵn helper này; khi chạy từ mã nguồn, app tự biên dịch nó bằng `cc` vào `~/Library/Application Support/NQJudge/native`.

1. Tạo thư mục tạm riêng cho mỗi bài làm; mỗi test chạy trong thư mục con riêng. Không bao giờ chạy trong thư mục bài làm gốc.
2. Biên dịch với timeout (mặc định 10 s). Lỗi → **CE**. Không tìm thấy compiler → **IE** (lỗi hệ thống, không phải lỗi thí sinh).
3. **Chạy làm nóng**: macOS kiểm tra bảo mật (Gatekeeper/XProtect) mỗi file chạy mới ở lần chạy đầu, có thể mất vài giây khi
   máy bận. Vì vậy app chạy thử file vừa biên dịch một lần (stdin rỗng, CPU tối đa 50 ms) trước khi chấm, để test đầu không bị TLE oan.
4. Mỗi test, `nqrun`:
   - `fork` → tiến trình con tự tạo nhóm tiến trình riêng, đặt `setrlimit`: `RLIMIT_CPU` (chốt chặn kernel), `RLIMIT_FSIZE`
     (giới hạn output, mặc định 64 MB → **OLE**), `RLIMIT_NPROC = 1` (chặn `fork`/`system()`), stack tối đa, không tạo core dump;
     rồi `exec`. Nếu bật sandbox thì exec qua `/usr/bin/sandbox-exec`.
   - Tiến trình cha lấy mẫu mỗi 5 ms bằng `proc_pid_rusage`: thời gian CPU (user + system) và bộ nhớ (`phys_footprint`).
     Vượt CPU limit, wall-clock (mặc định 2,5 × TL, tối thiểu +1 s) hoặc bộ nhớ → `SIGKILL` cả nhóm tiến trình.
   - Khi kết thúc, `wait4` cho thời gian CPU chính xác đến µs và `ru_maxrss`.
   - App hủy chấm hoặc bị tắt đột ngột → helper tự kill tiến trình bài làm.
5. Thứ tự xác định verdict: **TLE → MLE → OLE → RE** (exit code ≠ 0 / chết vì tín hiệu, ghi rõ, vd `SIGSEGV – truy cập bộ nhớ không hợp lệ`)
   **→ so sánh output: AC / WA / PC**.
6. Dọn thư mục tạm (tùy chọn giữ lại để debug). Chấm song song nhiều thí sinh; khi cần đo thời gian chính xác thì bật chấm tuần tự.

## 8. Bảo mật

Mọi bài nộp được coi là không đáng tin. Khi bật **sandbox** (mặc định), bài làm chạy dưới `sandbox-exec` với profile:
- **chặn toàn bộ mạng**;
- **chỉ được ghi file trong thư mục test** của chính nó (không ghi được `/tmp`, thư mục nhà...);
- **không đọc được** thư mục test/đáp án của bài, thư mục bài làm của các thí sinh, output của test khác;
- **không tạo được tiến trình con** (thêm vào `RLIMIT_NPROC`).

Hạn chế cần biết:
- `sandbox-exec` là công cụ Apple đánh dấu “deprecated”, nhưng vẫn có và hoạt động trên macOS hiện tại (đã kiểm tra trên macOS 26).
  Nếu sau này Apple gỡ bỏ, hãy tắt tùy chọn sandbox: giới hạn tài nguyên vẫn hoạt động nhưng bài làm sẽ đọc/ghi được file như tài khoản đang chạy app.
- Giới hạn bộ nhớ được kiểm tra bằng lấy mẫu mỗi 5 ms, nên chương trình cấp phát cực nhanh có thể vượt giới hạn một chút trước khi bị kill (vẫn bị tính MLE).
- Với kỳ thi quan trọng nên chạy app bằng **một tài khoản macOS riêng** không chứa dữ liệu cá nhân.

Mọi lỗi được ghi vào `~/Library/Application Support/NQJudge/logs/yyyy-MM-dd.log` (menu *Trợ giúp → Mở thư mục log*);
một bài lỗi không làm dừng việc chấm các bài khác.

## 9. Kiểm thử

- `tests/AutoJudge.Tests`: checker a–d và checker tùy chỉnh; ghép cặp test, cấu trúc Themis, `Settings.cfg`; phân loại kết quả
  của ProcessRunner trên các bài mẫu (AC, WA, TLE, MLE, RE, CE, output limit, wall-clock, hủy); chấm trọn quy trình
  `Samples/Solutions` (AC.cpp, WA.cpp, TLE.cpp, MLE.cpp, RE.cpp, CE.cpp, AC.py, AC.pas); kiểm tra sandbox (chặn fork, ghi `/tmp`,
  đọc đáp án, mạng), `bits/stdc++.h`, đệ quy sâu, độ chính xác đo CPU; lưu/mở kỳ thi, xuất CSV/Excel.
- `tests/AutoJudge.Desktop.Tests`: mở cửa sổ thật ở chế độ headless, nạp `Samples/KyThiMau.json`, chấm và kiểm tra verdict,
  mở cửa sổ chi tiết / sửa bài, lưu ảnh chụp từng màn hình vào `tests/AutoJudge.Desktop.Tests/bin/Debug/net10.0/screenshots/`.

Test cần compiler (`g++`, `python3`, `fpc`) sẽ tự **bỏ qua** nếu máy không có compiler đó.

## 10. Giả định và quyết định thiết kế

- Đặc tả gốc dùng Windows Forms + Job Object; theo yêu cầu chuyển sang macOS, giao diện được viết lại bằng **Avalonia 11.3**
  (miễn phí, native trên macOS, có thanh menu hệ thống), còn Job Object được thay bằng `nqrun` + `sandbox-exec`.
  Phần Job Object vẫn được giữ trong Core cho Windows.
- Thời gian hiển thị là **thời gian CPU** (user + system); thời gian thực xem trong cửa sổ chi tiết.
- Bộ nhớ là **bộ nhớ đỉnh** (lớn nhất giữa `phys_footprint` lấy mẫu và `ru_maxrss`).
- Verdict của bài = AC nếu mọi test AC, ngược lại là verdict của test sai đầu tiên; điểm = tổng điểm các test.
- Chia đều: mỗi test = tổng điểm / số test (mặc định tổng 10). Điểm riêng: tổng điểm bài = tổng điểm các test.
- Bài mới hoặc thư mục đề không có `Settings.cfg` mặc định dùng **stdin/stdout**, TL 1000 ms, ML 256 MB, so sánh bỏ khoảng trắng cuối dòng.
- Thêm verdict **OLE** (output quá lớn) và **IE** (lỗi hệ thống) để không đổ lỗi cho thí sinh.
- Python: “biên dịch” = `python3 -m py_compile` để báo CE khi sai cú pháp.
- Java: không giới hạn số tiến trình, cộng thêm 256 MB bộ nhớ cho JVM, `-Xmx` = giới hạn bộ nhớ, `-XX:-UsePerfData`
  (để JVM không ghi file vào `/tmp` mà sandbox cấm); `OutOfMemoryError` tính là MLE.
- Cài đặt chung lưu ở `~/Library/Application Support/NQJudge/settings.json`; kỳ thi lưu trong file `.json` do người dùng chọn.
