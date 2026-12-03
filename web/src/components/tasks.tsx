"use client";

import { FormEvent, useState } from "react";
import { Project, TaskComment, TaskItem } from "@/lib/api";
import { formatDate, priorityLabels, relativeDue, taskStatusLabels, toLocalInput } from "@/lib/format";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Avatar, Badge, Card, Empty, ErrorBox, Loading, Modal, PageHeader, SearchInput, Tabs } from "./ui";
import { useLanguage } from "@/lib/i18n";
import { AssigneeSuggestions } from "./decisions";

const statusTone = { todo: "gray", in_progress: "blue", blocked: "amber", done: "green" } as const;
const priorityTone = { low: "gray", normal: "gray", high: "amber", urgent: "red" } as const;

export function TaskRow({ task, onOpen, showAssignee = true }: { task: TaskItem; onOpen: (task: TaskItem) => void; showAssignee?: boolean }) {
  const { client, run } = useDesk();
  const { language, t } = useLanguage();
  const done = task.status === "done";
  return (
    <div className={`task-row ${done ? "done" : ""}`}>
      <button
        className={`check ${done ? "checked" : ""}`}
        disabled={!task.canChangeStatus}
        title={t(done ? "Đánh dấu chưa xong" : "Đánh dấu hoàn thành")}
        aria-label={t(done ? "Đánh dấu chưa xong" : "Đánh dấu hoàn thành")}
        onClick={() => run(() => client.patch(`/tasks/${task.id}`, { status: done ? "in_progress" : "done" }), done ? undefined : t("Đã hoàn thành công việc."))}
      >
        {done ? "✓" : ""}
      </button>
      <button className="task-main" onClick={() => onOpen(task)}>
        <strong>{task.title}</strong>
        <span>
          {showAssignee && <>{task.assigneeName} · </>}
          {task.requestedByName && task.requestedBy !== task.assigneeId && <>{t("Giao bởi")} {task.requestedByName} · </>}
          {task.department}
        </span>
      </button>
      <div className="task-meta">
        {task.priority !== "normal" && <Badge tone={priorityTone[task.priority]} icon="flag">{t(priorityLabels[task.priority])}</Badge>}
        {task.status !== "todo" && !done && <Badge tone={statusTone[task.status]}>{t(taskStatusLabels[task.status])}</Badge>}
        <span className={`due ${task.overdue ? "overdue" : ""}`}><Icon name={task.overdue ? "alert" : "clock"} size={13} />{relativeDue(task.dueAt, done, language)}</span>
      </div>
    </div>
  );
}

type TaskView = "mine" | "assigned_by_me" | "all";

