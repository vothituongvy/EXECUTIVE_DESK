"use client";

import { FormEvent, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { AuditPage, DepartmentsPage, MembersPage, OverviewPage, RolesPage } from "@/components/admin";
import { ApprovalsPage } from "@/components/approvals";
import { DelegationsPage } from "@/components/delegations";
import { DecisionsPage } from "@/components/decisions";
import { DocumentsPage } from "@/components/documents";
import { DeskProvider, Toast } from "@/components/desk-context";
import { AssistantPage, HomePage, Section } from "@/components/home";
import { IconName } from "@/components/icons";
import { LoginScreen } from "@/components/login";
import { MeetingsPage } from "@/components/meetings";
import { TasksPage } from "@/components/tasks";
import { ProjectsPage } from "@/components/projects";
import { ReportsPage } from "@/components/reports";
import { GuidePage } from "@/components/guides";
import { NotificationSettings, SettingsPage } from "@/components/settings";
import { Activity, Footer, Header, NavItem, QuickAction, Sidebar } from "@/components/shell";
import { ErrorBox, Loading } from "@/components/ui";
import { ApiError, apiUrl, createClient, Home, loadSession, Me, NotificationItem, Person, publicPost, saveSession, Session, WebLoginResult } from "@/lib/api";
import { LanguageProvider, useLanguage } from "@/lib/i18n";
import { can } from "@/lib/permissions";
import { connectHub } from "@/lib/realtime";
import { disablePush, syncPushCategories } from "@/lib/push";


export default function Page() {
  return <LanguageProvider><SessionApp /></LanguageProvider>;
}

function SessionApp() {
  const [session, setSession] = useState<Session | null>(null);
  const [ready, setReady] = useState(false);
  const [invite, setInvite] = useState<string | null>(null);
  const [reset, setReset] = useState<string | null>(null);

  useEffect(() => {
    // Đọc phiên và mã mời sau khi mount để tránh lệch HTML giữa server và client.
    const timer = setTimeout(() => {
      setSession(loadSession());
      const params = new URLSearchParams(window.location.search);
      setInvite(params.get("invite"));
      setReset(params.get("reset"));
      setReady(true);
    }, 0);
    return () => clearTimeout(timer);
  }, []);

  const signIn = useCallback((next: Session) => {
    // Chuyển tổ chức giữ nguyên lựa chọn "Ghi nhớ đăng nhập" của phiên hiện tại.
    const merged = { ...next, remember: next.remember ?? loadSession()?.remember };
    saveSession(merged);
    setSession(merged);
    if (window.location.search.includes("invite=")) window.history.replaceState(null, "", "/");
    setInvite(null);
  }, []);
  const signOut = useCallback(() => {
    saveSession(null);
    setSession(null);
  }, []);

  if (!ready) return null;
  if (reset) return <LoginScreen onSignedIn={signIn} inviteToken={null} resetToken={reset}
    onResetDone={() => { window.history.replaceState(null, "", "/"); setReset(null); saveSession(null); setSession(null); }} />;
  if (!session || invite) return <LoginScreen onSignedIn={signIn} inviteToken={invite} />;
  return <Workspace key={`${session.organizationId}:${session.accessToken.slice(-12)}`} session={session} onSession={signIn} onSignOut={signOut} />;
}

const sectionTitles: Record<Section, string> = {
  home: "Tổng quan",
  assistant: "Trợ lý",
  tasks: "Công việc",
  projects: "Dự án",
  documents: "Tài liệu",
  reports: "Báo cáo",
  meetings: "Lịch họp",
  approvals: "Phê duyệt",
  delegations: "Ủy quyền",
  decisions: "Hỗ trợ quyết định",
  overview: "Tổng quan tổ chức",
  members: "Thành viên",
  departments: "Phòng ban",
  roles: "Vai trò & quyền",
  audit: "Nhật ký hoạt động",
  settings: "Cài đặt",
  help: "Hướng dẫn sử dụng",
};

function Workspace({ session, onSession, onSignOut }: { session: Session; onSession: (s: Session) => void; onSignOut: () => void }) {
  const { t } = useLanguage();
  const client = useMemo(() => createClient(session.accessToken, session.organizationId), [session]);
  const googleCalendarResult = typeof window === "undefined"
    ? null
    : new URLSearchParams(window.location.search).get("googleCalendar");
  const notificationStorageKey = `executive-desk-notifications:${session.user.id}`;
  const [notificationSettings, setNotificationSettings] = useState<NotificationSettings>(() => {
    const defaults = { tasks: true, meetings: true, approvals: true, delegations: true };
    try {
      const saved = JSON.parse(window.localStorage.getItem(notificationStorageKey) ?? "null");
      if (!saved || typeof saved !== "object") return defaults;
      return {
        tasks: typeof saved.tasks === "boolean" ? saved.tasks : true,
        meetings: typeof saved.meetings === "boolean" ? saved.meetings : true,
        approvals: typeof saved.approvals === "boolean" ? saved.approvals : true,
        delegations: typeof saved.delegations === "boolean" ? saved.delegations : true,
      };
    } catch {
      return defaults;
    }
  });
  const notificationSettingsRef = useRef(notificationSettings);
  const [me, setMe] = useState<Me | null>(null);
  const [people, setPeople] = useState<Person[]>([]);
  const [home, setHome] = useState<Home | null>(null);
  const [error, setError] = useState("");
  const [tick, setTick] = useState(0);
  const [section, setSection] = useState<Section>(googleCalendarResult === "connected" ? "meetings" : "home");
  const [openNew, setOpenNew] = useState(googleCalendarResult === "connected");
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [activity, setActivity] = useState<Activity[]>([]);
  const [unread, setUnread] = useState(0);
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const counter = useRef(0);

  const toast = useCallback((text: string, tone: Toast["tone"] = "info") => {
    const id = ++counter.current;
    setToasts((list) => [...list.slice(-3), { id, text, tone }]);
    setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 5000);
  }, []);
  const notificationMessage = useCallback((name: string, payload: Record<string, unknown>):
    [string, IconName, Section, keyof NotificationSettings] | null => {
    const text = (value: unknown) => typeof value === "string" ? value : "";
    const title = text(payload.title);
    switch (name) {
      case "task.assigned": return [`${t("Bạn được giao việc:")} ${title}`, "tasks", "tasks", "tasks"];
      case "task.updated": return [`${t("Công việc")} “${title}” ${t("vừa được cập nhật")}`, "tasks", "tasks", "tasks"];
      case "project.added": return [`${t("Bạn được thêm vào dự án")} “${title}”`, "grid", "projects", "tasks"];
      case "task.commented": return [`${text(payload.by)} ${t("bình luận trong")} “${title}”: ${text(payload.excerpt)}`, "tasks", "tasks", "tasks"];
      case "meeting.invited": return [`${text(payload.organizer)} ${t("mời bạn họp:")} ${title}`, "calendar", "meetings", "meetings"];
      case "meeting.updated": return [`${t("Cuộc họp")} “${title}” ${t("đổi thời gian")}`, "calendar", "meetings", "meetings"];
      case "meeting.cancelled": return [`${t("Cuộc họp")} “${title}” ${t("đã bị hủy")}`, "calendar", "meetings", "meetings"];
      case "meeting.response": return [`${t("Có phản hồi lời mời họp:")} ${title}`, "calendar", "meetings", "meetings"];
      case "approval.requested": return [`${t("Đề xuất mới chờ duyệt:")} ${title}`, "approval", "approvals", "approvals"];
      case "approval.decided": return [`${t("Đề xuất")} “${title}” ${t("đã được xử lý")}`, "approval", "approvals", "approvals"];
      case "delegation.created": return [t("Bạn vừa được ủy quyền mới"), "delegation", "delegations", "delegations"];
      default: return null;
    }
  }, [t]);
  const fetchNotifications = useCallback(async () => {
    const categories = (Object.keys(notificationSettings) as (keyof NotificationSettings)[])
      .filter((category) => notificationSettings[category]);
    if (categories.length === 0) return { items: [] as NotificationItem[], unread: 0 };
    const query = new URLSearchParams();
    categories.forEach((category) => query.append("categories", category));
    return client.get<{ items: NotificationItem[]; unread: number }>(`/notifications?${query.toString()}`);
  }, [client, notificationSettings]);
  const toActivities = useCallback((items: NotificationItem[]) => items.flatMap((item) => {
      const message = notificationMessage(item.eventName, item.payload);
      if (!message) return [];
      const [text, icon, section] = message;
      return [{ id: item.id, text, icon, section, at: new Date(item.createdAt), read: item.readAt !== null }];
  }), [notificationMessage]);
  const loadNotifications = useCallback(async () => {
    const response = await fetchNotifications();
    setActivity(toActivities(response.items));
    setUnread(response.unread);
  }, [fetchNotifications, toActivities]);
  const markNotificationsRead = useCallback(() => {
    const categories = (Object.keys(notificationSettings) as (keyof NotificationSettings)[])
      .filter((category) => notificationSettings[category]);
    if (categories.length === 0) return;
    void client.post("/notifications/read", { categories })
      .then(loadNotifications)
      .catch((cause: unknown) => toast(cause instanceof Error ? cause.message : t("Không thể cập nhật thông báo."), "error"));
  }, [client, loadNotifications, notificationSettings, t, toast]);
  const markNotificationRead = useCallback((notificationId: string) => {
    void client.post(`/notifications/${encodeURIComponent(notificationId)}/read`)
      .then(loadNotifications)
      .catch((cause: unknown) => toast(cause instanceof Error ? cause.message : t("Không thể cập nhật thông báo."), "error"));
  }, [client, loadNotifications, t, toast]);
  useEffect(() => {
    if (googleCalendarResult) {
      const url = new URL(window.location.href);
      url.searchParams.delete("googleCalendar");
      window.history.replaceState(null, "", `${url.pathname}${url.search}${url.hash}`);
    }
    if (googleCalendarResult === "connected") {
      toast("Đã kết nối Google Calendar. Bạn có thể tạo cuộc họp trực tuyến.", "success");
    } else if (googleCalendarResult === "denied") {
      toast("Bạn đã hủy kết nối Google Calendar.", "info");
    } else if (googleCalendarResult === "scope") {
      toast("Bạn chưa tick ô cho phép quản lý sự kiện lịch nên chưa kết nối được. Hãy bấm Kết nối Google Calendar lại và tick ô đó.", "error");
    } else if (googleCalendarResult === "invalid") {
      toast("Liên kết Google không hợp lệ hoặc đã hết hạn. Hãy thử kết nối lại.", "error");
    } else if (googleCalendarResult) {
      toast("Không thể kết nối Google Calendar. Hãy thử lại hoặc liên hệ quản trị viên.", "error");
    }
  }, [googleCalendarResult, toast]);
  useEffect(() => {
    notificationSettingsRef.current = notificationSettings;
    const categories = (Object.keys(notificationSettings) as (keyof NotificationSettings)[]).filter((key) => notificationSettings[key]);
    void syncPushCategories(client, categories).catch(() => undefined);
    window.localStorage.setItem(notificationStorageKey, JSON.stringify(notificationSettings));
  }, [client, notificationSettings, notificationStorageKey]);
  const refresh = useCallback(() => setTick((t) => t + 1), []);
  useEffect(() => {
    let active = true;
    void fetchNotifications().then((response) => {
      if (!active) return;
      setActivity(toActivities(response.items));
      setUnread(response.unread);
    }).catch((cause: unknown) => {
      if (active) toast(cause instanceof Error ? cause.message : t("Không tải được thông báo."), "error");
    });
    return () => { active = false; };
  }, [fetchNotifications, toActivities, t, toast]);
  // Hồ sơ + danh bạ. Tải lại khi quyền thay đổi.
  const [profileVersion, setProfileVersion] = useState(0);
  useEffect(() => {
    // Trang Cài đặt phát sự kiện này sau khi đổi tên/ảnh đại diện để tải lại hồ sơ.
    const reload = () => setProfileVersion((v) => v + 1);
    window.addEventListener("executive-desk:profile-changed", reload);
    return () => window.removeEventListener("executive-desk:profile-changed", reload);
  }, []);
  useEffect(() => {
    let alive = true;
    Promise.all([client.get<Me>("/api/me"), client.get<Person[]>("/directory").catch(() => [] as Person[])])
      .then(([profile, directory]) => {
        if (!alive) return;
        setMe(profile);
        setPeople(directory);
        setError("");
      })
      .catch((cause: unknown) => {
        if (!alive) return;
        if (cause instanceof ApiError && (cause.status === 401 || cause.status === 403)) onSignOut();
        else setError(cause instanceof Error ? cause.message : t("Không tải được hồ sơ."));
      });
    return () => {
      alive = false;
    };
  }, [client, profileVersion, onSignOut, t]);

  // Dữ liệu hôm nay: dùng cho số đếm trên menu và trang trợ lý.
  const isGuest = me?.kind === "guest";
  const hasProfile = me !== null;
  useEffect(() => {
    if (!hasProfile || isGuest) return;
    let alive = true;
    const start = new Date();
    start.setHours(0, 0, 0, 0);
    const end = new Date(start.getTime() + 86_400_000);
    client.get<Home>(`/home?from=${start.toISOString()}&to=${end.toISOString()}`)
      .then((data) => alive && setHome(data))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [client, hasProfile, isGuest, tick]);

  // Realtime: thông báo đúng người, cập nhật chuông đã được lưu ở máy chủ.
  useEffect(() => {
    return connectHub(apiUrl, session.accessToken, (name, payload) => {
      if (name === "permissions.changed" || name === "delegation.created") setProfileVersion((v) => v + 1);
      if (name === "organization.suspended") {
        onSignOut();
        return;
      }
      const info = notificationMessage(name, (payload ?? {}) as Record<string, unknown>);
      if (info) {
        const [text, , , category] = info;
        if (notificationSettingsRef.current[category]) {
          toast(text, "info");
          void loadNotifications().catch((cause: unknown) =>
            toast(cause instanceof Error ? cause.message : t("Không tải được thông báo."), "error"));
        }
      }
      refresh();
    });
  }, [session.accessToken, loadNotifications, notificationMessage, toast, refresh, t, onSignOut]);

  const signOutAndUnsubscribe = useCallback(() => {
    void disablePush(client);
    onSignOut();
  }, [client, onSignOut]);

  const switchOrganization = async (organizationId: string) => {
    try {
      onSession(await client.post<Session>("/api/auth/switch-organization", { organizationId }));
    } catch (cause) {
      toast(cause instanceof Error ? cause.message : "Không chuyển được tổ chức.", "error");
    }
  };

  if (error) return <main className="center-screen"><ErrorBox message={error} onRetry={() => setProfileVersion((v) => v + 1)} /><button className="btn" onClick={onSignOut}>{t("Đăng xuất")}</button></main>;
  if (!me) return <main className="center-screen"><Loading text={t("Đang mở không gian làm việc…")} /></main>;

  const p = me.permissions;
  const counts = home?.counts;
  const work: NavItem[] = isGuest
    ? [{ id: "meetings", label: t("Lịch họp"), icon: "calendar" }]
    : [
        { id: "home", label: t("Tổng quan"), icon: "grid" },
        { id: "tasks", label: t("Công việc"), icon: "tasks", badge: counts?.overdueTasks, badgeTone: "red" },
        { id: "meetings", label: t("Lịch họp"), icon: "calendar", badge: counts?.meetingsToday },
        { id: "approvals", label: t("Phê duyệt"), icon: "approval", badge: counts?.approvalsWaiting, badgeTone: "amber" },
        { id: "delegations", label: t("Ủy quyền"), icon: "delegation" },
      ];
  if (!isGuest && can(p, "ai.view")) work.push({ id: "assistant", label: t("Trợ lý"), icon: "bot" });
  if (!isGuest && can(p, "tasks.view")) work.push({ id: "projects", label: t("Dự án"), icon: "grid" });
  if (can(p, "documents.view")) work.push({ id: "documents", label: t("Tài liệu"), icon: "book" });
  if (!isGuest && can(p, "reports.view")) work.push({ id: "reports", label: t("Báo cáo"), icon: "activity" });
  if (!isGuest && (can(p, "decisions.view") || can(p, "decisions.create") || can(p, "tasks.assign", "department") || can(p, "tasks.view", "department")))
    work.push({ id: "decisions", label: t("Hỗ trợ quyết định"), icon: "sparkles" });
  const admin: NavItem[] = [];
  if (can(p, "members.view", "department")) {
    admin.push({ id: "overview", label: t("Tổng quan tổ chức"), icon: "grid" }, { id: "members", label: t("Thành viên"), icon: "users" });
  }
  if (can(p, "departments.view", "organization")) admin.push({ id: "departments", label: t("Phòng ban"), icon: "building" });
  if (can(p, "roles.view", "organization")) admin.push({ id: "roles", label: t("Vai trò & quyền"), icon: "shield" });
  if (can(p, "audit.view", "organization")) admin.push({ id: "audit", label: t("Nhật ký"), icon: "audit" });

  const allowed = [...work, ...admin];
  const current = section === "settings" || section === "help" || allowed.some((item) => item.id === section) ? section : allowed[0]?.id ?? "home";
  const navigate = (next: Section, create = false) => {
    setSection(next);
    setOpenNew(create);
    setSidebarOpen(false);
    window.scrollTo({ top: 0 });
  };

  const quickCreate: QuickAction[] = [];
  if (!isGuest && can(p, "tasks.create")) quickCreate.push({ label: t("Việc mới"), icon: "tasks", target: "tasks" });
  if (can(p, "meetings.create")) quickCreate.push({ label: t("Đặt lịch họp"), icon: "calendar", target: "meetings" });
  if (!isGuest && can(p, "approvals.create")) quickCreate.push({ label: t("Gửi đề xuất"), icon: "send", target: "approvals" });

  return (
    <DeskProvider value={{ client, me, people, tick, refresh, toast }}>
      <div className="app-shell">
        {/* 2. Sidebar (logo + điều hướng) */}
        <Sidebar work={work} admin={admin} current={current} navigate={navigate} open={sidebarOpen} onClose={() => setSidebarOpen(false)} />

        <div className="main-column">
          {/* 1. Header (tìm kiếm, tạo mới, thông báo, trợ giúp, tài khoản) */}
          <Header
            session={session}
            quickCreate={quickCreate}
            activity={activity}
            unread={unread}
            onRead={markNotificationRead}
            onReadAll={markNotificationsRead}
            navigate={navigate}
            onSwitchOrg={switchOrganization}
            onSignOut={signOutAndUnsubscribe}
            onToggleSidebar={() => setSidebarOpen((v) => !v)}
            pages={allowed}
          />

          {/* 3. Nội dung chính, đặt trong khung trắng lớn */}
          <main className="main">
            <div className={current === "settings" ? "canvas settings-canvas" : "canvas"} aria-label={t(sectionTitles[current])}>
              {current === "home" && <HomePage navigate={navigate} activity={activity} />}
              {current === "assistant" && <AssistantPage />}
              {current === "tasks" && <TasksPage key={`t${openNew}`} openNew={openNew} />}
              {current === "projects" && <ProjectsPage />}
              {current === "documents" && <DocumentsPage />}
              {current === "reports" && <ReportsPage />}
              {current === "meetings" && <MeetingsPage key={`m${openNew}`} openNew={openNew} />}
              {current === "approvals" && <ApprovalsPage key={`a${openNew}`} openNew={openNew} />}
              {current === "delegations" && <DelegationsPage />}
              {current === "overview" && <OverviewPage navigate={navigate} />}
              {current === "members" && <MembersPage />}
              {current === "departments" && <DepartmentsPage />}
              {current === "decisions" && <DecisionsPage />}
              {current === "roles" && <RolesPage />}
              {current === "audit" && <AuditPage />}
              {current === "settings" && <SettingsPage notificationSettings={notificationSettings} onNotificationSettingsChange={setNotificationSettings} />}
              {current === "help" && <GuidePage pages={allowed} navigate={navigate} />}
            </div>
          </main>

          {/* 5. Footer */}
          <Footer />
        </div>

        {session.mustChangePassword && <ForcePasswordChange session={session} onSession={onSession} onSignOut={signOutAndUnsubscribe} />}

        <div className="toasts" aria-live="polite">
          {toasts.map((t) => (
            <div key={t.id} className={`toast ${t.tone}`}>{t.text}</div>
          ))}
        </div>
      </div>
    </DeskProvider>
  );
}

/** Đang dùng mật khẩu tạm do quản trị viên đặt: bắt đặt mật khẩu riêng trước khi làm việc. */
function ForcePasswordChange({ session, onSession, onSignOut }: { session: Session; onSession: (s: Session) => void; onSignOut: () => void }) {
  const { t } = useLanguage();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");
    if (next.length < 12) return setError(t("Mật khẩu mới phải có ít nhất 12 ký tự."));
    if (next !== confirm) return setError(t("Xác nhận mật khẩu mới không khớp."));
    setBusy(true);
    try {
      const client = createClient(session.accessToken, session.organizationId);
      await client.post("/api/auth/change-password", { currentPassword: current, newPassword: next });
      try {
        // Phiên cũ đã bị thu hồi: đăng nhập lại ngay bằng mật khẩu mới.
        const result = await publicPost<WebLoginResult>("/api/auth/web-login", { email: session.user.email, password: next, remember: session.remember ?? false });
        if (result.accountType === "organization") onSession({ ...result.session, remember: session.remember });
        else onSignOut();
      } catch {
        onSignOut();
      }
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : t("Đã có lỗi xảy ra."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="modal-backdrop">
      <div className="modal-card" role="dialog" aria-modal="true" aria-labelledby="force-password-title">
        <div className="modal-head"><div><p className="eyebrow">{t("BẢO MẬT TÀI KHOẢN")}</p><h2 id="force-password-title">{t("Đặt mật khẩu mới")}</h2></div></div>
        <form className="form" onSubmit={submit}>
          <p className="muted">{t("Quản trị viên đã đặt lại mật khẩu cho bạn. Hãy nhập mật khẩu tạm vừa nhận và chọn mật khẩu riêng (tối thiểu 12 ký tự).")}</p>
          <label>{t("Mật khẩu tạm")}<input type="password" value={current} onChange={(e) => setCurrent(e.target.value)} autoComplete="current-password" required /></label>
          <label>{t("Mật khẩu mới")}<input type="password" value={next} onChange={(e) => setNext(e.target.value)} autoComplete="new-password" minLength={12} maxLength={256} required /></label>
          <label>{t("Xác nhận mật khẩu mới")}<input type="password" value={confirm} onChange={(e) => setConfirm(e.target.value)} autoComplete="new-password" required /></label>
          {error && <div className="alert error" role="alert"><span>{error}</span></div>}
          <div className="modal-actions">
            <button type="button" className="btn" onClick={onSignOut}>{t("Đăng xuất")}</button>
            <button className="btn primary" disabled={busy}>{busy ? t("Đang lưu…") : t("Lưu mật khẩu")}</button>
          </div>
        </form>
      </div>
    </div>
  );
}
