"use client";

import { FormEvent, useState } from "react";
import { DocumentItem, Meeting, TaskItem } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Card, Empty, ErrorBox, Loading, PageHeader } from "./ui";
import { useLanguage } from "@/lib/i18n";

type LinkType = "none" | "task" | "meeting";

export function DocumentsPage() {
  const { client, can, run } = useDesk();
  const { t, language } = useLanguage();
  const [query, setQuery] = useState("");
  const documents = useResource(
    () => client.get<DocumentItem[]>(`/documents?q=${encodeURIComponent(query)}`),
    [query],
  );
  const choices = useResource(async () => {
    const [tasks, meetings] = await Promise.all([
      can("tasks.view")
        ? client.get<{ items: TaskItem[] }>("/tasks?view=all&status=").then((result) => result.items)
        : Promise.resolve([] as TaskItem[]),
      can("meetings.view")
        ? client.get<{ items: Meeting[] }>(`/meetings?from=${new Date(Date.now() - 45 * 86_400_000).toISOString()}&to=${new Date(Date.now() + 45 * 86_400_000).toISOString()}`)
          .then((result) => result.items)
        : Promise.resolve([] as Meeting[]),
    ]);
    return { tasks, meetings };
  }, [can("tasks.view"), can("meetings.view")]);

  async function download(document: DocumentItem) {
    await run(async () => {
      const blob = await client.download(`/documents/${document.id}/download`);
      const url = URL.createObjectURL(blob);
      const anchor = window.document.createElement("a");
      anchor.href = url;
      anchor.download = document.fileName;
      anchor.click();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
      return true;
    }, t("Đã tải tài liệu xuống."));
  }

  return (
    <>
      <PageHeader icon="book" tone="blue" title="Trung tâm tài liệu" description="Tải lên, tìm kiếm và mở tài liệu gắn với công việc hoặc cuộc họp."
        actions={can("documents.create") && <span className="badge">{t("Tối đa 8 MB mỗi tệp")}</span>} />
      {choices.error && <ErrorBox message={choices.error} onRetry={choices.reload} />}
      {can("documents.create") && (
        <UploadDocumentForm tasks={choices.data?.tasks ?? []} meetings={choices.data?.meetings ?? []} />
      )}
      <Card title="Tài liệu" icon="book" tone="blue">
        <div className="document-toolbar">
          <label className="document-search">{t("Tìm tài liệu")}<input type="search" value={query} onChange={(event) => setQuery(event.target.value)} placeholder={t("Tên tài liệu hoặc tên tệp…")} /></label>
          <span className="hint">{documents.data?.length ?? 0} {t("tài liệu")}</span>
        </div>
        {documents.error && <ErrorBox message={documents.error} onRetry={documents.reload} />}
        {documents.loading && !documents.data ? <Loading /> : documents.data?.length ? (
          <div className="document-list">
            {documents.data.map((document) => (
              <article className="document-row" key={document.id}>
                <span className="document-icon"><Icon name="book" /></span>
                <div className="document-details">
                  <strong>{document.title}</strong>
                  <span>{document.fileName} · {formatBytes(document.size)} · {t("Tải lên bởi")} {document.uploadedByName} · {formatDate(document.createdAt, false, language)}</span>
                  {(document.taskTitle || document.meetingTitle) && (
                    <small><Icon name={document.taskTitle ? "tasks" : "calendar"} size={13} /> {document.taskTitle ?? document.meetingTitle}</small>
                  )}
                </div>
                <div className="document-actions">
                  <button className="btn small" onClick={() => void download(document)}><Icon name="download" />{t("Tải xuống")}</button>
                  {document.canDelete && (
                    <AsyncButton className="icon-btn sm" confirm="Xóa tài liệu này?" onClick={() => run(async () => {
                      await client.del(`/documents/${document.id}`);
                      return true;
                    }, t("Đã xóa tài liệu."))}>
                      <Icon name="trash" size={15} />
                    </AsyncButton>
                  )}
                </div>
              </article>
            ))}
          </div>
        ) : (
          <Empty icon="book" title={query ? "Không tìm thấy tài liệu" : "Chưa có tài liệu"} description="Tải lên biên bản, biểu mẫu hoặc tệp làm việc để cả nhóm dễ tìm lại." />
        )}
      </Card>
    </>
  );
}

function UploadDocumentForm({ tasks, meetings }: { tasks: TaskItem[]; meetings: Meeting[] }) {
  const { client, run } = useDesk();
  const { t } = useLanguage();
  const [linkType, setLinkType] = useState<LinkType>("none");
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const formElement = event.currentTarget;
    const form = new FormData(formElement);
    const file = form.get("file");
    if (!(file instanceof File) || file.size === 0) return;
    const body = new FormData();
    body.set("file", file);
    body.set("title", String(form.get("title") ?? ""));
    if (linkType === "task") body.set("taskId", String(form.get("taskId") ?? ""));
    if (linkType === "meeting") body.set("meetingId", String(form.get("meetingId") ?? ""));
    setBusy(true);
    const result = await run(() => client.upload("/documents", body), t("Đã tải tài liệu lên."));
    setBusy(false);
    if (result !== undefined) formElement.reset();
  }

  return (
    <Card title="Tải tài liệu lên" subtitle="Nhận PDF, Word, Excel, PowerPoint, TXT, PNG và JPG; tối đa 8 MB." icon="plus" tone="teal" className="document-upload">
      <form className="form" onSubmit={submit}>
        <div className="grid-2">
          <label>{t("Tên hiển thị")}<input name="title" maxLength={150} placeholder={t("Ví dụ: Biên bản họp tháng 12")} /></label>
          <label>{t("Tệp")}<input name="file" type="file" accept=".pdf,.docx,.xlsx,.pptx,.txt,.png,.jpg,.jpeg" required /></label>
        </div>
        <div className="grid-2">
          <label>
            {t("Gắn với")}
            <select value={linkType} onChange={(event) => setLinkType(event.target.value as LinkType)}>
              <option value="none">{t("Không gắn")}</option>
              <option value="task">{t("Công việc")}</option>
              <option value="meeting">{t("Cuộc họp")}</option>
            </select>
          </label>
          {linkType === "task" && (
            <label>{t("Chọn công việc")}
              <select name="taskId" required defaultValue="">
                <option value="" disabled>{t("Chọn công việc")}</option>
                {tasks.map((task) => <option key={task.id} value={task.id}>{task.title}</option>)}
              </select>
            </label>
          )}
          {linkType === "meeting" && (
            <label>{t("Chọn cuộc họp")}
              <select name="meetingId" required defaultValue="">
                <option value="" disabled>{t("Chọn cuộc họp")}</option>
                {meetings.map((meeting) => <option key={meeting.id} value={meeting.id}>{meeting.title}</option>)}
              </select>
            </label>
          )}
        </div>
        <div className="document-upload-actions">
          <span className="hint">{t("Tài liệu sẽ chỉ hiện với người có quyền xem trong phạm vi liên quan.")}</span>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang tải lên…") : t("Tải lên")}</button>
        </div>
      </form>
    </Card>
  );
}

function formatBytes(bytes: number) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
