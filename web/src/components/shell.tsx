"use client";

// Khung trang web gồm 4 khu vực:
// 1. Header  – logo, tìm kiếm, thông báo, tài khoản
// 2. Sidebar – điều hướng chức năng
// 3. Main    – nội dung trang
// 4. Footer  – bản quyền, phiên bản, trạng thái hệ thống, liên kết hỗ trợ

import { FormEvent, ReactNode, useEffect, useRef, useState } from "react";
import { apiUrl, Approval, Home, Meeting, Session, TaskItem } from "@/lib/api";
import { approvalStatusLabels, formatTime, relativeDue, taskStatusLabels } from "@/lib/format";
import { ApprovalDetailModal } from "./approvals";
import { useDesk } from "./desk-context";
import type { Section } from "./home";
import { Icon, IconName } from "./icons";
import { MeetingDetailModal } from "./meetings";
import { TaskDetailModal } from "./tasks";
import { Avatar } from "./ui";
import { useLanguage } from "@/lib/i18n";

export const APP_VERSION = "1.0.0";

export type NavItem = { id: Section; label: string; icon: IconName; badge?: number; badgeTone?: "red" | "amber" };
export type Activity = { id: number; text: string; icon: IconName; at: Date; section?: Section };
export type QuickAction = { label: string; icon: IconName; target: Section };
export type NotificationSettings = { tasks: boolean; meetings: boolean; approvals: boolean; delegations: boolean };
export const notificationOptions: { key: keyof NotificationSettings; label: string }[] = [
  { key: "tasks", label: "Công việc" },
  { key: "meetings", label: "Lịch họp" },
  { key: "approvals", label: "Phê duyệt" },
  { key: "delegations", label: "Ủy quyền" },
];

// ═════════════ 1. HEADER ═════════════

