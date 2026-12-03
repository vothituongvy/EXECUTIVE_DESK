export const apiUrl = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5000";

// ───────────── Kiểu dữ liệu (khớp với ASP.NET Core API, camelCase) ─────────────

export type OrgSummary = { id: string; name: string; slug: string; department: string };

export type Session = {
  accessToken: string;
  organizationId: string;
  organizations: OrgSummary[];
  user: { id: string; name: string; email: string };
  /** Đang dùng mật khẩu tạm do quản trị viên đặt: phải đổi trước khi làm việc. */
  mustChangePassword?: boolean;
  /** "Ghi nhớ đăng nhập": lưu phiên trong localStorage thay vì sessionStorage. */
  remember?: boolean;
};

export type PlatformAdminInfo = {
  id: string;
  email: string;
  displayName: string;
  status: "active" | "suspended";
  createdAt: string;
};

export type PlatformSession = {
  accessToken: string;
  administrator: PlatformAdminInfo;
};

export type WebLoginResult =
  | { accountType: "organization"; session: Session }
  | { accountType: "platform"; session: PlatformSession };

export type PlatformOrganization = {
  id: string;
  name: string;
  slug: string;
  status: "active" | "suspended";
  createdAt: string | null;
  activeMembers: number;
  suspendedMembers: number;
  owner: { name: string; email: string } | null;
};

export type PlatformAuditEntry = {
  id: string;
  actorEmail: string;
  action: string;
  targetName: string;
  details: string;
  createdAt: string;
};

export type PlatformOverview = {
  organizations: { total: number; active: number; suspended: number; createdLast30Days: number };
  members: { total: number; active: number; suspended: number; joinedLast30Days: number };
  administrators: { total: number; active: number; suspended: number; createdLast30Days: number };
};

export type Me = {
  id: string;
  name: string;
  email: string;
  avatarUrl?: string | null;
  organizationId: string;
  organizationName: string;
  department: string;
  position: string;
  kind: "member" | "guest";
  roles: { id: string; key: string | null; name: string; level: string }[];
  isOwner: boolean;
  permissions: string[];
  supports: { id: string; name: string }[];
  delegatedToMe: { grantorId: string; grantorName: string; permissions: string[] }[];
};

export type Person = { id: string; name: string; department: string; position: string; canApprove: boolean; avatarUrl?: string | null };

export type Project = {
  id: string;
  name: string;
  description: string;
  department: string;
  dueAt: string | null;
  archived: boolean;
  createdAt: string;
  updatedAt: string;
  taskCount: number;
  completedCount: number;
  canEdit: boolean;
  canArchive: boolean;
  managerId?: string | null;
  managerName?: string | null;
  memberIds?: string[];
  members?: { id: string; name: string }[];
};

export type ChecklistItem = { key: string; title: string; done: boolean };

export type TaskItem = {
  id: string;
  title: string;
  description: string;
  projectId: string | null;
  checklist: ChecklistItem[];
  status: "todo" | "in_progress" | "blocked" | "done";
  priority: "low" | "normal" | "high" | "urgent";
  dueAt: string | null;
  department: string;
  assigneeId: string;
  assigneeIds: string[];
  assignees: { id: string; name: string }[];
  assigneeName: string;
  requestedBy: string;
  requestedByName: string;
  createdByName: string;
  updatedAt: string;
  overdue: boolean;
  canChangeStatus: boolean;
  canEdit: boolean;
  canReassign: boolean;
  canDelete: boolean;
  recurrence?: "none" | "daily" | "weekly" | "monthly";
};

export type TaskComment = { id: string; body: string; authorId: string; authorName: string; createdAt: string; canDelete: boolean };

export type DocumentItem = {
  id: string;
  title: string;
  fileName: string;
  contentType: string;
  size: number;
  taskId: string | null;
  meetingId: string | null;
  createdAt: string;
  uploadedByName: string;
  taskTitle: string | null;
  meetingTitle: string | null;
  canDelete: boolean;
};

export type ReportData = {
  from: string;
  to: string;
  department: string;
  totalTasks: number;
  overdueTasks: number;
  statuses: { status: TaskItem["status"]; count: number }[];
  workload: { assigneeId: string; name: string; department: string; total: number }[];
  projects: { id: string; name: string; total: number; completed: number }[];
};

export type Meeting = {
  id: string;
  title: string;
  agenda: string;
  location: string;
  isOnline: boolean;
  googleMeetUrl: string | null;
  startsAt: string;
  endsAt: string;
  status: "scheduled" | "cancelled";
  minutes: string;
  organizerId: string;
  organizerName: string;
  attendees: { userId: string; response: string; name: string }[];
  myResponse: string | null;
  canManage: boolean;
};

export type NotificationItem = {
  id: string;
  eventName: string;
  payload: Record<string, unknown>;
  createdAt: string;
  readAt: string | null;
};