export function TasksPage({ openNew }: { openNew: boolean }) {
  const { client, scope, can } = useDesk();
  const { t } = useLanguage();
  const [view, setView] = useState<TaskView>("mine");
  const [status, setStatus] = useState("open");
  const [query, setQuery] = useState("");
  const [dateField, setDateField] = useState<"created" | "due">("created");
  const [createdFrom, setCreatedFrom] = useState("");
  const [createdTo, setCreatedTo] = useState("");
  const [creating, setCreating] = useState(openNew);
  const [selected, setSelected] = useState<TaskItem | null>(null);
  const canSeeTeam = ["department", "organization"].includes(scope("tasks.view"));

  const tasks = useResource(() => {
    const params = new URLSearchParams({ view, status, q: query, dateField });
    if (createdFrom) params.set("from", `${createdFrom}T00:00:00Z`);
    if (createdTo) {
      const exclusiveTo = new Date(`${createdTo}T00:00:00Z`);
      exclusiveTo.setUTCDate(exclusiveTo.getUTCDate() + 1);
      params.set("to", exclusiveTo.toISOString());
    }
    return client.get<{ items: TaskItem[]; canAssignOthers: boolean }>(`/tasks?${params}`);
  }, [view, status, query, dateField, createdFrom, createdTo]);

  const tabs: { id: TaskView; label: string }[] = [
    { id: "mine", label: t("Việc của tôi") },
    { id: "assigned_by_me", label: t("Tôi đã giao") },
    ...(canSeeTeam ? [{ id: "all" as const, label: t(scope("tasks.view") === "organization" ? "Toàn tổ chức" : "Phòng ban") }] : []),
  ];

  return (
    <>
      <PageHeader
        icon="tasks"
        tone="blue"
        title="Công việc"
        description="Nhận việc, cập nhật tiến độ và theo dõi những việc bạn đã giao cho người khác."
        actions={can("tasks.create") && <button className="btn primary" onClick={() => setCreating(true)}><Icon name="plus" /> {t("Việc mới")}</button>}
      />
      <Card>
        <div className="toolbar">
          <Tabs value={view} onChange={setView} items={tabs} />
          <div className="toolbar-right">
            <select value={status} onChange={(e) => setStatus(e.target.value)} aria-label={t("Lọc trạng thái")}>
              <option value="open">{t("Chưa xong")}</option>
              <option value="">{t("Tất cả trạng thái")}</option>
              {Object.entries(taskStatusLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
            </select>
            <SearchInput className="search" label="Tìm theo tên việc…" value={query} onChange={setQuery} />
          </div>
        </div>
        <div className="date-filter">
          <label>{t("Lọc theo")}
            <select value={dateField} onChange={(event) => setDateField(event.target.value as "created" | "due")}>
              <option value="created">{t("Ngày tạo")}</option>
              <option value="due">{t("Hạn hoàn thành")}</option>
            </select>
          </label>
          <label>{t("Từ ngày")}<input type="date" value={createdFrom} onChange={(event) => setCreatedFrom(event.target.value)} /></label>
          <label>{t("Đến ngày")}<input type="date" value={createdTo} onChange={(event) => setCreatedTo(event.target.value)} /></label>
        </div>
        {tasks.error && <ErrorBox message={tasks.error} onRetry={tasks.reload} />}
        {tasks.loading && !tasks.data ? <Loading /> : tasks.data?.items.length ? (
          <div className="list">{tasks.data.items.map((task) => <TaskRow key={task.id} task={task} onOpen={setSelected} showAssignee={view !== "mine"} />)}</div>
        ) : (
          <Empty icon="tasks" title={t(view === "mine" ? "Bạn không có việc nào cần làm" : "Không có công việc phù hợp")} description={t("Thử đổi bộ lọc trạng thái, hoặc bấm “Việc mới” để tạo.")} />
        )}
      </Card>
      {creating && <NewTaskModal onClose={() => setCreating(false)} />}
      {selected && <TaskDetailModal task={selected} onClose={() => setSelected(null)} />}
    </>
  );
}

export function NewTaskModal({ onClose, projectId }: { onClose: () => void; projectId?: string }) {
  const { client, run, me, people, scope } = useDesk();
  const { t } = useLanguage();
  const projects = useResource(() => client.get<Project[]>("/projects"), []);
  const assignScope = scope("tasks.assign");
  const [selectedProjectId, setSelectedProjectId] = useState(projectId ?? "");
  const selectedProject = projects.data?.find((p) => p.id === selectedProjectId);
  // Quản lý / người tạo dự án được giao việc cho thành viên dự án (kể cả khác phòng ban).
  const projectTeam = selectedProject && (selectedProject.managerId === me.id || selectedProject.canEdit)
    ? [...(selectedProject.memberIds ?? []), ...(selectedProject.managerId ? [selectedProject.managerId] : [])]
    : [];
  const canAssign = (assignScope !== "none" && assignScope !== "own") || projectTeam.length > 0;
  const assignable = people.filter((p) =>
    p.id === me.id
    || assignScope === "organization"
    || (assignScope === "department" && p.department === me.department)
    || (assignScope !== "own" && assignScope !== "none" && me.supports.some((x) => x.id === p.id))
    || projectTeam.includes(p.id));
  const [busy, setBusy] = useState(false);
  const [assigneeIds, setAssigneeIds] = useState<string[]>([me.id]);
  const [watcherIds, setWatcherIds] = useState<string[]>([]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const due = String(form.get("dueAt") ?? "");
    setBusy(true);
    const result = await run(() => client.post("/tasks", {
      title: form.get("title"),
      description: form.get("description"),
      assigneeId: canAssign ? assigneeIds[0] : null,
      assigneeIds: canAssign ? assigneeIds : [me.id],
      requestedBy: form.get("requestedBy") || null,
      priority: form.get("priority"),
      dueAt: due ? new Date(due).toISOString() : null,
      projectId: selectedProjectId || null,
      recurrence: form.get("recurrence") || "none",
      watcherIds: watcherIds.filter((id) => !assigneeIds.includes(id)),
    }), t("Đã tạo công việc."));
    setBusy(false);
    if (result !== undefined) onClose();
  }

  const tomorrow = new Date();
  tomorrow.setDate(tomorrow.getDate() + 1);
  tomorrow.setHours(17, 0, 0, 0);

  return (
    <Modal title="Việc mới" eyebrow="CÔNG VIỆC" icon="tasks" onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <label>{t("Tên công việc")}<input name="title" required minLength={2} maxLength={200} autoFocus /><span className="hint">{t("Bắt đầu bằng động từ để rõ việc cần làm: “Gửi…”, “Rà soát…”, “Chuẩn bị…”.")}</span></label>
        <label>{t("Mô tả")}<textarea name="description" rows={3} /></label>
        {projects.data && projects.data.length > 0 && (
          <label>{t("Dự án")}
            <select name="projectId" value={selectedProjectId} onChange={(e) => setSelectedProjectId(e.target.value)}>
              <option value="">{t("Không thuộc dự án")}</option>
              {projects.data.filter((project) => !project.archived).map((project) => (
                <option key={project.id} value={project.id}>{project.name}</option>
              ))}
            </select>
          </label>
        )}
        <div className="grid-2">
          <fieldset className="picker assignee-picker">
            <legend>{t("Người thực hiện")} ({assigneeIds.length})</legend>
            <div className="member-picker">
              {assignable.map((p) => (
                <label key={p.id} className="check-line">
                  <input type="checkbox" checked={assigneeIds.includes(p.id)}
                    disabled={!canAssign || (!assigneeIds.includes(p.id) && assigneeIds.length >= 20)}
                    onChange={(event) => setAssigneeIds((list) => event.target.checked
                      ? list.length < 20 ? [...list, p.id] : list
                      : list.filter((id) => id !== p.id))} />
                  <Avatar name={p.name} size="sm" src={p.avatarUrl} />
                  <span>{p.id === me.id ? `${t("Tôi")} (${p.name})` : p.name}<small className="hint"> {p.department}</small></span>
                </label>
              ))}
            </div>
            {!canAssign && <span className="hint">{t("Bạn chỉ tạo được việc cho chính mình.")}</span>}
            {canAssign && <span className="hint">{t("Chọn tối đa 20 người thực hiện.")}</span>}
            {canAssign && <AssigneeSuggestions selected={assigneeIds} disabled={assigneeIds.length >= 20} onPick={(id) => {
              if (assignable.some((p) => p.id === id)) setAssigneeIds((list) => list.includes(id) || list.length >= 20 ? list : [...list, id]);
            }} />}
          </fieldset>
          <label>{t("Hạn hoàn thành")}<input name="dueAt" type="datetime-local" defaultValue={toLocalInput(tomorrow)} /><span className="hint">{t("Mặc định 17:00 ngày mai.")}</span></label>
        </div>
        <div className="grid-2">
          <label>{t("Mức ưu tiên")}
            <select name="priority" defaultValue="normal">
              {Object.entries(priorityLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
            </select>
          </label>
          <label>{t("Lặp lại")}
            <select name="recurrence" defaultValue="none">
              {Object.entries(recurrenceLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
            </select>
            <span className="hint">{t("Khi hoàn thành, việc kỳ sau được tạo tự động.")}</span>
          </label>
        </div>
        <div className="grid-2">
          {me.supports.length > 0 && (
            <label>{t("Giao thay cho")}
              <select name="requestedBy" defaultValue={me.supports[0].id}>
                <option value="">{t("Chính tôi")}</option>
                {me.supports.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </select>
              <span className="hint">{t("Việc sẽ hiện trong mục “Tôi đã giao” của lãnh đạo.")}</span>
            </label>
          )}
        </div>
        <details className="watchers">
          <summary>{t("Người theo dõi")} {watcherIds.length > 0 && `(${watcherIds.length})`} <span className="hint">— {t("nhận thông báo khi việc thay đổi")}</span></summary>
          <div className="member-picker">
            {people.filter((p) => !assigneeIds.includes(p.id)).map((p) => (
              <label key={p.id} className="check-line">
                <input type="checkbox" checked={watcherIds.includes(p.id)}
                  onChange={(e) => setWatcherIds((list) => e.target.checked ? [...list, p.id] : list.filter((x) => x !== p.id))} />
                <Avatar name={p.name} size="sm" src={p.avatarUrl} />
                <span>{p.id === me.id ? `${t("Tôi")} (${p.name})` : p.name}<small className="hint"> {p.department}</small></span>
              </label>
            ))}
          </div>
        </details>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang lưu…") : t("Tạo việc")}</button>
        </div>
      </form>
    </Modal>
  );
}

export function TaskDetailModal({ task, onClose }: { task: TaskItem; onClose: () => void }) {
  const { client, run, people } = useDesk();
  const { language, t } = useLanguage();
  const [editing, setEditing] = useState(false);
  const projects = useResource(() => client.get<Project[]>("/projects"), []);
  const project = projects.data?.find((item) => item.id === task.projectId);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const due = String(form.get("dueAt") ?? "");
    const result = await run(() => client.patch(`/tasks/${task.id}`, {
      title: form.get("title"),
      description: form.get("description"),
      priority: form.get("priority"),
      dueAt: due ? new Date(due).toISOString() : null,
      projectId: form.get("projectId") || "",
      recurrence: form.get("recurrence") || "none",
    }), t("Đã lưu thay đổi."));
    if (result !== undefined) onClose();
  }

  return (
    <Modal title={task.title} eyebrow="CHI TIẾT CÔNG VIỆC" icon="tasks" onClose={onClose}>
      {editing ? (
        <form className="form" onSubmit={save}>
            <label>{t("Tên công việc")}<input name="title" defaultValue={task.title} required minLength={2} /></label>
            <label>{t("Mô tả")}<textarea name="description" rows={4} defaultValue={task.description} /></label>
          <div className="grid-2">
            <label>{t("Hạn")}<input name="dueAt" type="datetime-local" defaultValue={task.dueAt ? toLocalInput(new Date(task.dueAt)) : ""} /></label>
            <label>{t("Ưu tiên")}
              <select name="priority" defaultValue={task.priority}>
                {Object.entries(priorityLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
              </select>
            </label>
          </div>
          <label>{t("Lặp lại")}
            <select name="recurrence" defaultValue={task.recurrence ?? "none"}>
              {Object.entries(recurrenceLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
            </select>
          </label>
          {projects.data && (
            <label>{t("Dự án")}
              <select name="projectId" defaultValue={task.projectId ?? ""}>
                <option value="">{t("Không thuộc dự án")}</option>
                {projects.data.filter((item) => !item.archived).map((item) => (
                  <option key={item.id} value={item.id}>{item.name}</option>
                ))}
              </select>
            </label>
          )}
          <div className="modal-actions">
            <button type="button" className="btn" onClick={() => setEditing(false)}>{t("Hủy")}</button>
            <button className="btn primary">{t("Lưu")}</button>
          </div>
        </form>
      ) : (
        <>
          <dl className="details">
            <dt>{t("Người thực hiện")}</dt><dd className="task-assignees">
              {task.assignees.map((assignee) => (
                <span key={assignee.id}><Avatar name={assignee.name} size="sm" src={people.find((p) => p.id === assignee.id)?.avatarUrl} /> {assignee.name}</span>
              ))}
            </dd>
            <dt>{t("Người giao")}</dt><dd>{task.requestedByName}{task.createdByName !== task.requestedByName && <span className="hint"> ({t("tạo bởi")} {task.createdByName})</span>}</dd>
            {task.projectId && <><dt>{t("Dự án")}</dt><dd>{project?.name ?? t("Dự án")}</dd></>}
            <dt>{t("Hạn")}</dt><dd className={task.overdue ? "overdue" : ""}>{formatDate(task.dueAt, true, language)} · {relativeDue(task.dueAt, task.status === "done", language)}</dd>
            <dt>{t("Ưu tiên")}</dt><dd>{t(priorityLabels[task.priority])}</dd>
            {task.recurrence && task.recurrence !== "none" && <><dt>{t("Lặp lại")}</dt><dd>{t(recurrenceLabels[task.recurrence])}</dd></>}
          </dl>
          {task.description && <p className="description">{task.description}</p>}
          <TaskChecklist task={task} />
          <div className="status-picker">
            {(Object.keys(taskStatusLabels) as TaskItem["status"][]).map((status) => (
              <button
                key={status}
                className={`chip ${task.status === status ? "active" : ""}`}
                disabled={!task.canChangeStatus || task.status === status}
                onClick={async () => {
                  const result = await run(() => client.patch(`/tasks/${task.id}`, { status }), t("Đã cập nhật trạng thái."));
                  if (result !== undefined) onClose();
                }}
              >
                {t(taskStatusLabels[status])}
              </button>
            ))}
          </div>
          {!task.canChangeStatus && <p className="hint"><Icon name="lock" size={13} /> {t("Bạn chỉ xem được công việc này.")}</p>}
          <TaskComments task={task} />
          <div className="modal-actions">
            {task.canDelete && (
              <AsyncButton className="btn danger" confirm="Xóa công việc này?" onClick={async () => {
                const ok = await run(async () => { await client.del(`/tasks/${task.id}`); return true; }, "Đã xóa công việc.");
                if (ok) onClose();
              }}>{t("Xóa")}</AsyncButton>
            )}
            {task.canEdit && <button className="btn" onClick={() => setEditing(true)}>{t("Sửa")}</button>}
            <button className="btn primary" onClick={onClose}>{t("Đóng")}</button>
          </div>
        </>
      )}
    </Modal>
  );
}

function TaskChecklist({ task }: { task: TaskItem }) {
  const { client, run } = useDesk();
  const { t } = useLanguage();
  const [items, setItems] = useState(task.checklist ?? []);
  const [title, setTitle] = useState("");

  async function addItem(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const result = await run(() => client.post<TaskItem>(`/tasks/${task.id}/checklist`, { title }), t("Đã thêm mục checklist."));
    if (result) {
      setItems(result.checklist);
      setTitle("");
    }
  }

  async function toggleItem(key: string, done: boolean) {
    const result = await run(() => client.patch<TaskItem>(`/tasks/${task.id}/checklist/${key}`, { done }));
    if (result) setItems(result.checklist);
  }

  async function deleteItem(key: string) {
    const result = await run(async () => {
      await client.del(`/tasks/${task.id}/checklist/${key}`);
      return true;
    }, t("Đã xóa mục checklist."));
    if (result) setItems((current) => current.filter((item) => item.key !== key));
  }

  return (
    <section className="task-checklist">
      <div className="checklist-heading">
        <h3>{t("Checklist")}</h3>
        <span>{items.filter((item) => item.done).length}/{items.length}</span>
      </div>
      {items.length > 0 && (
        <div className="checklist-items">
          {items.map((item) => (
            <div className={`checklist-row ${item.done ? "done" : ""}`} key={item.key}>
              <label>
                <input type="checkbox" checked={item.done} disabled={!task.canChangeStatus}
                  onChange={(event) => toggleItem(item.key, event.target.checked)} />
                <span>{item.title}</span>
              </label>
              {task.canEdit && <button className="icon-btn sm" aria-label={t("Xóa mục")} onClick={() => deleteItem(item.key)}><Icon name="trash" size={14} /></button>}
            </div>
          ))}
        </div>
      )}
      {task.canEdit && (
        <form className="checklist-add" onSubmit={addItem}>
          <input value={title} onChange={(event) => setTitle(event.target.value)} maxLength={200} required aria-label={t("Thêm bước cần làm…")} />
          <button className="btn small" disabled={!title.trim()}><Icon name="plus" size={15} />{t("Thêm")}</button>
        </form>
      )}
      {items.length === 0 && !task.canEdit && <p className="hint">{t("Chưa có mục checklist.")}</p>}
    </section>
  );
}

const recurrenceLabels: Record<NonNullable<TaskItem["recurrence"]>, string> = {
  none: "Không lặp",
  daily: "Hằng ngày",
  weekly: "Hằng tuần",
  monthly: "Hằng tháng",
};

/** Bình luận trong công việc: mọi người xem được việc đều trao đổi được; người liên quan nhận thông báo. */
function TaskComments({ task }: { task: TaskItem }) {
  const { client, run, people } = useDesk();
  const { language, t } = useLanguage();
  const comments = useResource(() => client.get<TaskComment[]>(`/tasks/${task.id}/comments`), [task.id]);
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);

  async function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!text.trim()) return;
    setBusy(true);
    const ok = await run(async () => { await client.post(`/tasks/${task.id}/comments`, { body: text }); return true; });
    setBusy(false);
    if (ok) {
      setText("");
      comments.reload();
    }
  }

  return (
    <section className="task-comments">
      <h3>{t("Bình luận")} {comments.data && comments.data.length > 0 && <span className="hint">({comments.data.length})</span>}</h3>
      {comments.error && <ErrorBox message={comments.error} onRetry={comments.reload} />}
      {comments.data && comments.data.length === 0 && <p className="hint">{t("Chưa có bình luận. Trao đổi về công việc ngay tại đây.")}</p>}
      <ul className="comment-list">
        {(comments.data ?? []).map((comment, index) => (
          <li key={comment.id} className="comment">
            <Avatar name={comment.authorName} index={index} size="sm" src={people.find((p) => p.id === comment.authorId)?.avatarUrl} />
            <div>
              <div className="comment-meta"><strong>{comment.authorName}</strong> <span className="hint">{formatDate(comment.createdAt, true, language)}</span>
                {comment.canDelete && (
                  <button type="button" className="link-btn comment-delete" onClick={async () => {
                    const ok = await run(async () => { await client.del(`/tasks/${task.id}/comments/${comment.id}`); return true; });
                    if (ok) comments.reload();
                  }}>{t("Xóa")}</button>
                )}
              </div>
              <p>{comment.body}</p>
            </div>
          </li>
        ))}
      </ul>
      <form className="comment-form" onSubmit={send}>
        <textarea value={text} onChange={(e) => setText(e.target.value)} rows={2} maxLength={2000} placeholder={t("Viết bình luận…")} aria-label={t("Viết bình luận…")} />
        <button className="btn primary small" disabled={busy || !text.trim()}>{busy ? t("Đang gửi…") : t("Gửi")}</button>
      </form>
    </section>
  );
}