export function Header({ session, quickCreate, activity, unread, notificationSettings, onNotificationSettingsChange, onReadAll, navigate, onSwitchOrg, onSignOut, onToggleSidebar, pages }: {
  session: Session;
  quickCreate: QuickAction[];
  activity: Activity[];
  unread: number;
  notificationSettings: NotificationSettings;
  onNotificationSettingsChange: (settings: NotificationSettings) => void;
  onReadAll: () => void;
  navigate: (section: Section, openNew?: boolean) => void;
  onSwitchOrg: (organizationId: string) => void;
  onSignOut: () => void;
  onToggleSidebar: () => void;
  pages: NavItem[];
}) {
  const { me } = useDesk();
  const { language, t } = useLanguage();
  const [menu, setMenu] = useState<"create" | "bell" | "user" | null>(null);

  useEffect(() => {
    if (!menu) return;
    const close = () => setMenu(null);
    const timer = setTimeout(() => window.addEventListener("click", close), 0);
    return () => {
      clearTimeout(timer);
      window.removeEventListener("click", close);
    };
  }, [menu]);

  const go = (section: Section, create = false) => {
    setMenu(null);
    navigate(section, create);
  };

  return (
    <header className="header">
      <button className="icon-btn only-sm" onClick={onToggleSidebar} aria-label={t("Mở menu")}><Icon name="menu" /></button>

      <GlobalSearch pages={pages} navigate={go} />

      <div className="header-right">
        {quickCreate.length > 0 && (
          <div className="dropdown">
            <button className="btn primary pop" onClick={(e) => { e.stopPropagation(); setMenu(menu === "create" ? null : "create"); }} aria-haspopup="menu">
              <Icon name="plus" /><span className="hide-sm">{t("Tạo mới")}</span>
            </button>
            {menu === "create" && (
              <div className="menu right" onClick={(e) => e.stopPropagation()}>
                {quickCreate.map((action) => (
                  <button key={action.label} onClick={() => go(action.target, true)}><Icon name={action.icon} />{action.label}</button>
                ))}
              </div>
            )}
          </div>
        )}

        <div className="dropdown">
          <button className="icon-btn bell" aria-label={`${t("Thông báo")}${unread ? ` (${unread} ${t("mới")})` : ""}`} onClick={(e) => { e.stopPropagation(); setMenu(menu === "bell" ? null : "bell"); onReadAll(); }}>
            <Icon name="bell" size={20} />
            {unread > 0 && <span className="dot">{unread > 9 ? "9+" : unread}</span>}
          </button>
          {menu === "bell" && (
            <div className="menu wide right" onClick={(e) => e.stopPropagation()}>
              <p className="menu-title">{t("Thông báo")}</p>
              {activity.length === 0 ? (
                <p className="menu-empty">{t("Chưa có thông báo mới. Khi có người giao việc, mời họp hoặc gửi đề xuất cho bạn, thông báo sẽ hiện ở đây ngay lập tức.")}</p>
              ) : activity.map((a) => (
                <button key={a.id} onClick={() => a.section && go(a.section)}>
                  <Icon name={a.icon} /><span>{a.text}<small>{a.at.toLocaleTimeString(language === "en" ? "en-US" : "vi-VN", { hour: "2-digit", minute: "2-digit" })}</small></span>
                </button>
              ))}
            </div>
          )}
        </div>

        <button className="icon-btn" onClick={() => go("help")} aria-label={t("Hướng dẫn sử dụng")} title={t("Hướng dẫn sử dụng")}>
          <Icon name="help" size={20} />
        </button>

        <div className="dropdown">
          <button className="user-btn" onClick={(e) => { e.stopPropagation(); setMenu(menu === "user" ? null : "user"); }} aria-haspopup="menu">
            <Avatar name={me.name} />
            <span className="user-text hide-md"><strong>{me.name}</strong><small>{t(me.position || me.roles[0]?.name || "Thành viên")}</small></span>
            <Icon name="chevronDown" size={14} />
          </button>
          {menu === "user" && (
            <div className="menu wide right account-menu" onClick={(e) => e.stopPropagation()}>
              <div className="menu-profile">
                <strong>{me.name}</strong><small>{me.email}</small>
                <small>{t(me.organizationName)}{me.department && ` · ${t(me.department)}`}</small>
                <div className="pills">{me.roles.map((r) => <span key={r.id} className="pill">{t(r.name)}</span>)}</div>
              </div>
              <p className="menu-title">{t("Cài đặt thông báo")}</p>
              <div className="notification-settings">
                {notificationOptions.map(({ key, label }) => (
                  <label key={key} className="notification-setting">
                    <span>{t(label)}</span>
                    <input type="checkbox" checked={notificationSettings[key]}
                      onChange={(event) => onNotificationSettingsChange({ ...notificationSettings, [key]: event.target.checked })} />
                  </label>
                ))}
              </div>
              <button onClick={() => go("settings")}><Icon name="key" />{t("Cài đặt")}</button>
              {session.organizations.length > 1 && (
                <>
                  <p className="menu-title">{t("Chuyển tổ chức")}</p>
                  {session.organizations.map((o) => (
                    <button key={o.id} disabled={o.id === session.organizationId} onClick={() => { setMenu(null); onSwitchOrg(o.id); }}>
                      <Icon name="building" /><span>{t(o.name)}<small>{t(o.department)}</small></span>
                      {o.id === session.organizationId && <Icon name="check" />}
                    </button>
                  ))}
                </>
              )}
              <button className="danger" onClick={onSignOut}><Icon name="logout" />{t("Đăng xuất")}</button>
            </div>
          )}
        </div>
      </div>
    </header>
  );
}

// ── Tìm kiếm toàn cục ──

type SearchData = { meetings: Meeting[]; approvals: Approval[] };