export type Approval = {
  id: string;
  title: string;
  description: string;
  amount: number | null;
  status: "pending" | "approved" | "rejected" | "changes_requested" | "withdrawn";
  department: string;
  requesterName: string;
  approverName: string;
  decidedByName: string | null;
  decisionComment: string;
  onBehalf: boolean;
  isDelegatedToMe: boolean;
  canDecide: boolean;
  canWithdraw: boolean;
  canResubmit: boolean;
  createdAt: string;
  dueAt: string | null;
  history: { action: string; comment: string; at: string; actorName: string }[];
};

export type Home = {
  counts: {
    openTasks: number;
    overdueTasks: number;
    dueToday: number;
    meetingsToday: number;
    approvalsWaiting: number;
    followUps: number;
    overdueFollowUps: number;
  };
  myTasks: TaskItem[];
  followUps: TaskItem[];
  meetings: Meeting[];
  approvalsWaiting: Approval[];
  myRequests: Approval[];
  supporting: { id: string; name: string }[];
};

export type Member = {
  id: string;
  name: string;
  email: string;
  department: string;
  position: string;
  kind: string;
  status: "active" | "suspended";
  roleIds: string[];
  roles: string[];
  isOwner: boolean;
  supports: { id: string; name: string }[];
  avatarUrl?: string | null;
};

export type Role = {
  id: string;
  key: string | null;
  name: string;
  description: string;
  permissions: string[];
  isSystem: boolean;
  level: "organization" | "department" | "business";
  memberCount: number;
  assignableByMe: boolean;
};

export type Delegation = {
  id: string;
  grantorName: string;
  delegateName: string;
  permissions: string[];
  reason: string;
  startsAt: string;
  endsAt: string;
  status: "active" | "scheduled" | "expired" | "revoked";
  direction: "given" | "received" | "other";
  canRevoke: boolean;
};

export type AuditEntry = {
  id: string;
  action: string;
  actorName: string;
  targetName: string;
  details: string;
  createdAt: string;
};

export type Overview = {
  scope: string;
  memberCount: number;
  suspendedCount: number;
  guestCount: number;
  membersWithoutRole: number;
  pendingInvites: number;
  roleCount: number;
  activeDelegations: number;
  departments: { name: string; count: number }[];
};

export type Invitation = { id: string; email: string; displayName: string; department: string; position: string; expiresAt: string; expired: boolean };

// ───────────── Client ─────────────

export class ApiError extends Error {
  status: number;
  details: Record<string, unknown> | null;
  constructor(message: string, status: number, details: Record<string, unknown> | null = null) {
    super(message);
    this.status = status;
    this.details = details;
  }
}

async function parse<T>(response: Response): Promise<T> {
  if (response.status === 204) return undefined as T;
  const body = await response.json().catch(() => null);
  if (!response.ok) {
    const fallback =
      response.status === 401 ? "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."
      : response.status === 403 ? "Bạn không có quyền thực hiện thao tác này."
      : response.status === 429 ? "Bạn thao tác quá nhanh, vui lòng thử lại sau ít phút."
      : `Yêu cầu thất bại (${response.status}).`;
    throw new ApiError(body?.message ?? body?.title ?? fallback, response.status, body && typeof body === "object" ? body : null);
  }
  return body as T;
}

