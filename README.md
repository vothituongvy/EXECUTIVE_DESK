# Executive Desk

Nền tảng điều hành đa tổ chức: việc hôm nay, công việc, dự án Kanban, tài liệu, báo cáo, lịch họp, phê duyệt, ủy quyền tạm thời, cùng phần quản trị thành viên – vai trò – nhật ký.

| Thành phần | Công nghệ | Thư mục |
|---|---|---|
| Backend | C# – ASP.NET Core Web API (.NET 10), JWT, SignalR | `backend/` |
| Web | Next.js + TypeScript | `web/` |
| Mobile | React Native (Expo) + TypeScript, Android & iOS | `mobile/` |
| Database | MongoDB | `docker-compose.yml` |
| Realtime / cache | Redis (cache quyền + SignalR backplane), SignalR | `docker-compose.yml` |

Logic phân quyền và những điểm đã điều chỉnh so với thiết kế ban đầu: xem [`docs/PHAN_QUYEN.md`](docs/PHAN_QUYEN.md).

## Chạy nhanh (một lệnh)

```powershell
Set-Location D:\EXECUTIVE_DESK
.\run.ps1            # API + Web
.\run.ps1 -Mobile    # thêm app mobile (Expo)
```

Script tự bật MongoDB/Redis (service hoặc Docker), build API, mở API và web trong cửa sổ riêng rồi mở trình duyệt. Nếu PowerShell chặn script: `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

## Chạy demo trên Windows (từng bước)

Yêu cầu .NET 10 SDK, Node.js và MongoDB đang chạy. Docker Desktop chỉ cần nếu chưa có MongoDB cài trực tiếp.

Tài khoản demo Development: mọi tài khoản dùng mật khẩu `DemoDesk2026!`. Màn hình đăng nhập (web và mobile) hiện danh sách để chọn nhanh theo vai trò:

| Email | Vai trò | Thử gì |
|---|---|---|
| `demo@executivedesk.local` | Organization Owner | Quản trị thành viên, vai trò. Không thấy dữ liệu nghiệp vụ. |
| `minh.tran@example.test` | CEO | Việc đã giao, duyệt đề xuất, ủy quyền. |
| `mai.pham@example.test` | Executive Assistant (hỗ trợ CEO) | Tạo việc thay CEO, xem lịch CEO. |
| `bao.nguyen@example.test` | Secretary | Đặt lịch họp toàn tổ chức. |
| `hoa.ly@example.test` | Deputy Director | Đang được CEO ủy quyền duyệt thay. |
| `linh.vo@example.test` | Department Manager | Duyệt đề xuất trong phòng Kinh doanh. |
| `khanh.do@example.test` | Employee | Nhận việc, gửi đề xuất. |
| `thao.bui@example.test` | Department Admin + Specialist | Một người, hai vai trò. |
| `tuan.pham@example.test` | Organization Auditor | Chỉ đọc nhật ký. |
| `lan.partner@example.test` | Guest | Chỉ thấy cuộc họp được mời. |

Tài khoản và dữ liệu mẫu (việc, lịch họp, đề xuất, ủy quyền) được tạo tự động khi API chạy ở `Development`. Database tạo từ bản cũ sẽ được nâng cấp vai trò tự động khi khởi động. Không dùng các tài khoản này trong production.

### 1. Kiểm tra MongoDB

Máy phát triển này đã có Windows service `MongoDB` chạy trên cổng `27017`; kiểm tra bằng:

```powershell
Get-Service MongoDB
```

Nếu trạng thái là `Running`, chuyển sang bước 2. Nếu chưa cài MongoDB nhưng có Docker Desktop, từ thư mục gốc `D:\EXECUTIVE_DESK` chạy:

```powershell
docker compose up -d mongodb
```

MongoDB development lắng nghe trên máy local ở cổng `27017`, không bật xác thực; không dùng cấu hình này cho production.

### 2. Chạy API

Mở PowerShell thứ hai:

```powershell
Set-Location D:\EXECUTIVE_DESK
$env:ASPNETCORE_ENVIRONMENT = "Development"
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$jwtBytes = New-Object byte[] 48
$rng.GetBytes($jwtBytes)
$rng.Dispose()
$env:Jwt__SigningKey = [Convert]::ToBase64String($jwtBytes)
dotnet run --project backend\ExecutiveDesk.Api.csproj --urls http://localhost:5000
```

Khi API kết nối MongoDB thành công, dữ liệu demo được seed tự động. Kiểm tra API tại `http://localhost:5000/health`.

