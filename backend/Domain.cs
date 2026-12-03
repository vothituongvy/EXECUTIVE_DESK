using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExecutiveDesk.Api;

// ───────────── Tài khoản & tổ chức ─────────────

public sealed class DeskUser
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string? LastOrganizationId { get; set; }
    /// <summary>Ảnh đại diện dạng data URL (JPEG/PNG/WebP đã thu nhỏ ở trình duyệt, ≤ ~150 KB).</summary>
    public string? AvatarUrl { get; set; }
    /// <summary>Tăng khi đổi/đặt lại mật khẩu hoặc đổi 2 lớp: mọi token cũ hết hiệu lực.</summary>
    public int TokenVersion { get; set; }
    /// <summary>Mật khẩu tạm do quản trị viên đặt: bắt đổi ở lần đăng nhập kế tiếp.</summary>
    public bool MustChangePassword { get; set; }
    public bool TotpEnabled { get; set; }
    public string? TotpSecret { get; set; }
    public string? TotpPendingSecret { get; set; }
    public long TotpLastStep { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskOrganization
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Status { get; set; } = "active";
    public DateTime? CreatedAt { get; set; }
}

public sealed class PlatformAdmin
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Status { get; set; } = "active";
    public bool IsBootstrapAdmin { get; set; }
    /// <summary>Tăng khi đổi/đặt lại mật khẩu hoặc đổi 2 lớp: mọi token cũ hết hiệu lực.</summary>
    public int TokenVersion { get; set; }
    public bool TotpEnabled { get; set; }
    public string? TotpSecret { get; set; }
    public string? TotpPendingSecret { get; set; }
    public long TotpLastStep { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class PlatformAuditLog
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string ActorId { get; set; } = "";
    public string ActorEmail { get; set; } = "";
    public string Action { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string Details { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class MemberKinds
{
    public const string Member = "member";
    public const string Guest = "guest";
}

public static class MemberStatuses
{
    public const string Active = "active";
    public const string Suspended = "suspended";
}

public sealed class DeskMembership
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Department { get; set; } = "";
    /// <summary>Chức danh hiển thị (Position) – tách khỏi Role, không mang quyền.</summary>
    public string Position { get; set; } = "";
    public string Kind { get; set; } = MemberKinds.Member;
    public string Status { get; set; } = MemberStatuses.Active;
    public string[] RoleIds { get; set; } = [];
    /// <summary>Trợ lý/thư ký hỗ trợ lãnh đạo nào. Phạm vi "assigned" bao gồm dữ liệu của những người này.</summary>
    public string[] SupportsUserIds { get; set; } = [];
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskRole
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    /// <summary>Khóa ổn định cho role mặc định (owner, ceo...). Role tùy chỉnh để trống. Không kiểm tra quyền theo tên.</summary>
    public string? Key { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string[] Permissions { get; set; } = [];
    public bool IsSystem { get; set; }
    /// <summary>organization | department | business</summary>
    public string Level { get; set; } = "business";
}

public sealed class DeskInvitation
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Department { get; set; } = "";
    public string Position { get; set; } = "";
    public string Kind { get; set; } = MemberKinds.Member;
    public string[] RoleIds { get; set; } = [];
    public string TokenHash { get; set; } = "";
    public string InvitedBy { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskAuditLog
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string ActorId { get; set; } = "";
    public string Action { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string Details { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskDelegation
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string GrantorUserId { get; set; } = "";
    public string DelegateUserId { get; set; } = "";
    public string[] Permissions { get; set; } = [];
    public string Reason { get; set; } = "";
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ───────────── Nghiệp vụ ─────────────

public static class TaskStatuses
{
    public const string Todo = "todo";
    public const string InProgress = "in_progress";
    public const string Blocked = "blocked";
    public const string Done = "done";
    public static readonly string[] All = [Todo, InProgress, Blocked, Done];
}

public sealed class DeskProject
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Department { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime? DueAt { get; set; }
    public bool Archived { get; set; }
    /// <summary>Quản lý dự án (sửa được dự án) và thành viên (thấy dự án, nhận việc trong dự án).</summary>
    public string? ManagerId { get; set; }
    public string[] MemberIds { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskTaskChecklistItem
{
    public string Key { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class DeskTask
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    /// <summary>Người giao việc thực tế (VD: trợ lý tạo việc thay CEO thì RequestedBy = CEO).</summary>
    public string RequestedBy { get; set; } = "";
    public string AssigneeId { get; set; } = "";
    public string[] AssigneeIds { get; set; } = [];
    public string[] WatcherIds { get; set; } = [];
    public string Department { get; set; } = "";
    public string? ProjectId { get; set; }
    public List<DeskTaskChecklistItem> Checklist { get; set; } = [];
    public string Priority { get; set; } = "normal";
    public string Status { get; set; } = TaskStatuses.Todo;
    public DateTime? DueAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    /// <summary>none | daily | weekly | monthly — khi hoàn thành sẽ tự tạo việc kỳ sau.</summary>
    public string Recurrence { get; set; } = "none";
}

public sealed class DeskDocument
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    public string Department { get; set; } = "";
    public string UploadedBy { get; set; } = "";
    public string[] SharedWith { get; set; } = [];
    public string? TaskId { get; set; }
    public string? MeetingId { get; set; }
    /// <summary>Nội dung tệp khi lưu trong MongoDB (tài liệu cũ hoặc khi chưa cấu hình Cloudinary).</summary>
    public byte[] Content { get; set; } = [];
    /// <summary>Thông tin tệp trên Cloudinary (private); null = tệp nằm trong MongoDB.</summary>
    public string? CloudAssetId { get; set; }
    public string? CloudPublicId { get; set; }
    public string? CloudResourceType { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskMeetingAttendee
{
    public string UserId { get; set; } = "";
    /// <summary>pending | accepted | declined</summary>
    public string Response { get; set; } = "pending";
}

public sealed class DeskMeeting
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Agenda { get; set; } = "";
    public string Location { get; set; } = "";
    public string OrganizerId { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public string Department { get; set; } = "";
    public List<DeskMeetingAttendee> Attendees { get; set; } = [];
    public string[] AttendeeIds { get; set; } = [];
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Minutes { get; set; } = "";
    public bool IsOnline { get; set; }
    public string? GoogleMeetUrl { get; set; }
    public string? GoogleCalendarEventId { get; set; }
    public string? GoogleCalendarOwnerId { get; set; }
    /// <summary>scheduled | cancelled</summary>
    public string Status { get; set; } = "scheduled";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class GoogleCalendarCredential
{
    [BsonId] public string UserId { get; set; } = "";
    public string RefreshTokenEncrypted { get; set; } = "";
    public DateTime ConnectedAt { get; set; } = DateTime.UtcNow;
}

public sealed class GoogleOAuthState
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string StateHash { get; set; } = "";
    public string UserId { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}

public sealed class DeskNotification
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Category { get; set; } = "";
    public string EventName { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public static class ApprovalStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string ChangesRequested = "changes_requested";
    public const string Withdrawn = "withdrawn";
}

public sealed class DeskApproval
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string OrganizationId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal? Amount { get; set; }
    public string RequesterId { get; set; } = "";
    public string ApproverId { get; set; } = "";
    public string Department { get; set; } = "";
    public string Status { get; set; } = ApprovalStatuses.Pending;
    public DateTime? DueAt { get; set; }
    public string? DecidedBy { get; set; }
    /// <summary>Khi người duyệt là người được ủy quyền, ghi nhận duyệt thay ai.</summary>
    public string? DecidedOnBehalfOf { get; set; }
    public string DecisionComment { get; set; } = "";
    public DateTime? DecidedAt { get; set; }
    public List<DeskApprovalEvent> History { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DeskApprovalEvent
{
    public string ActorId { get; set; } = "";
    public string Action { get; set; } = "";
    public string Comment { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}

// ───────────── Request DTOs ─────────────

public sealed record LoginRequest(string Email, string Password, string? OrganizationId, bool? Remember = null, string? TwoFactorCode = null);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public sealed record ForgotPasswordRequest(string? Email);
public sealed record ResetPasswordRequest(string? Token, string? NewPassword);
public sealed record SwitchOrganizationRequest(string? OrganizationId);
public sealed record BootstrapRequest(string? BootstrapToken, string Email, string Password, string DisplayName, string OrganizationName);
public sealed record AcceptInvitationRequest(string? Token, string? Password, string? DisplayName);
public sealed record CreateRoleRequest(string? Name, string? Description, string[]? Permissions);
public sealed record AssignRolesRequest(string[]? RoleIds);
public sealed record UpdateMemberRequest(string? Department, string? Position, string? Status, string[]? SupportsUserIds);
public sealed record CreateInvitationRequest(string? Email, string? DisplayName, string? Department, string? Position, string? Kind, string[]? RoleIds);
public sealed record CreateDelegationRequest(string? DelegateUserId, string[]? Permissions, DateTime StartsAt, DateTime EndsAt, string? Reason);
public sealed record CreateTaskRequest(string? Title, string? Description, string? AssigneeId, DateTime? DueAt, string? Priority, string? RequestedBy, string[]? WatcherIds, string? ProjectId, string? Recurrence = null, string[]? AssigneeIds = null);
public sealed record UpdateTaskRequest(string? Title, string? Description, string? AssigneeId, DateTime? DueAt, string? Priority, string? Status, string? ProjectId, string? Recurrence = null, string[]? AssigneeIds = null);
public sealed record CreateProjectRequest(string? Name, string? Description, string? Department, DateTime? DueAt, string? ManagerId = null, string[]? MemberIds = null);
public sealed record UpdateProjectRequest(string? Name, string? Description, string? Department, DateTime? DueAt, bool? Archived, string? ManagerId = null, string[]? MemberIds = null);
public sealed record UpdateProfileRequest(string? DisplayName, string? Avatar);
public sealed record CreateChecklistItemRequest(string? Title);
public sealed record UpdateChecklistItemRequest(bool Done);
public sealed record CreateMeetingRequest(string? Title, string? Agenda, string? Location, DateTime StartsAt, DateTime EndsAt, string[]? AttendeeIds, string? OrganizerId, bool IsOnline = false);
public sealed record UpdateMeetingRequest(string? Title, string? Agenda, string? Location, DateTime? StartsAt, DateTime? EndsAt, string? Minutes);
public sealed record MeetingResponseRequest(string? Response);
public sealed record CreateApprovalRequest(string? Title, string? Description, string? ApproverId, decimal? Amount, DateTime? DueAt);
public sealed record ApprovalDecisionRequest(string? Decision, string? Comment);
public sealed record ResubmitApprovalRequest(string? Description, string? Comment);
