"use client";

import { DragEvent, FormEvent, useState } from "react";
import { Project, TaskItem } from "@/lib/api";
import { formatDate, taskStatusLabels, toLocalInput } from "@/lib/format";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { NewTaskModal, TaskDetailModal } from "./tasks";
import { AsyncButton, Card, Empty, ErrorBox, Loading, Modal, PageHeader } from "./ui";
import { useLanguage } from "@/lib/i18n";

const columns: TaskItem["status"][] = ["todo", "in_progress", "blocked", "done"];

export function ProjectsPage() {
  const { client, can, run } = useDesk();
  const { t, language } = useLanguage();
  const [archived, setArchived] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<Project | null>(null);
  const projects = useResource(() => client.get<Project[]>(`/projects?archived=${archived}`), [archived]);
  const selected = projects.data?.find((project) => project.id === selectedId) ?? null;

  async function setArchivedState(project: Project, next: boolean) {
    await run(() => client.patch(`/projects/${project.id}`, { archived: next }),
      next ? t("Đã lưu trữ dự án.") : t("Đã khôi phục dự án."));
  }

  return (
    <>
      {selected ? (
        <ProjectBoard project={selected} onBack={() => setSelectedId(null)} />
      ) : (
        <>
          <PageHeader icon="grid" tone="blue" title="Dự án" description="Nhóm công việc theo dự án và theo dõi tiến độ trên bảng Kanban."
            actions={
              <div className="project-page-actions">
                <label className="archive-filter"><input type="checkbox" checked={archived} onChange={(event) => setArchived(event.target.checked)} />{t("Đã lưu trữ")}</label>
                {can("tasks.create") && <button className="btn primary" onClick={() => setCreating(true)}><Icon name="plus" />{t("Tạo dự án")}</button>}
              </div>
            } />
          {projects.error && <ErrorBox message={projects.error} onRetry={projects.reload} />}
          {projects.loading && !projects.data ? <Loading /> : projects.data?.length ? (
            <div className="project-grid">
              {projects.data.map((project) => (
                <Card key={project.id} className="project-card">
                  <button className="project-open" onClick={() => setSelectedId(project.id)}>
                    <span className="project-card-head"><span className="card-icon tone-blue"><Icon name="grid" /></span><strong>{project.name}</strong></span>
                    <span className="project-description">{project.description || t("Chưa có mô tả.")}</span>
                    <span className="project-meta">{project.department || t("Toàn tổ chức")} · {project.taskCount} {t("công việc")}</span>
                    <span className="project-progress"><i style={{ width: `${project.taskCount ? project.completedCount / project.taskCount * 100 : 0}%` }} /></span>
                    <span className="project-foot">
                      <span>{project.completedCount}/{project.taskCount} {t("hoàn thành")}</span>
                      {project.dueAt && <span>{t("Hạn")} {formatDate(project.dueAt, false, language)}</span>}
                    </span>
                  </button>
                  {(project.canEdit || project.canArchive) && (
                    <div className="project-controls">
                      {project.canEdit && <button className="btn small" onClick={() => setEditing(project)}><Icon name="edit" />{t("Sửa")}</button>}
                      {project.canArchive && (
                        <AsyncButton className="btn small" onClick={() => setArchivedState(project, !project.archived)}>
                          {project.archived ? t("Khôi phục") : t("Lưu trữ")}
                        </AsyncButton>
                      )}
                    </div>
                  )}
                  {editing?.id === project.id && <ProjectForm project={project} onClose={() => setEditing(null)} />}
                </Card>
              ))}
            </div>
          ) : (
            <Empty icon="grid" title={archived ? "Không có dự án đã lưu trữ" : "Chưa có dự án"} description="Tạo dự án để nhóm công việc và theo dõi tiến độ trên Kanban."
              action={can("tasks.create") && !archived ? <button className="btn primary" onClick={() => setCreating(true)}><Icon name="plus" />{t("Tạo dự án")}</button> : undefined} />
          )}
          {creating && <ProjectForm onClose={() => setCreating(false)} />}
        </>
      )}
    </>
  );
}