Trợ lý chat xử lý câu hỏi theo quy tắc nội bộ; hệ thống không gọi dịch vụ AI bên ngoài.

### 3. Chạy web

Mở PowerShell thứ ba:

```powershell
Set-Location D:\EXECUTIVE_DESK\web
$env:NEXT_PUBLIC_API_URL = "http://localhost:5000"
npm run dev
```

Mở `http://localhost:3000`, sau đó đăng nhập bằng tài khoản demo ở trên.

Để dừng API và web, nhấn `Ctrl+C` trong từng cửa sổ PowerShell. Dữ liệu demo vẫn nằm trong MongoDB để dùng ở lần chạy sau.

### Tích hợp Google Meet cho họp trực tuyến

Khi đặt lịch và chọn **Họp trực tuyến bằng Google Meet**, ứng dụng tạo sự kiện Google Calendar, sinh link Meet và gửi lời mời lịch cho người tham dự. Người đặt lịch cần kết nối tài khoản Google lần đầu.

1. Trong Google Cloud Console, bật **Google Calendar API**, cấu hình OAuth consent screen và tạo OAuth Client ID loại **Web application**.
2. Thêm URI chuyển hướng chính xác của API vào OAuth client. Khi chạy local: `http://localhost:5000/api/integrations/google-calendar/callback`. Production phải dùng HTTPS và domain API thật.
3. Đặt các biến sau trong môi trường của API trước khi khởi động:

```powershell
$env:Google__ClientId = "OAUTH_CLIENT_ID"
$env:Google__ClientSecret = "OAUTH_CLIENT_SECRET"
$env:Google__RedirectUri = "http://localhost:5000/api/integrations/google-calendar/callback"
$env:App__WebUrl = "http://localhost:3000"
```

Tạo khóa mã hóa riêng một lần và lưu bền vững trong secret store của môi trường triển khai; không tạo khóa mới khi khởi động lại và không commit khóa vào Git:

```powershell
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 32
$rng.GetBytes($bytes)
$rng.Dispose()
$key = [Convert]::ToBase64String($bytes)
[Environment]::SetEnvironmentVariable("Google__TokenEncryptionKey", $key, "User")
$env:Google__TokenEncryptionKey = $key
```

Khóa này cần được giữ ổn định để giải mã refresh token đã lưu trong MongoDB. Nếu bị mất hoặc thay đổi, người dùng cần kết nối lại Google. Sau khi cấu hình, khởi động lại API, mở **Lịch họp**, bật lựa chọn Google Meet và kết nối tài khoản khi được nhắc.

Với OAuth consent screen ở chế độ **Testing**, thêm các tài khoản cần dùng vào danh sách test users; refresh token của ứng dụng bên ngoài có thể hết hạn sau 7 ngày ở chế độ này. Khi triển khai cho người dùng thật, chuyển ứng dụng sang production và hoàn tất các yêu cầu xác minh OAuth của Google nếu được yêu cầu.

### 4. Chạy mobile (tùy chọn)

Mở PowerShell thứ tư:

```powershell
Set-Location D:\EXECUTIVE_DESK\mobile
$env:EXPO_PUBLIC_API_URL = "http://10.0.2.2:5000"
npm start
```