export async function publicPost<T>(path: string, body: unknown): Promise<T> {
  const response = await fetch(`${apiUrl}${path}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  return parse<T>(response);
}

export async function publicGet<T>(path: string): Promise<T> {
  return parse<T>(await fetch(`${apiUrl}${path}`));
}

export function createClient(token: string, organizationId: string) {
  const urlFor = (path: string) => path.startsWith("/api/") ? path : `/api/organizations/${organizationId}${path}`;
  const call = async <T>(method: string, path: string, body?: unknown): Promise<T> => {
    const url = urlFor(path);
    const response = await fetch(`${apiUrl}${url}`, {
      method,
      headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    return parse<T>(response);
  };
  const upload = async <T>(path: string, form: FormData): Promise<T> => {
    const response = await fetch(`${apiUrl}${urlFor(path)}`, {
      method: "POST",
      headers: { Authorization: `Bearer ${token}` },
      body: form,
    });
    return parse<T>(response);
  };
  const download = async (path: string): Promise<Blob> => {
    const response = await fetch(`${apiUrl}${urlFor(path)}`, {
      headers: { Authorization: `Bearer ${token}` },
    });
    if (!response.ok) {
      await parse<never>(response);
      throw new ApiError(`Yêu cầu thất bại (${response.status}).`, response.status);
    }
    return response.blob();
  };
  return {
    get: <T>(path: string) => call<T>("GET", path),
    post: <T>(path: string, body?: unknown) => call<T>("POST", path, body ?? {}),
    put: <T>(path: string, body: unknown) => call<T>("PUT", path, body),
    patch: <T>(path: string, body: unknown) => call<T>("PATCH", path, body),
    del: <T = void>(path: string) => call<T>("DELETE", path),
    upload,
    download,
  };
}

export function createPlatformClient(token: string) {
  const call = async <T>(method: string, path: string, body?: unknown): Promise<T> => {
    const response = await fetch(`${apiUrl}${path}`, {
      method,
      headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    return parse<T>(response);
  };
  return {
    get: <T>(path: string) => call<T>("GET", path),
    post: <T>(path: string, body?: unknown) => call<T>("POST", path, body ?? {}),
    patch: <T>(path: string, body: unknown) => call<T>("PATCH", path, body),
  };
}

export type Client = ReturnType<typeof createClient>;

// Mặc định lưu phiên trong sessionStorage (tự xóa khi đóng tab). Khi chọn "Ghi nhớ đăng nhập",
// phiên lưu trong localStorage và token có thời hạn dài hơn; đổi mật khẩu sẽ thu hồi mọi phiên.
const sessionKey = "executive-desk.session";
const platformSessionKey = "executive-desk.platform-admin-session";

export function loadSession(): Session | null {
  if (typeof window === "undefined") return null;
  try {
    const raw = window.sessionStorage.getItem(sessionKey) ?? window.localStorage.getItem(sessionKey);
    return raw ? (JSON.parse(raw) as Session) : null;
  } catch {
    return null;
  }
}

export function saveSession(session: Session | null) {
  try {
    window.sessionStorage.removeItem(sessionKey);
    window.localStorage.removeItem(sessionKey);
    if (session) (session.remember ? window.localStorage : window.sessionStorage).setItem(sessionKey, JSON.stringify(session));
  } catch {
    // Trình duyệt chặn storage: vẫn dùng được trong phiên hiện tại.
  }
}

export function loadPlatformSession(): PlatformSession | null {
  if (typeof window === "undefined") return null;
  try {
    const raw = window.sessionStorage.getItem(platformSessionKey);
    return raw ? (JSON.parse(raw) as PlatformSession) : null;
  } catch {
    return null;
  }
}

export function savePlatformSession(session: PlatformSession | null) {
  try {
    if (session) window.sessionStorage.setItem(platformSessionKey, JSON.stringify(session));
    else window.sessionStorage.removeItem(platformSessionKey);
  } catch {
    // Trình duyệt chặn storage: vẫn dùng được trong phiên hiện tại.
  }
}

export type Department = {
  id: string | null;
  name: string;
  description: string;
  managerId: string | null;
  managerName: string | null;
  memberCount: number;
  createdAt: string | null;
};

export type DepartmentList = { canCreate: boolean; canUpdate: boolean; canDelete: boolean; departments: Department[] };

/** Lưu một tệp (Blob) tải từ API về máy người dùng. */
export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// ───────────── Hỗ trợ quyết định ─────────────

export type WorkloadItem = {
  userId: string; name: string; department: string; position: string;
  open: number; overdue: number; dueSoon: number; highPriority: number; blocked: number;
  completed90: number; onTimeRate: number | null; load: number; suitability: number;
  level: "Rảnh" | "Bận" | "Quá tải"; reasons: string[];
};

export type RiskItem = {
  taskId: string; title: string; assigneeId: string; assigneeName: string; department: string;
  dueAt: string | null; status: string; priority: string; score: number; level: "Cao" | "Trung bình" | "Thấp"; reasons: string[];
};

export type RiskReport = {
  openTasks: number; overdue: number; dueSoon: number; blocked: number; highRisk: number;
  tasks: RiskItem[];
  projects: { projectId: string; name: string; open: number; overdue: number; dueSoon: number; blocked: number; score: number }[];
  workload: WorkloadItem[];
};

export type ApprovalInsights = {
  department: {
    name: string; decidedCount: number; approvalRate: number | null; approvedWithAmount: number;
    medianAmount: number | null; p75Amount: number | null; maxApprovedAmount: number | null; amountPercentile: number | null;
  };
  requester: { total: number; approved: number; rejected: number; changesRequested: number; pending: number };
  flags: { level: "warning" | "info" | "ok"; text: string }[];
  summary: string;
};

export type DecisionOption = { key: string; name: string; note: string };
export type DecisionCriterion = { key: string; name: string; weight: number };
export type DecisionScore = { optionKey: string; criterionKey: string; score: number };

export type DecisionSummary = {
  id: string; title: string; status: "draft" | "decided"; department: string; createdAt: string; updatedAt: string;
  decidedAt: string | null; createdByName: string; optionCount: number; criterionCount: number; leading: string | null; chosen: string | null;
};

export type DecisionDetail = {
  id: string; title: string; context: string; department: string; status: "draft" | "decided";
  options: DecisionOption[]; criteria: DecisionCriterion[]; scores: DecisionScore[];
  chosenOptionKey: string | null; outcome: string; createdAt: string; updatedAt: string; decidedAt: string | null;
  createdByName: string; decidedByName: string | null; canEdit: boolean; canDelete: boolean;
  ranking: { key: string; name: string; score: number; rank: number }[];
  sensitiveCriteria: string[]; margin: number; advice: string;
};
