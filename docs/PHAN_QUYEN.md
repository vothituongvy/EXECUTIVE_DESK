# Executive Desk – Logic phân quyền (bản đã điều chỉnh)

Tài liệu này ghi lại những điểm đã sửa so với bản thiết kế ban đầu và cách hệ thống thực sự kiểm tra quyền.

## 1. Những điểm đã sửa và lý do

| Vấn đề trong thiết kế / bản MVP cũ | Đã sửa thành |
|---|---|
| Org Admin có `tasks.view:organization`, `documents.view:organization`… → quản trị viên đọc được việc, tài liệu của CEO. Trái với nguyên tắc "quản trị ≠ đọc dữ liệu nghiệp vụ". | Owner / Org Admin / Org Auditor chỉ có quyền **cấu hình** (thành viên, vai trò, nhật ký, ủy quyền). Muốn xem nghiệp vụ phải được gán thêm vai trò nghiệp vụ. |
| Owner dùng quyền `*` → vô tình có mọi quyền nghiệp vụ, kể cả duyệt đề xuất. | Owner có danh sách quyền quản trị cụ thể; được nhận diện bằng `Key = "owner"`, không bằng tên role. |
| Kiểm tra quyền theo **tên** role ("Organization Owner"). Đổi tên là hỏng. | Role mặc định có `Key` ổn định; code chỉ dùng `Key`. |
| "Manager" (nghiệp vụ) trùng "Department Manager"; "Specialist" và "Employee" gần như giống nhau. | Gộp "Manager" vào "Department Manager" (13 role mặc định). Specialist khác Employee ở chỗ được tạo tài liệu, tự tạo họp. |
| CEO không có quyền tạo ủy quyền – trong khi "CEO đi công tác ủy quyền cho Phó GĐ" là tình huống chính. | **Mọi thành viên** đều ủy quyền được, nhưng chỉ những quyền nghiệp vụ mình đang có theo vai trò. Không ủy quyền quyền quản trị, không ủy quyền lại. |
| Ủy quyền không thu hồi được; người cấp mất quyền thì người nhận vẫn giữ. | Có thu hồi (người cấp hoặc quản trị viên). Quyền ủy quyền luôn bị **giới hạn bởi quyền hiện tại** của người cấp. |
| Kiểm tra "không vượt quyền" so sánh chuỗi: có `tasks.view` (toàn tổ chức) vẫn bị coi là không có `tasks.view:department`. | So sánh theo **phạm vi**: own < assigned < department < organization. |
| Một người nhiều role: tài liệu nói "không cộng vô điều kiện" nhưng chưa có cơ chế. | Cộng dồn lấy phạm vi rộng nhất; quyền cấm `!module.action` luôn thắng. |
| Role ≠ Chức vụ (Position) chưa tách. | `Position` là chức danh hiển thị trên membership, không mang quyền. |
| Trợ lý điều hành có `tasks.view:organization` (xem mọi việc của mọi người). | Trợ lý/thư ký được gắn "hỗ trợ lãnh đạo X". Phạm vi `assigned` = việc/lịch của chính mình **và của lãnh đạo mình hỗ trợ**. Trợ lý được giao việc toàn tổ chức (để chuyển chỉ đạo thành nhiệm vụ) nhưng chỉ xem việc liên quan. |
| Người mới không có role → đăng nhập vào màn hình trống. | Mọi thành viên nội bộ có **quyền nền tảng**: xem/cập nhật việc được giao, tự tạo việc cho mình, xem lịch họp được mời, gửi đề xuất. Khách thì không. |
| Đăng nhập bắt nhập "Mã tổ chức" (ObjectId). | Đăng nhập vào tổ chức dùng gần nhất; chuyển tổ chức bằng menu, backend cấp token mới. |
| Phê duyệt: ai có `approvals.approve` là duyệt được mọi thứ trong phạm vi. | Mỗi đề xuất có **người duyệt được chỉ định**. Chỉ người đó, hoặc người được họ ủy quyền, mới duyệt được; vẫn phải nằm trong phạm vi quyền. Không tự duyệt đề xuất của mình. Duyệt thay được ghi rõ. |

## 2. Cú pháp quyền

```
[!]module.action[:scope]
```

