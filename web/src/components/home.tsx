"use client";

import { useState } from "react";
import { Approval, Home, Meeting, TaskItem } from "@/lib/api";
import { formatTime, greeting, priorityLabels, relativeDue } from "@/lib/format";
import { ApprovalDetailModal, ApprovalRow } from "./approvals";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { MeetingDetailModal, MeetingRow } from "./meetings";
import { Assistant } from "./assistant";
import { Activity, RecentActivity } from "./shell";
import { TaskDetailModal, TaskRow } from "./tasks";
import { Card, Empty, ErrorBox, Loading, Notice } from "./ui";
import { useLanguage } from "@/lib/i18n";

export type Section = "home" | "assistant" | "tasks" | "projects" | "documents" | "reports" | "meetings" | "approvals" | "delegations" | "overview" | "members" | "departments" | "roles" | "audit" | "settings" | "help";

export function HomePage({ navigate, activity }: { navigate: (section: Section, openNew?: boolean) => void; activity: Activity[] }) {
  const { client, me, can, run } = useDesk();
  const { language, t } = useLanguage();
  const [task, setTask] = useState<TaskItem | null>(null);
  const [meeting, setMeeting] = useState<Meeting | null>(null);
  const [approval, setApproval] = useState<Approval | null>(null);

  const start = new Date();
  start.setHours(0, 0, 0, 0);
  const end = new Date(start);
  end.setDate(end.getDate() + 1);
  const home = useResource(() => client.get<Home>(`/home?from=${start.toISOString()}&to=${end.toISOString()}`), []);

  if (home.loading && !home.data) return <Loading text={t("Đang chuẩn bị ngày làm việc của bạn…")} />;
  if (home.error && !home.data) return <ErrorBox message={home.error} onRetry={home.reload} />;
  const data = home.data!;
  const c = data.counts;
  const canApprove = can("approvals.approve") || c.approvalsWaiting > 0;
  const priorities = data.myTasks.slice(0, 3);
  const onTime = c.followUps - c.overdueFollowUps;

  const summary = [
    c.overdueTasks ? (language === "en" ? `${c.overdueTasks} overdue tasks` : `${c.overdueTasks} việc quá hạn`) : null,
    c.dueToday ? (language === "en" ? `${c.dueToday} tasks due` : `${c.dueToday} việc đến hạn`) : null,
    c.meetingsToday ? (language === "en" ? `${c.meetingsToday} meetings` : `${c.meetingsToday} cuộc họp`) : null,
    c.approvalsWaiting ? (language === "en" ? `${c.approvalsWaiting} pending approvals` : `${c.approvalsWaiting} đề xuất chờ duyệt`) : null,
  ].filter(Boolean);

  return (
    <>
      {/* Lời chào */}
      <section className="hero">
        <div>
          <p className="hero-date">{new Date().toLocaleDateString(language === "en" ? "en-US" : "vi-VN", { weekday: "long", day: "numeric", month: "long" })}</p>
          <h1>{t(greeting())}, {me.name}.</h1>
          <p className="hero-sub">
            {summary.length ? (language === "en" ? <>Today you have {summary.join(", ")}.</> : <>Hôm nay bạn có {summary.join(", ")}.</>) : t("Hôm nay chưa có việc gấp. Một ngày tốt để xử lý việc tồn đọng.")}
          </p>
        </div>
        <div className="hero-actions">
          {can("approvals.create") && <button className="btn" onClick={() => navigate("approvals", true)}><Icon name="send" /> {t("Gửi đề xuất")}</button>}
          {can("tasks.create") && <button className="btn primary pop lg" onClick={() => navigate("tasks", true)}><Icon name="plus" /> {t("Giao việc mới")}</button>}
        </div>
      </section>

      {data.supporting.length > 0 && (
        <Notice tone="violet" icon="user">{t("Bạn đang hỗ trợ")} <strong>{data.supporting.map((s) => s.name).join(", ")}</strong> – {t("lịch và việc của họ được hiển thị cùng của bạn.")}</Notice>
      )}
      {me.delegatedToMe.length > 0 && (
        <Notice tone="teal" icon="key">
          {t("Bạn đang được")} <strong>{me.delegatedToMe.map((d) => d.grantorName).join(", ")}</strong> {t("ủy quyền tạm thời.")}{" "}
          <button className="link" onClick={() => navigate("delegations")}>{t("Xem chi tiết")}</button>
        </Notice>
      )}

      <div className="home-main">
      {/* Chỉ số */}
      <div className="kpis">
        <button className="kpi" onClick={() => navigate("tasks")}>
          <span>{t("Việc đang mở")}</span>
          <strong>{c.openTasks}</strong>
          <small className={c.overdueTasks ? "bad" : ""}>{c.overdueTasks ? (language === "en" ? `${c.overdueTasks} overdue tasks` : `${c.overdueTasks} việc quá hạn`) : t("Không có việc quá hạn")}</small>
        </button>
        <button className="kpi" onClick={() => navigate("meetings")}>
          <span>{t("Họp hôm nay")}</span>
          <strong>{c.meetingsToday}<em> {t("cuộc")}</em></strong>
          <small>{data.meetings[0] ? `${t("Tiếp theo lúc")} ${formatTime(data.meetings[0].startsAt, language)}` : t("Lịch trống")}</small>
        </button>
        {canApprove && (
          <button className="kpi" onClick={() => navigate("approvals")}>
            <span>{t("Chờ tôi duyệt")}</span>
            <strong>{c.approvalsWaiting}</strong>
            <small className={c.approvalsWaiting ? "warn" : ""}>{c.approvalsWaiting ? t("Cần xử lý") : t("Đã xử lý hết")}</small>
          </button>
        )}
        <button className="kpi" onClick={() => navigate("tasks")}>
          <span>{t("Việc đã giao đi")}</span>
          <strong>{onTime}<em>/{c.followUps}</em></strong>
          <small className={c.overdueFollowUps ? "bad" : ""}>{c.overdueFollowUps ? (language === "en" ? `${c.overdueFollowUps} overdue — follow up` : `${c.overdueFollowUps} việc trễ – nên nhắc`) : t("Đúng tiến độ")}</small>
        </button>
      </div>

      {/* Ưu tiên hôm nay */}
      {!me.kind || me.kind === "member" ? (
        <section className="focus-card">
          <div className="focus-head">
            <div className="focus-count">
              <strong>{priorities.length}</strong>
              <span>{t("việc ưu tiên")}</span>
            </div>
            <div className="focus-progress">
              <div className="focus-title">
                <strong>{t("Ưu tiên hôm nay")}</strong>
                {c.followUps > 0 && <span className="hint">{t("Việc đã giao đúng hạn")}: {onTime}/{c.followUps}</span>}
              </div>
              <div className="bar"><i style={{ width: `${c.followUps ? (onTime / c.followUps) * 100 : 100}%` }} /></div>
              <p className="hint">{t("Hoàn thành những việc gấp nhất trước. Bấm vòng tròn để đánh dấu xong.")}</p>
            </div>
          </div>
          {priorities.length === 0 ? (
            <Empty icon="check" title={t("Không còn việc nào đang mở")} description={t("Bạn đã hoàn thành hết. Có thể giao việc mới hoặc rà soát việc đã giao.")} />
          ) : (
            <div className="quests">
              {priorities.map((task) => (
                <div key={task.id} className={`quest ${task.overdue ? "late" : ""}`}>
                  <button className="check" disabled={!task.canChangeStatus} aria-label={t("Đánh dấu hoàn thành")}
                    onClick={() => run(() => client.patch(`/tasks/${task.id}`, { status: "done" }), t("Đã hoàn thành công việc."))} />
                  <button className="quest-body" onClick={() => setTask(task)}>
                    <strong>{task.title}</strong>
                    <span>{relativeDue(task.dueAt, false, language)}{task.priority !== "normal" && ` · ${t(priorityLabels[task.priority])}`}{task.requestedByName && task.requestedBy !== me.id && ` · ${t("từ")} ${task.requestedByName}`}</span>
                  </button>
                </div>
              ))}
            </div>
          )}
          {c.openTasks > priorities.length && (
            <p className="focus-foot">{t("Còn")} {c.openTasks - priorities.length} {t("việc khác.")} <button className="link" onClick={() => navigate("tasks")}>{t("Xem tất cả")} <Icon name="arrowRight" size={13} /></button></p>
          )}
        </section>
      ) : null}

      <div className="home-grid">
        {canApprove && (
          <Card icon="approval" tone="amber" title={t("Chờ tôi duyệt")}
            action={<button className="link" onClick={() => navigate("approvals")}>{t("Tất cả")} <Icon name="arrowRight" size={14} /></button>}>
            {data.approvalsWaiting.length ? <div className="list">{data.approvalsWaiting.map((a) => <ApprovalRow key={a.id} approval={a} onOpen={setApproval} perspective="inbox" />)}</div>
              : <Empty icon="check" title={t("Không có đề xuất chờ duyệt")} />}
          </Card>
        )}
        <Card icon="calendar" tone="violet" title={t("Lịch hôm nay")}
          action={<button className="link" onClick={() => navigate("meetings")}>{t("Lịch tuần")} <Icon name="arrowRight" size={14} /></button>}>
          {data.meetings.length ? <div className="list">{data.meetings.map((m) => <MeetingRow key={m.id} meeting={m} onOpen={setMeeting} />)}</div>
            : <Empty icon="calendar" title={t("Hôm nay không có cuộc họp")} />}
        </Card>
        <Card icon="send" tone="teal" title={t("Việc đã giao – cần theo dõi")} subtitle={t("Việc bạn (hoặc lãnh đạo bạn hỗ trợ) giao cho người khác")}>
          {data.followUps.length ? <div className="list">{data.followUps.map((t) => <TaskRow key={t.id} task={t} onOpen={setTask} />)}</div>
            : <Empty icon="send" title={t("Chưa giao việc nào")} description={t("Bấm “Giao việc mới” và chọn người thực hiện.")} />}
        </Card>
        {data.myRequests.length > 0 && (
          <Card icon="flag" tone="gray" title={t("Đề xuất của tôi đang xử lý")}>
            <div className="list">{data.myRequests.map((a) => <ApprovalRow key={a.id} approval={a} onOpen={setApproval} perspective="outbox" />)}</div>
          </Card>
        )}
        <Card icon="activity" tone="blue" title={t("Hoạt động gần đây")}>
          <RecentActivity home={data} activity={activity} navigate={navigate} />
        </Card>
      </div>
      </div>

      {task && <TaskDetailModal task={task} onClose={() => setTask(null)} />}
      {meeting && <MeetingDetailModal meeting={meeting} onClose={() => setMeeting(null)} />}
      {approval && <ApprovalDetailModal approval={approval} onClose={() => setApproval(null)} />}
    </>
  );
}

export function AssistantPage() {
  const { t } = useLanguage();
  return (
    <>
      <div className="page-title-row">
        <div className="page-title">
          <span className="page-icon tone-gray"><Icon name="bot" /></span>
          <div><h1>{t("Trợ lý nội bộ")}</h1><p>{t("Tóm tắt việc, lịch họp, đề xuất của bạn và hướng dẫn dùng Executive Desk.")}</p></div>
        </div>
        <span className="badge"><Icon name="lock" size={13} /> {t("Chạy nội bộ")}</span>
      </div>
      <Card icon="bot" tone="gray" title={t("Hỏi trợ lý")}>
        <Assistant />
      </Card>
    </>
  );
}
