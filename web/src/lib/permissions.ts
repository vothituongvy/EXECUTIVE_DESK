// Phản chiếu logic phân quyền của backend, CHỈ để ẩn/hiện giao diện.
// Backend luôn kiểm tra lại mọi thao tác.

export const scopes = ["own", "assigned", "department", "organization"] as const;
export type Scope = (typeof scopes)[number];
const rank: Record<Scope | "none", number> = { none: 0, own: 1, assigned: 2, department: 3, organization: 4 };

export function scopeOf(permissions: string[], key: string): Scope | "none" {
  let best: Scope | "none" = "none";
  for (const raw of permissions) {
    if (raw.startsWith("!")) {
      if (raw.slice(1).split(":")[0] === key) return "none";
      continue;
    }
    const [grantKey, scope = "organization"] = raw.split(":");
    if (grantKey === key && rank[scope as Scope] > rank[best]) best = scope as Scope;
  }
  return best;
}

export function can(permissions: string[], key: string, atLeast: Scope = "own") {
  return rank[scopeOf(permissions, key)] >= rank[atLeast];
}

export const moduleLabels: Record<string, string> = {
  dashboard: "Bảng điều hành",
  tasks: "Công việc",
  calendar: "Lịch cá nhân",
  meetings: "Cuộc họp",
  documents: "Văn bản, tài liệu",
  approvals: "Phê duyệt",
  decisions: "Quyết định",
  reports: "Báo cáo",
  partners: "Đối tác",
  trips: "Công tác",
  communications: "Email & liên lạc",
  handover: "Bàn giao",
  notifications: "Thông báo",
  ai: "Trợ lý nội bộ",
  members: "Thành viên",
  departments: "Phòng ban",
  roles: "Vai trò & quyền",
  audit: "Nhật ký hoạt động",
  delegations: "Ủy quyền",
  settings: "Cấu hình tổ chức",
};

export const actionLabels: Record<string, string> = {
  view: "Xem",
  create: "Tạo",
  update: "Sửa",
  delete: "Xóa",
  assign: "Giao",
  approve: "Duyệt",
  reject: "Từ chối",
  export: "Xuất",
  share: "Chia sẻ",
  manage: "Quản lý",
  archive: "Lưu trữ",
  restore: "Khôi phục",
};

export const scopeLabels: Record<Scope, string> = {
  own: "Của tôi",
  assigned: "Liên quan",
  department: "Phòng ban",
  organization: "Toàn tổ chức",
};

/** Mô tả quyền bằng tiếng Việt: "approvals.approve:department" → "Duyệt · Phê duyệt (Phòng ban)". */
export function describePermission(raw: string, translate: (text: string) => string = (text) => text) {
  const deny = raw.startsWith("!");
  const [key, scope = "organization"] = (deny ? raw.slice(1) : raw).split(":");
  const [module, action] = key.split(".");
  const text = `${translate(actionLabels[action] ?? action)} ${translate(moduleLabels[module] ?? module).toLowerCase()}`;
  return `${deny ? `${translate("Cấm")}: ` : ""}${text} · ${translate(scopeLabels[scope as Scope] ?? scope)}`;
}

/** Hành động có ý nghĩa với từng phân hệ – tránh ma trận quá rộng, khó dùng. */
export const moduleActions: Record<string, string[]> = {
  tasks: ["view", "create", "update", "assign", "delete", "export"],
  meetings: ["view", "create", "update", "delete"],
  approvals: ["view", "create", "approve", "reject"],
  calendar: ["view", "manage"],
  documents: ["view", "create", "update", "delete", "share", "export"],
  decisions: ["view", "create", "update"],
  reports: ["view", "export"],
  partners: ["view", "create", "update"],
  trips: ["view", "create", "update", "approve"],
  communications: ["view", "create"],
  handover: ["view", "create", "update"],
  dashboard: ["view"],
  notifications: ["view", "manage"],
  ai: ["view"],
  members: ["view", "create", "update", "manage", "delete"],
  departments: ["view", "create", "update", "delete"],
  roles: ["view", "create", "update", "delete", "manage"],
  audit: ["view", "export"],
  delegations: ["view", "manage"],
  settings: ["view", "manage"],
};

export const businessModules = ["tasks", "meetings", "approvals", "calendar", "documents", "decisions", "reports", "partners", "trips", "communications", "handover", "dashboard", "notifications", "ai"];
export const adminModules = ["members", "departments", "roles", "audit", "delegations", "settings"];
export const adminScopedModules = new Set(["roles", "audit", "settings", "departments"]);
