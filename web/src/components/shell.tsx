"use client";

// Khung trang web gồm 4 khu vực:
// 1. Header  – logo, tìm kiếm, thông báo, tài khoản
// 2. Sidebar – điều hướng chức năng
// 3. Main    – nội dung trang
// 4. Footer  – bản quyền, phiên bản, trạng thái hệ thống, liên kết hỗ trợ

import { FormEvent, ReactNode, useEffect, useRef, useState } from "react";
import Image from "next/image";
import { Approval, Home, Meeting, Session, TaskItem } from "@/lib/api";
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
export type Activity = { id: string; text: string; icon: IconName; at: Date; section?: Section; read: boolean };
export type QuickAction = { label: string; icon: IconName; target: Section };

// ═════════════ 1. HEADER ═════════════

export function Header({ session, quickCreate, activity, unread, onRead, onReadAll, navigate, onSwitchOrg, onSignOut, onToggleSidebar, pages }: {
  session: Session;
  quickCreate: QuickAction[];
  activity: Activity[];
  unread: number;
  onRead: (notificationId: string) => void;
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
          <button className="icon-btn bell" aria-label={`${t("Thông báo")}${unread ? ` (${unread} ${t("mới")})` : ""}`} onClick={(e) => { e.stopPropagation(); setMenu(menu === "bell" ? null : "bell"); }}>
            <Icon name="bell" size={20} />
            {unread > 0 && <span className="dot">{unread > 9 ? "9+" : unread}</span>}
          </button>
          {menu === "bell" && (
            <div className="menu wide right" onClick={(e) => e.stopPropagation()}>
              <div className="notification-menu-heading">
                <p className="menu-title">{t("Thông báo")}</p>
                {unread > 0 && <button className="notification-read-all" onClick={onReadAll}>{t("Đánh dấu tất cả đã đọc")}</button>}
              </div>
              {activity.length === 0 ? (
                <p className="menu-empty">{t("Chưa có thông báo mới. Khi có người giao việc, mời họp hoặc gửi đề xuất cho bạn, thông báo sẽ hiện ở đây ngay lập tức.")}</p>
              ) : activity.map((a) => (
                <div key={a.id} className={`notification-item ${a.read ? "read" : "unread"}`}>
                  <button className="notification-open" onClick={() => { if (!a.read) onRead(a.id); if (a.section) go(a.section); }}>
                    <Icon name={a.icon} />
                    <span>{a.text}<small>{a.at.toLocaleTimeString(language === "en" ? "en-US" : "vi-VN", { hour: "2-digit", minute: "2-digit" })}</small></span>
                  </button>
                  {!a.read && (
                    <button className="notification-mark-read" aria-label={t("Đánh dấu đã đọc")} title={t("Đánh dấu đã đọc")} onClick={() => onRead(a.id)}>
                      <Icon name="check" size={16} />
                    </button>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>

        <button className="icon-btn" onClick={() => go("help")} aria-label={t("Hướng dẫn sử dụng")} title={t("Hướng dẫn sử dụng")}>
          <Icon name="help" size={20} />
        </button>

        <div className="dropdown">
          <button className="user-btn" onClick={(e) => { e.stopPropagation(); setMenu(menu === "user" ? null : "user"); }} aria-haspopup="menu">
            <Avatar name={me.name} src={me.avatarUrl} />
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
              <button onClick={() => go("settings")}><Icon name="settings" />{t("Cài đặt")}</button>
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
          aria-label={t("Tìm kiếm")} />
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
                {results!.people.map((person) => <div key={person.id} className="search-person"><Avatar name={person.name} size="sm" src={person.avatarUrl} /><span>{t(person.name)}<small>{t(person.position || "—")} · {t(person.department)}</small></span></div>)}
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
          <span className="brand-mark"><Image src="/executive-desk-mark.png" alt="" width={34} height={34} /></span><span>executive<b>desk</b></span>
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

// ═════════════ FOOTER ═════════════

export function Footer() {
  const { language } = useLanguage();
  const [year] = useState(() => new Date().getFullYear());

  return (
    <footer className="footer">
      <span>© {year} Executive Desk · {language === "en" ? "Version" : "Phiên bản"} {APP_VERSION}</span>
    </footer>
  );
}