function ProjectBoard({ project, onBack }: { project: Project; onBack: () => void }) {
  const { client, can, run } = useDesk();
  const { language, t } = useLanguage();
  const [creatingTask, setCreatingTask] = useState(false);
  const [selectedTask, setSelectedTask] = useState<TaskItem | null>(null);
  const [dragging, setDragging] = useState<string | null>(null);
  const tasks = useResource(
    () => client.get<{ items: TaskItem[] }>(`/tasks?view=all&status=&projectId=${encodeURIComponent(project.id)}`),
    [project.id],
  );

  async function moveTask(taskId: string, status: TaskItem["status"]) {
    if (project.archived) return;
    const task = tasks.data?.items.find((item) => item.id === taskId);
    if (!task || !task.canChangeStatus || task.status === status) return;
    await run(() => client.patch(`/tasks/${taskId}`, { status }), t("Đã cập nhật trạng thái."));
  }

  function drop(event: DragEvent<HTMLElement>, status: TaskItem["status"]) {
    event.preventDefault();
    if (dragging) void moveTask(dragging, status);
    setDragging(null);
  }

  return (
    <>
      <PageHeader icon="grid" tone="blue" title={project.name} description={project.description || "Bảng Kanban của dự án."}
        actions={<div className="project-board-actions">
          <button className="btn" onClick={onBack}><Icon name="chevronLeft" />{t("Tất cả dự án")}</button>
          {can("tasks.create") && !project.archived && <button className="btn primary" onClick={() => setCreatingTask(true)}><Icon name="plus" />{t("Thêm công việc")}</button>}
        </div>} />
      <div className="project-board-meta"><span>{project.department || t("Toàn tổ chức")}</span>{project.dueAt && <span>{t("Hạn dự án")}: {formatDate(project.dueAt, false, language)}</span>}</div>
      {tasks.error && <ErrorBox message={tasks.error} onRetry={tasks.reload} />}
      {tasks.loading && !tasks.data ? <Loading /> : (
        <div className="kanban-board">
          {columns.map((status) => {
            const items = tasks.data?.items.filter((task) => task.status === status) ?? [];
            return (
              <section key={status} className={`kanban-column kanban-${status}`} onDragOver={(event) => event.preventDefault()} onDrop={(event) => drop(event, status)}>
                <header><strong>{t(taskStatusLabels[status])}</strong><span>{items.length}</span></header>
                <div className="kanban-items">
                  {items.map((task) => (
                    <article key={task.id} className="kanban-task" draggable={task.canChangeStatus && !project.archived}
                      onDragStart={() => setDragging(task.id)} onDragEnd={() => setDragging(null)}>
                      <button className="kanban-task-open" onClick={() => setSelectedTask(task)}>
                        <strong>{task.title}</strong>
                        <span>{task.assigneeName} · {task.department || t("Chưa phân phòng ban")}</span>
                        {task.dueAt && <small className={task.overdue ? "overdue" : ""}>{t("Hạn")}: {formatDate(task.dueAt, false, language)}</small>}
                        {task.checklist.length > 0 && <small>{task.checklist.filter((item) => item.done).length}/{task.checklist.length} {t("bước")}</small>}
                      </button>
                      {task.canChangeStatus && !project.archived && (
                        <select aria-label={t("Chuyển trạng thái")} value={task.status} onChange={(event) => void moveTask(task.id, event.target.value as TaskItem["status"])}>
                          {columns.map((item) => <option value={item} key={item}>{t(taskStatusLabels[item])}</option>)}
                        </select>
                      )}
                    </article>
                  ))}
                  {items.length === 0 && <p className="kanban-empty">{t("Chưa có công việc")}</p>}
                </div>
              </section>
            );
          })}
        </div>
      )}
      {creatingTask && <NewTaskModal projectId={project.id} onClose={() => setCreatingTask(false)} />}
      {selectedTask && <TaskDetailModal task={selectedTask} onClose={() => setSelectedTask(null)} />}
    </>
  );
}

function ProjectForm({ project, onClose }: { project?: Project; onClose: () => void }) {
  const { client, run, me, people, scope } = useDesk();
  const { t } = useLanguage();
  const [busy, setBusy] = useState(false);
  const canChooseDepartment = scope(project ? "tasks.update" : "tasks.create") === "organization";
  const departments = [...new Set(people.map((person) => person.department).filter(Boolean))].sort();

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const due = String(form.get("dueAt") ?? "");
    setBusy(true);
    const body = {
      name: form.get("name"),
      description: form.get("description"),
      department: canChooseDepartment || !project ? form.get("department") : undefined,
      dueAt: due ? new Date(due).toISOString() : null,
    };
    const result = await run(
      () => project ? client.patch(`/projects/${project.id}`, body) : client.post("/projects", body),
      project ? t("Đã cập nhật dự án.") : t("Đã tạo dự án."),
    );
    setBusy(false);
    if (result !== undefined) onClose();
  }

  return (
    <Modal title={project ? "Sửa dự án" : "Tạo dự án"} eyebrow="DỰ ÁN" icon="grid" onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <label>{t("Tên dự án")}<input name="name" defaultValue={project?.name} required minLength={2} maxLength={120} autoFocus /></label>
        <label>{t("Mô tả")}<textarea name="description" rows={3} maxLength={2000} defaultValue={project?.description} /></label>
        {canChooseDepartment ? (
          <label>{t("Phòng ban")}
            <select name="department" defaultValue={project?.department ?? ""}>
              <option value="">{t("Toàn tổ chức")}</option>
              {departments.map((department) => <option key={department} value={department}>{department}</option>)}
            </select>
          </label>
        ) : <input type="hidden" name="department" value={project?.department ?? me.department} readOnly />}
        <label>{t("Hạn dự án")}<input name="dueAt" type="datetime-local" defaultValue={project?.dueAt ? toLocalInput(new Date(project.dueAt)) : ""} /></label>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang lưu…") : t(project ? "Lưu thay đổi" : "Tạo dự án")}</button>
        </div>
      </form>
    </Modal>
  );
}