function GlobalSearch({ pages, navigate }: { pages: NavItem[]; navigate: (section: Section) => void }) {
  const { client, people, can, me } = useDesk();
  const { language, t } = useLanguage();
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState(false);
  const [tasks, setTasks] = useState<TaskItem[]>([]);
  const [cache, setCache] = useState<SearchData | null>(null);
  const [selected, setSelected] = useState<{ task?: TaskItem; meeting?: Meeting; approval?: Approval } | null>(null);
  const input = useRef<HTMLInputElement>(null);
  const box = useRef<HTMLDivElement>(null);
  const isGuest = me.kind === "guest";

  useEffect(() => {
    if (!open) return;
    const onClick = (event: MouseEvent) => { if (!box.current?.contains(event.target as Node)) setOpen(false); };
    window.addEventListener("mousedown", onClick);
    return () => window.removeEventListener("mousedown", onClick);
  }, [open]);

  // Lần đầu mở: tải trước lịch họp ±2 tháng và đề xuất để lọc ngay trên trình duyệt.
  const warmUp = () => {
    setOpen(true);
    if (cache) return;
    const from = new Date();
    from.setDate(from.getDate() - 30);
    const to = new Date();
    to.setDate(to.getDate() + 60);
    Promise.all([
      client.get<{ items: Meeting[] }>(`/meetings?from=${from.toISOString()}&to=${to.toISOString()}`).then((r) => r.items).catch(() => [] as Meeting[]),
      isGuest ? Promise.resolve([] as Approval[]) : Promise.all([
        client.get<{ items: Approval[] }>("/approvals?box=inbox").then((r) => r.items).catch(() => [] as Approval[]),
        client.get<{ items: Approval[] }>("/approvals?box=outbox").then((r) => r.items).catch(() => [] as Approval[]),
      ]).then(([a, b]) => [...a, ...b.filter((x) => !a.some((y) => y.id === x.id))]),
    ]).then(([meetings, approvals]) => setCache({ meetings, approvals }));
  };

  // Công việc: tìm trên máy chủ (theo phạm vi quyền), có độ trễ để không gọi API mỗi phím gõ.
  useEffect(() => {
    const q = query.trim();
    if (q.length < 2 || isGuest || !can("tasks.view")) return;
    let alive = true;
    const timer = setTimeout(() => {
      client.get<{ items: TaskItem[] }>(`/tasks?view=all&status=&q=${encodeURIComponent(q)}`)
        .then((r) => alive && setTasks(r.items.slice(0, 5)))
        .catch(() => alive && setTasks([]));
    }, 250);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [query, client, isGuest, can]);

  const q = query.trim().toLowerCase();
  const active = q.length >= 2;
  const match = (text: string) => text.toLowerCase().includes(q);
  const results = active ? {
    pages: pages.filter((p) => match(p.label)),
    tasks,
    meetings: (cache?.meetings ?? []).filter((m) => match(m.title) || match(m.location)).slice(0, 5),
    approvals: (cache?.approvals ?? []).filter((a) => match(a.title) || match(a.requesterName)).slice(0, 5),
    people: people.filter((p) => match(`${p.name} ${p.department} ${p.position}`)).slice(0, 5),
  } : null;
  const total = results ? results.pages.length + results.tasks.length + results.meetings.length + results.approvals.length + results.people.length : 0;

  const pick = (item: { task?: TaskItem; meeting?: Meeting; approval?: Approval }) => {
    setSelected(item);
    setOpen(false);
  };

  return (
    <div className="search-box" ref={box}>
      <form onSubmit={(e: FormEvent) => e.preventDefault()} className="search-field">
        <Icon name="search" size={16} />
        <input ref={input} value={query} onChange={(e) => { setQuery(e.target.value); if (e.target.value.trim().length < 2) setTasks([]); }} onFocus={warmUp}
          onKeyDown={(e) => e.key === "Escape" && (setOpen(false), input.current?.blur())}
          placeholder={t("Tìm công việc, cuộc họp, đề xuất, đồng nghiệp…")} aria-label={t("Tìm kiếm")} />
      </form>
      {open && (
        <div className="search-results">
          {!active ? (
            <div className="search-hint">
              <p><Icon name="info" size={14} /> {t("Gõ ít nhất 2 ký tự. Ví dụ: báo cáo, giao ban, tạm ứng, tên đồng nghiệp.")}</p>
              <div className="search-shortcuts">
                {pages.slice(0, 5).map((p) => <button key={p.id} onClick={() => { setOpen(false); navigate(p.id); }}><Icon name={p.icon} size={14} />{p.label}</button>)}
              </div>
            </div>
          ) : total === 0 ? (
            <p className="menu-empty">{t("Không tìm thấy kết quả cho")} “{query}”. {t("Thử từ khóa ngắn hơn hoặc không dấu.")}</p>
          ) : (
            <>
              <ResultGroup title={t("Trang")} show={results!.pages.length > 0}>
                {results!.pages.map((p) => <button key={p.id} onClick={() => { setOpen(false); navigate(p.id); }}><Icon name={p.icon} /><span>{p.label}<small>{t("Mở trang")}</small></span></button>)}
              </ResultGroup>
              <ResultGroup title={t("Công việc")} show={results!.tasks.length > 0}>
                {results!.tasks.map((task) => <button key={task.id} onClick={() => pick({ task })}><Icon name="tasks" /><span>{task.title}<small>{task.assigneeName} · {t(taskStatusLabels[task.status])} · {relativeDue(task.dueAt, task.status === "done", language)}</small></span></button>)}
              </ResultGroup>
              <ResultGroup title={t("Cuộc họp")} show={results!.meetings.length > 0}>
                {results!.meetings.map((meeting) => <button key={meeting.id} onClick={() => pick({ meeting })}><Icon name="calendar" /><span>{meeting.title}<small>{new Date(meeting.startsAt).toLocaleDateString(language === "en" ? "en-US" : "vi-VN")} {formatTime(meeting.startsAt, language)} · {meeting.location || t("Chưa có địa điểm")}</small></span></button>)}
              </ResultGroup>
              <ResultGroup title={t("Đề xuất")} show={results!.approvals.length > 0}>
                {results!.approvals.map((approval) => <button key={approval.id} onClick={() => pick({ approval })}><Icon name="approval" /><span>{approval.title}<small>{approval.requesterName} · {t(approvalStatusLabels[approval.status])}</small></span></button>)}
              </ResultGroup>
              <ResultGroup title={t("Đồng nghiệp")} show={results!.people.length > 0}>
                {results!.people.map((person) => <div key={person.id} className="search-person"><Avatar name={person.name} size="sm" /><span>{t(person.name)}<small>{t(person.position || "—")} · {t(person.department)}</small></span></div>)}
              </ResultGroup>
            </>
          )}
        </div>
      )}
      {selected?.task && <TaskDetailModal task={selected.task} onClose={() => setSelected(null)} />}
      {selected?.meeting && <MeetingDetailModal meeting={selected.meeting} onClose={() => setSelected(null)} />}
      {selected?.approval && <ApprovalDetailModal approval={selected.approval} onClose={() => setSelected(null)} />}
    </div>
  );
}

function ResultGroup({ title, show, children }: { title: string; show: boolean; children: ReactNode }) {
  if (!show) return null;
  return <div className="result-group"><p className="menu-title">{title}</p>{children}</div>;
}

// ═════════════ 2. SIDEBAR ═════════════

export function Sidebar({ work, admin, current, navigate, open, onClose }: {
  work: NavItem[]; admin: NavItem[]; current: Section; navigate: (section: Section) => void; open: boolean; onClose: () => void;
}) {
  const { me } = useDesk();
  const { t } = useLanguage();
  return (
    <>
      {open && <div className="sidebar-backdrop" onClick={onClose} />}
      <aside className={`sidebar ${open ? "open" : ""}`}>
        <button className="brand" onClick={() => navigate(work[0]?.id ?? "home")} aria-label={t("Về trang đầu")}>
          <span className="brand-mark">E</span><span>executive<b>desk</b></span>
        </button>
        <div className="org-card">
          <span className="org-avatar">{me.organizationName[0]}</span>
          <span className="org-text"><strong>{t(me.organizationName)}</strong><small>{me.department ? t(me.department) : t("Thành viên")}</small></span>
        </div>
        <nav aria-label={t("Điều hướng chính")}>
          <p className="side-label">{t("Làm việc")}</p>
          {work.map((item) => <NavButton key={item.id} item={item} active={current === item.id} onClick={() => navigate(item.id)} />)}
          {admin.length > 0 && <p className="side-label">{t("Quản trị")}</p>}
          {admin.map((item) => <NavButton key={item.id} item={item} active={current === item.id} onClick={() => navigate(item.id)} />)}
        </nav>
      </aside>
    </>
  );
}

function NavButton({ item, active, onClick }: { item: NavItem; active: boolean; onClick: () => void }) {
  return (
    <button className={`nav-item ${active ? "active" : ""}`} onClick={onClick} aria-current={active ? "page" : undefined}>
      <Icon name={item.icon} />
      <span className="nav-label">{item.label}</span>
      {item.badge ? <span className={`nav-badge ${item.badgeTone ?? ""}`}>{item.badge}</span> : null}
    </button>
  );
}

// ═════════════ HOẠT ĐỘNG GẦN ĐÂY ═════════════

export function RecentActivity({ home, activity, navigate }: { home: Home | null; activity: Activity[]; navigate: (section: Section) => void }) {
  const { language, t } = useLanguage();
  // Sự kiện realtime trong phiên + công việc vừa được cập nhật gần đây.
  const updates = home
    ? [...home.myTasks, ...home.followUps]
        .filter((t, i, all) => all.findIndex((x) => x.id === t.id) === i)
        .sort((a, b) => new Date(b.updatedAt).getTime() - new Date(a.updatedAt).getTime())
        .slice(0, Math.max(0, 5 - activity.length))
    : [];
  return (
    <>
      {activity.length === 0 && updates.length === 0 && <p className="panel-empty">{t("Chưa có hoạt động.")}</p>}
      <ul className="feed">
        {activity.slice(0, 5).map((a) => (
          <li key={`a${a.id}`}><button onClick={() => a.section && navigate(a.section)}><span className="feed-dot live" /><span>{a.text}<small>{a.at.toLocaleTimeString(language === "en" ? "en-US" : "vi-VN", { hour: "2-digit", minute: "2-digit" })} · {t("vừa xong")}</small></span></button></li>
        ))}
        {updates.map((task) => (
          <li key={task.id}><button onClick={() => navigate("tasks")}><span className="feed-dot" /><span>{task.title}<small>{task.assigneeName} · {t(taskStatusLabels[task.status])} · {new Date(task.updatedAt).toLocaleString(language === "en" ? "en-US" : "vi-VN", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" })}</small></span></button></li>
        ))}
      </ul>
    </>
  );
}

// ── Trợ lý: trả lời nhanh từ dữ liệu của chính người dùng (chưa kết nối mô hình AI) ──

type ChatLine = { from: "me" | "bot"; text: string; go?: Section };

function answer(question: string, home: Home | null, name: string, language: "vi" | "en"): ChatLine {
  const tr = (vi: string, en: string) => language === "en" ? en : vi;
  if (!home) return { from: "bot", text: tr("Tài khoản khách chỉ xem được lịch họp được mời. Hãy mở mục Lịch họp.", "Guest accounts can only view meetings they are invited to. Open Meetings."), go: "meetings" };
  const q = question.toLowerCase();
  const c = home.counts;
  if (/quá hạn|trễ|overdue|late/.test(q)) {
    const late = home.myTasks.filter((t) => t.overdue);
    const lateFollow = home.followUps.filter((t) => t.overdue);
    if (!late.length && !lateFollow.length) return { from: "bot", text: tr("Không có việc nào quá hạn. Tốt lắm!", "No overdue tasks. Great job!") };
    return { from: "bot", go: "tasks", text: [
      late.length ? tr(`Việc của bạn quá hạn: ${late.map((t) => `“${t.title}”`).join(", ")}.`, `Your overdue tasks: ${late.map((t) => `“${t.title}”`).join(", ")}.`) : "",
      lateFollow.length ? tr(`Việc đã giao bị trễ: ${lateFollow.map((t) => `“${t.title}” (${t.assigneeName})`).join(", ")} – nên nhắc người thực hiện.`, `Overdue assigned tasks: ${lateFollow.map((t) => `“${t.title}” (${t.assigneeName})`).join(", ")}. Consider following up.`) : "",
    ].filter(Boolean).join(" ") };
  }
  if (/họp|lịch|meeting|calendar/.test(q)) {
    if (!home.meetings.length) return { from: "bot", text: tr("Hôm nay bạn không có cuộc họp nào.", "You have no meetings today."), go: "meetings" };
    const meetings = home.meetings.map((m) => `${formatTime(m.startsAt, language)} “${m.title}”${m.location ? tr(` tại ${m.location}`, ` at ${m.location}`) : ""}`).join("; ");
    return { from: "bot", go: "meetings", text: tr(`Hôm nay có ${home.meetings.length} cuộc họp: ${meetings}.`, `You have ${home.meetings.length} meetings today: ${meetings}.`) };
  }
  if (/duyệt|đề xuất|phê|approval|request/.test(q)) {
    if (!home.approvalsWaiting.length) return { from: "bot", text: home.myRequests.length ? tr(`Không có đề xuất chờ bạn duyệt. Bạn có ${home.myRequests.length} đề xuất đang chờ người khác xử lý.`, `No approvals are waiting for you. You have ${home.myRequests.length} requests pending with others.`) : tr("Không có đề xuất nào chờ bạn duyệt.", "You have no pending approvals."), go: "approvals" };
    const approvals = home.approvalsWaiting.map((a) => `“${a.title}” ${tr("của", "from")} ${a.requesterName}`).join(", ");
    return { from: "bot", go: "approvals", text: tr(`Có ${c.approvalsWaiting} đề xuất chờ bạn: ${approvals}.`, `You have ${c.approvalsWaiting} approvals waiting: ${approvals}.`) };
  }
  if (/giao|theo dõi|nhắc|assigned|follow/.test(q)) {
    if (!home.followUps.length) return { from: "bot", text: tr("Bạn chưa giao việc nào đang mở.", "You have no open assigned tasks."), go: "tasks" };
    const next = `“${home.followUps[0].title}” (${home.followUps[0].assigneeName}, ${relativeDue(home.followUps[0].dueAt, false, language)})`;
    return { from: "bot", go: "tasks", text: tr(`Bạn đang theo dõi ${c.followUps} việc đã giao, ${c.overdueFollowUps} việc trễ hạn. Gần hạn nhất: ${next}.`, `You are following ${c.followUps} assigned tasks, ${c.overdueFollowUps} overdue. Next due: ${next}.`) };
  }
  // Mặc định: tóm tắt ngày.
  const parts = [
    tr(`${name}, hôm nay bạn có ${c.openTasks} việc đang mở${c.overdueTasks ? ` (${c.overdueTasks} quá hạn)` : ""}`, `${name}, you have ${c.openTasks} open tasks today${c.overdueTasks ? ` (${c.overdueTasks} overdue)` : ""}`),
    tr(`${c.meetingsToday} cuộc họp`, `${c.meetingsToday} meetings`),
    c.approvalsWaiting ? tr(`${c.approvalsWaiting} đề xuất chờ duyệt`, `${c.approvalsWaiting} pending approvals`) : null,
  ].filter(Boolean);
  const next = home.myTasks[0];
  return { from: "bot", text: `${parts.join(", ")}.${next ? tr(` Nên ưu tiên: “${next.title}” – ${relativeDue(next.dueAt, false, language)}.`, ` Priority: “${next.title}” – ${relativeDue(next.dueAt, false, language)}.`) : ""}` };
}

export function Assistant({ home, navigate }: { home: Home | null; navigate: (section: Section) => void }) {
  const { me } = useDesk();
  const { language, t } = useLanguage();
  const firstName = me.name;
  const initialLine: ChatLine = { from: "bot", text: language === "en" ? `Hello ${firstName}! I can summarize your workday and list overdue tasks, meetings, or pending approvals.` : `Xin chào ${firstName}! Tôi có thể tóm tắt ngày làm việc, liệt kê việc quá hạn, lịch họp hoặc đề xuất chờ duyệt.` };
  const [lines, setLines] = useState<ChatLine[]>([]);
  const [text, setText] = useState("");
  const list = useRef<HTMLDivElement>(null);

  const ask = (question: string) => {
    if (!question.trim()) return;
    setLines((l): ChatLine[] => [...(l.length ? l : [initialLine]), { from: "me" as const, text: question }, answer(question, home, firstName, language)].slice(-12));
    setText("");
    setTimeout(() => list.current?.scrollTo({ top: list.current.scrollHeight, behavior: "smooth" }), 0);
  };

  return (
    <div className="assistant">
      <div className="chat" ref={list}>
        {(lines.length ? lines : [initialLine]).map((line, i) => (
          <div key={i} className={`bubble ${line.from}`}>
            {line.text}
            {line.go && <button className="link" onClick={() => navigate(line.go!)}>Mở trang <Icon name="arrowRight" size={12} /></button>}
          </div>
        ))}
      </div>
      <div className="chips">
        {["Tóm tắt hôm nay", "Việc quá hạn", "Lịch họp hôm nay", "Đề xuất chờ duyệt"].map((s) => <button key={s} onClick={() => ask(t(s))}>{t(s)}</button>)}
      </div>
      <form className="chat-input" onSubmit={(e) => { e.preventDefault(); ask(text); }}>
        <input value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Hỏi về việc, lịch, đề xuất…")} aria-label={t("Câu hỏi cho trợ lý")} />
        <button className="icon-btn" aria-label={t("Gửi")}><Icon name="send" size={16} /></button>
      </form>
      <p className="panel-note">{t("Trợ lý trả lời từ dữ liệu bạn được phép xem; chưa kết nối mô hình AI.")}</p>
    </div>
  );
}

// ═════════════ FOOTER ═════════════

export function Footer() {
  const { language, t } = useLanguage();
  const [status, setStatus] = useState<"checking" | "ok" | "down">("checking");
  const [year] = useState(() => new Date().getFullYear());

  // Kiểm tra máy chủ mỗi 60 giây.
  useEffect(() => {
    let alive = true;
    const check = () => fetch(`${apiUrl}/health`).then((r) => alive && setStatus(r.ok ? "ok" : "down")).catch(() => alive && setStatus("down"));
    check();
    const timer = setInterval(check, 60_000);
    return () => { alive = false; clearInterval(timer); };
  }, []);

  return (
    <footer className="footer">
      <span>© {year} Executive Desk · {language === "en" ? "Version" : "Phiên bản"} {APP_VERSION}</span>
      <span className={`api-status ${status}`}><i />{status === "ok" ? t("Hệ thống hoạt động bình thường") : status === "down" ? t("Mất kết nối máy chủ") : t("Đang kiểm tra…")}</span>
      <span className="hint"><Icon name="help" size={14} /> {t("Hỗ trợ: liên hệ quản trị viên tổ chức")}</span>
    </footer>
  );
}