- `scope`: `own` (do tôi tạo / của tôi), `assigned` (tôi hoặc lãnh đạo tôi hỗ trợ có liên quan), `department`, `organization` (mặc định khi bỏ trống).
- `!` = cấm, thắng mọi quyền cho phép từ vai trò khác.
- Phân hệ quản trị: `members, departments, roles, audit, delegations, settings`.
- Phân hệ nghiệp vụ: `dashboard, tasks, calendar, meetings, documents, approvals, decisions, reports, partners, trips, communications, handover, notifications, ai`.
- Không tổ chức nào tạo được quyền cấp nền tảng hay `*`.

## 3. Quyền hiệu lực của một người

```
quyền role (tất cả role của membership)
 + quyền nền tảng (nếu là thành viên nội bộ)
 + quyền ủy quyền đang hiệu lực (∩ quyền role hiện tại của người cấp)
 → gộp theo phạm vi rộng nhất, áp dụng cấm
```

Kết quả được cache 60 giây (Redis nếu có, bộ nhớ nếu không) và bị vô hiệu ngay khi đổi role, membership hoặc ủy quyền.

## 4. Bảng vai trò mặc định

| Nhóm | Vai trò | Tóm tắt quyền |
|---|---|---|
| Quản trị tổ chức | Organization Owner | Toàn quyền cấu hình, gán/gỡ Owner. Không xem nghiệp vụ. |
| | Organization Admin | Thành viên, phòng ban, vai trò, nhật ký, ủy quyền. Không xem nghiệp vụ. |
| | Organization Auditor | Chỉ đọc nhật ký, vai trò, ủy quyền. |
| Phòng ban | Department Admin | Mời, cập nhật thành viên **trong phòng mình**. |
| | Department Manager | Giao việc, họp, duyệt đề xuất, báo cáo – phạm vi phòng ban. |
| | Team Leader | Giao việc, họp – phạm vi phòng ban. |
| Nghiệp vụ | CEO / Director | Xem, giao việc, duyệt toàn tổ chức; quyết định; báo cáo. |
| | Deputy Director | Như CEO nhưng phạm vi phòng ban phụ trách; xem lịch họp toàn tổ chức. |
| | Executive Assistant | Lịch, việc, họp của lãnh đạo mình hỗ trợ; giao việc toàn tổ chức thay lãnh đạo. |
| | Secretary | Đặt/sửa lịch họp toàn tổ chức, biên bản, văn bản. |
| | Specialist | Quyền nền tảng + tạo tài liệu, tự tạo họp. |
| | Employee | Quyền nền tảng. |
| | Guest | Chỉ cuộc họp, tài liệu được mời. |

## 5. Quy tắc nghiệp vụ chính

**Công việc**
- Ai cũng tạo được việc cho chính mình. Giao cho người khác cần `tasks.assign` với phạm vi bao người nhận.
- Trợ lý có thể tạo việc "giao thay" lãnh đạo mình hỗ trợ → việc hiện trong mục "Tôi đã giao" của lãnh đạo.
- Người thực hiện đổi được trạng thái; chỉ người giao hoặc quản lý (≥ phòng ban) sửa được nội dung, hạn, ưu tiên.

**Lịch họp**
- Tạo họp cần `meetings.create`. Trợ lý/thư ký đặt lịch thay lãnh đạo. Có cảnh báo trùng lịch (không chặn).
- Người được mời phản hồi tham dự/không. Người tổ chức ghi biên bản, hủy họp.

**Phê duyệt**
- Người duyệt phải có thẩm quyền với phòng ban của người đề xuất (kiểm tra lúc gửi và lúc duyệt).
- Từ chối / yêu cầu bổ sung bắt buộc ghi lý do. Người đề xuất có thể sửa rồi gửi lại, hoặc rút.
- Cập nhật có điều kiện để hai người không duyệt trùng.

**Ủy quyền**
- Tối đa 30 ngày, bắt đầu trong vòng 60 ngày. Chỉ quyền nghiệp vụ. Mọi thao tác theo ủy quyền đều ghi nhật ký.

## 6. Chưa làm trong bản này

- Vai trò cấp nền tảng (Super Admin, System Admin, Support, System Auditor) và quy trình "cấp quyền hỗ trợ có thời hạn" để nhân viên hệ thống truy cập dữ liệu tổ chức.
- Phân hệ Văn bản, Quyết định, Đối tác, Công tác, Báo cáo, AI: đã có quyền trong danh mục, chưa có màn hình/API.
- Gửi email lời mời (hiện trả đường dẫn để người mời tự gửi), refresh token, đăng nhập 2 lớp.
