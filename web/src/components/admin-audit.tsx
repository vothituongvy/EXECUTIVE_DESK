"use client";

import { useState } from "react";
import { AuditEntry } from "@/lib/api";
import { auditLabels, formatDate } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import { Icon, IconName } from "./icons";
import { Card, Empty, ErrorBox, Loading, PageHeader } from "./ui";

// ═════════════ NHẬT KÝ ═════════════

export function AuditPage() {
  const { t, language } = useLanguage();
  const { client } = useDesk();
  const [filter, setFilter] = useState("");
  const logs = useResource(() => client.get<AuditEntry[]>("/audit-logs"), []);
  const items = (logs.data ?? []).filter((l) => !filter || l.action.startsWith(filter));
  return (
    <>
      <PageHeader
        icon="audit"
        tone="gray"
        title="Nhật ký hoạt động"
        description="200 sự kiện gần nhất: ai đã làm gì, với ai, lúc nào. Nhật ký chỉ đọc, không thể sửa hoặc xóa."
      />
      <Card>
        <div className="toolbar">
          <select value={filter} onChange={(e) => setFilter(e.target.value)} aria-label={t("Lọc loại sự kiện")}>
            <option value="">{t("Mọi sự kiện")}</option>
            <option value="member">{t("Thành viên")}</option>
            <option value="role">{t("Vai trò")}</option>
            <option value="delegation">{t("Ủy quyền")}</option>
            <option value="invitation">{t("Lời mời")}</option>
            <option value="approval">{t("Phê duyệt")}</option>
            <option value="task">{t("Công việc")}</option>
            <option value="meeting">{t("Cuộc họp")}</option>
          </select>
        </div>
        {logs.error && <ErrorBox message={logs.error} onRetry={logs.reload} />}
        {logs.loading && !logs.data ? <Loading /> : items.length === 0 ? <Empty icon="audit" title="Chưa có sự kiện" /> : (
          <div className="list">
            {items.map((l) => (
              <div key={l.id} className="audit-row">
                <span className={`audit-icon tone-${auditStyle(l.action)[1]}`}><Icon name={auditStyle(l.action)[0]} size={15} /></span>
                <div><strong>{t(auditLabels[l.action] ?? l.action)}</strong><span>{l.actorName}{l.targetName && ` → ${l.targetName}`}{l.details && ` · ${l.details}`}</span></div>
                <time>{formatDate(l.createdAt, true, language)}</time>
              </div>
            ))}
          </div>
        )}
      </Card>
    </>
  );
}

function auditStyle(action: string): [IconName, "blue" | "green" | "teal" | "violet" | "amber" | "gray"] {
  const prefix = action.split(".")[0];
  switch (prefix) {
    case "member": return ["users", "blue"];
    case "role": return ["shield", "green"];
    case "delegation": return ["delegation", "teal"];
    case "invitation": return ["mail", "violet"];
    case "approval": return ["approval", "amber"];
    case "task": return ["tasks", "blue"];
    case "meeting": return ["calendar", "violet"];
    default: return ["audit", "gray"];
  }
}
