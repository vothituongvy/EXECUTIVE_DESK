export const taskStatusLabels = {
  todo: "Cần làm",
  in_progress: "Đang làm",
  blocked: "Vướng mắc",
  done: "Hoàn thành",
} as const;

export const priorityLabels = { low: "Thấp", normal: "Bình thường", high: "Cao", urgent: "Khẩn" } as const;

export const approvalStatusLabels = {
  pending: "Chờ duyệt",
  approved: "Đã duyệt",
  rejected: "Từ chối",
  changes_requested: "Cần bổ sung",
  withdrawn: "Đã rút",
} as const;

export function formatDate(value: string | null | undefined, withTime = false) {
  if (!value) return "—";
  return new Date(value).toLocaleString("vi-VN", withTime ? { dateStyle: "medium", timeStyle: "short" } : { dateStyle: "medium" });
}

export function formatTime(value: string) {
  return new Date(value).toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
}

/** "Hôm nay", "Ngày mai", "Quá hạn 2 ngày"... dễ đọc hơn ngày tháng thuần. */
export function relativeDue(value: string | null, done = false) {
  if (!value) return "Không hạn";
  const due = new Date(value);
  const today = new Date();
  today.setHours(0, 0, 0, 0);
  const dueDay = new Date(due);
  dueDay.setHours(0, 0, 0, 0);
  const days = Math.round((dueDay.getTime() - today.getTime()) / 86_400_000);
  if (!done && due.getTime() < Date.now()) return days === 0 ? `Quá hạn lúc ${formatTime(value)}` : `Quá hạn ${Math.abs(days)} ngày`;
  if (days === 0) return `Hôm nay ${formatTime(value)}`;
  if (days === 1) return "Ngày mai";
  if (days > 1 && days < 7) return `${days} ngày nữa`;
  return formatDate(value);
}

export function formatMoney(amount: number | null) {
  return amount == null ? "" : amount.toLocaleString("vi-VN") + " ₫";
}

export function initials(name: string) {
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(-2)
    .map((part) => part[0] ?? "")
    .join("")
    .toUpperCase();
}

export function greeting() {
  const hour = new Date().getHours();
  return hour < 11 ? "Chào buổi sáng" : hour < 14 ? "Chào buổi trưa" : hour < 18 ? "Chào buổi chiều" : "Chào buổi tối";
}

/** Giá trị cho <input type="datetime-local"> theo giờ địa phương. */
export function toLocalInput(date: Date) {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

export const auditLabels: Record<string, string> = {
  "organization.bootstrap": "Khởi tạo tổ chức",
  "role.created": "Tạo vai trò",
  "role.updated": "Cập nhật vai trò",
  "role.deleted": "Xóa vai trò",
  "member.roles.updated": "Thay đổi vai trò thành viên",
  "member.updated": "Cập nhật thành viên",
  "invitation.created": "Gửi lời mời",
  "invitation.accepted": "Chấp nhận lời mời",
  "invitation.revoked": "Thu hồi lời mời",
  "delegation.created": "Tạo ủy quyền",
  "delegation.revoked": "Thu hồi ủy quyền",
  "task.created": "Tạo công việc",
  "task.updated": "Cập nhật công việc",
  "task.deleted": "Xóa công việc",
  "meeting.created": "Tạo cuộc họp",
  "meeting.updated": "Sửa cuộc họp",
  "meeting.cancelled": "Hủy cuộc họp",
  "approval.submitted": "Gửi đề xuất",
  "approval.approve": "Duyệt đề xuất",
  "approval.reject": "Từ chối đề xuất",
  "approval.request_changes": "Yêu cầu bổ sung",
  "approval.withdrawn": "Rút đề xuất",
};