`10.0.2.2` dành cho Android Emulator. Với thiết bị thật, đặt URL thành địa chỉ LAN của máy phát triển và chạy API bằng `--urls http://0.0.0.0:5000`; chỉ mở cổng này trong mạng tin cậy. iOS Simulator thường dùng `http://localhost:5000`.

Redis là tùy chọn. Khi đặt `Redis__ConnectionString`, API dùng Redis để cache quyền (dùng chung giữa nhiều instance) và làm backplane cho SignalR; nếu không, dùng bộ nhớ trong tiến trình. Để chạy Redis cục bộ:

```powershell
docker compose up -d redis
$env:Redis__ConnectionString = "localhost:6379"
```

## Không dùng tài khoản demo

Tắt demo seeding bằng `$env:Demo__Enabled = "false"` trước khi chạy API. Nếu cần tạo chủ sở hữu qua `POST /api/auth/bootstrap`, dùng MongoDB database mới chưa có tài khoản, đồng thời đặt `$env:Bootstrap__Token` thành một token ngẫu nhiên. Bootstrap chỉ hoạt động khi database chưa có user nào.

## Quản trị toàn hệ thống

Quản trị viên nền tảng dùng luôn màn hình đăng nhập chung tại `http://localhost:3000`: nhập email và mật khẩu, hệ thống tự chuyển đến khu vực quản trị phù hợp. Đây không phải vai trò Owner/Admin trong một tổ chức. Khu vực quản trị có menu dọc, trang Tổng quan với thống kê tổ chức/thành viên theo trạng thái, danh sách tổ chức, quản lý tài khoản quản trị, nhật ký và mục Tài khoản để đổi mật khẩu. Tài khoản nền tảng không được cấp quyền xem công việc, tài liệu, cuộc họp hay dữ liệu nghiệp vụ của tenant. Khi tổ chức bị tạm ngưng, các phiên đang đăng nhập của thành viên cũng bị từ chối ở API.

### Khởi tạo quản trị viên nền tảng đầu tiên

Việc này độc lập với bootstrap tổ chức và có thể thực hiện trên database đã có thành viên. Đặt một bootstrap token ngẫu nhiên trong môi trường API **trước khi khởi động**:

```powershell
$env:PlatformAdmin__BootstrapToken = "MOT_CHUOI_NGAU_NHIEN_DAI_VA_KHO_DOAN"
```

Trong PowerShell khác, gọi endpoint bootstrap một lần (dùng đúng cùng token), thay email, họ tên và mật khẩu bằng giá trị của bạn:

```powershell
$env:PlatformAdmin__BootstrapToken = "MOT_CHUOI_NGAU_NHIEN_DAI_VA_KHO_DOAN"
$body = @{
  bootstrapToken = $env:PlatformAdmin__BootstrapToken
  email = "admin@example.com"
  displayName = "Platform Administrator"
  password = "MAT_KHAU_RIENG_IT_NHAT_12_KY_TU"
} | ConvertTo-Json
Invoke-RestMethod -Uri "http://localhost:5000/api/platform/auth/bootstrap" `
  -Method Post -ContentType "application/json" -Body $body
```

Bootstrap trả về phiên đăng nhập; sau khi tài khoản đầu tiên được tạo, endpoint không thể dùng lại. Gỡ `PlatformAdmin__BootstrapToken` khỏi môi trường và khởi động lại API. Sau đó đăng nhập tại `/platform-admin`; tạo các quản trị viên bổ sung từ tab **Quản trị viên**. Mỗi tài khoản có phiên token riêng, tách khỏi phiên tổ chức.

## API chính

Mọi endpoint dưới `/api/organizations/{organizationId}` yêu cầu JWT của đúng tổ chức đó và kiểm tra quyền + phạm vi ở backend.

- Xác thực: `POST /api/auth/login` (không cần mã tổ chức), `POST /api/auth/change-password`, `POST /api/auth/switch-organization`, `POST /api/auth/invitations/accept`, `POST /api/auth/bootstrap`, `GET /api/me`, `GET /api/organizations`, `GET /api/demo/accounts` (chỉ Development).
- Làm việc: `GET /home`; `GET|POST /tasks`, `PATCH|DELETE /tasks/{id}`; `GET|POST /meetings`, `PATCH /meetings/{id}`, `POST /meetings/{id}/respond|cancel`; `GET|POST /approvals`, `POST /approvals/{id}/decision|resubmit|withdraw`; `GET /directory`.
- Dự án & tài liệu: `GET|POST /projects`, `PATCH /projects/{id}`; checklist công việc tại `/tasks/{id}/checklist`; `GET|POST /documents`, `GET /documents/{id}/download`, `DELETE /documents/{id}`.
- Báo cáo: `GET /reports` nhận bộ lọc `from`, `to`, `department`. Web xuất CSV có thể mở bằng Excel và dùng chức năng in của trình duyệt để lưu PDF. Tệp tài liệu lưu trong MongoDB, tối đa 8 MB mỗi tệp.
- Trợ lý nội bộ: `POST /assistant/chat` (cần quyền `ai.view`) trả lời câu hỏi hướng dẫn và một số truy vấn theo quy tắc nội bộ.
- Thông báo: `GET /notifications`, `POST /notifications/read`; dữ liệu được lưu riêng theo người dùng/tổ chức và tự hết hạn sau 90 ngày.
- Ủy quyền: `GET|POST /delegations`, `GET /delegations/options`, `DELETE /delegations/{id}` (thu hồi).
- Quản trị: `GET /overview`; `GET /members`, `PATCH /members/{userId}`, `PUT /members/{userId}/roles`; `GET|POST /invitations`, `DELETE /invitations/{id}`; `GET|POST /roles`, `PUT|DELETE /roles/{id}`, `GET /permission-catalog`; `GET /audit-logs`.
- Quản trị nền tảng: `POST /api/platform/auth/bootstrap` (khởi tạo một lần bằng `PlatformAdmin__BootstrapToken`), `POST /api/platform/auth/login`; các endpoint yêu cầu platform token gồm `GET /api/platform/me`, `GET /api/platform/organizations`, `PATCH /api/platform/organizations/{id}/status`, `GET|POST /api/platform/administrators`, `PATCH /api/platform/administrators/{id}/status`, `GET /api/platform/audit`.
- SignalR hub `/hubs/organization`: chỉ gửi tới đúng người liên quan – `task.assigned`, `task.updated`, `meeting.invited`, `meeting.updated`, `meeting.cancelled`, `approval.requested`, `approval.decided`, `delegation.created`, `permissions.changed`.

Quyền dạng `[!]module.action[:scope]`; scope gồm `own`, `assigned`, `department`, `organization`.

## Kiểm tra

```powershell
dotnet test backend.Tests\ExecutiveDesk.Api.Tests.csproj
Set-Location web; npm run lint; npm run build
Set-Location ..\mobile; npx tsc --noEmit
```

Đường dẫn lời mời dùng `App__WebUrl` (mặc định `http://localhost:3000`). Thời hạn token: `Jwt__LifetimeHours` (mặc định 8).

Thư mục `backend.Tests` được giữ local và thêm vào `.gitignore` theo yêu cầu, nên không được đưa vào commit/push. Có thể chạy test tại máy bằng lệnh trên.

## Production

Tài khoản demo chỉ được seed khi `ASPNETCORE_ENVIRONMENT=Development`; ứng dụng dừng khởi động nếu bật `Demo__Enabled` ở môi trường khác. Web lưu phiên trong `sessionStorage` (mất khi đóng tab), mobile giữ trong bộ nhớ; production nên chuyển sang cookie HttpOnly + refresh token (web) và `expo-secure-store` (mobile). Production phải cấu hình JWT secret, MongoDB có xác thực/TLS, CORS origin, backup và giới hạn mạng qua secret store. Không dùng MongoDB cấu hình trong `docker-compose.yml` làm dịch vụ production.
