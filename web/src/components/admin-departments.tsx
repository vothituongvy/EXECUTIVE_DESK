"use client";

import { FormEvent, useState } from "react";
import { Department, DepartmentList, Member } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Badge, Card, Empty, ErrorBox, Loading, Modal, PageHeader, SearchInput } from "./ui";

// ═════════════ PHÒNG BAN ═════════════

export function DepartmentsPage() {
  const { t, language } = useLanguage();
  const { client, run } = useDesk();
  const [query, setQuery] = useState("");
  const [editing, setEditing] = useState<Department | "new" | null>(null);
  const list = useResource(() => client.get<DepartmentList>("/departments"), []);
  const members = useResource(() => client.get<Member[]>("/members"), []);

  const departments = (list.data?.departments ?? [])
    .filter((d) => `${d.name} ${d.description} ${d.managerName ?? ""}`.toLowerCase().includes(query.toLowerCase()));

  return (
    <>
      <PageHeader
        icon="building"
        tone="blue"
        title="Phòng ban"
        description="Tạo và quản lý phòng ban của tổ chức; gán thành viên vào phòng ban ở trang Thành viên."
        actions={list.data?.canCreate && <button className="btn primary" onClick={() => setEditing("new")}><Icon name="plus" /> {t("Tạo phòng ban")}</button>}
      />
      <Card>
        <div className="toolbar">
          <SearchInput className="search" label="Tìm phòng ban…" value={query} onChange={setQuery} />
          <span className="hint">{list.data?.departments.length ?? 0} {t("phòng ban")}</span>
        </div>
        {list.error && <ErrorBox message={list.error} onRetry={list.reload} />}
        {list.loading && !list.data ? <Loading /> : (
          <div className="table-wrap">
            <table>
              <thead><tr><th>{t("Phòng ban")}</th><th>{t("Trưởng phòng")}</th><th>{t("Thành viên")}</th><th>{t("Ngày tạo")}</th><th /></tr></thead>
              <tbody>
                {departments.map((d) => (
                  <tr key={d.id ?? `unsaved:${d.name}`}>
                    <td>
                      <strong>{d.name}</strong>
                      {d.id === null && <> <Badge tone="amber">{t("Chưa lưu")}</Badge></>}
                      {d.description && <><br /><span className="hint">{d.description}</span></>}
                    </td>
                    <td>{d.managerName ?? <span className="hint">—</span>}</td>
                    <td>{d.memberCount}</td>
                    <td>{d.createdAt ? formatDate(d.createdAt, false, language) : <span className="hint">—</span>}</td>
                    <td>
                      <div className="row-actions">
                        {d.id === null
                          ? list.data?.canCreate && (
                            <AsyncButton className="btn small" onClick={async () => {
                              const ok = await run(async () => { await client.post("/departments", { name: d.name }); return true; }, "Đã lưu phòng ban.");
                              if (ok) list.reload();
                            }}>{t("Lưu thành phòng ban")}</AsyncButton>
                          )
                          : <>
                            {list.data?.canUpdate && <button className="btn small" onClick={() => setEditing(d)}><Icon name="edit" size={14} /> {t("Sửa")}</button>}
                            {list.data?.canDelete && (
                              <AsyncButton className="btn small danger" confirm={`${t("Xóa phòng ban")} “${d.name}”?`} onClick={async () => {
                                const ok = await run(async () => { await client.del(`/departments/${d.id}`); return true; }, "Đã xóa phòng ban.");
                                if (ok) list.reload();
                              }}>{t("Xóa")}</AsyncButton>
                            )}
                          </>}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {departments.length === 0 && (
              <Empty icon="building" title={query ? "Không tìm thấy phòng ban" : "Chưa có phòng ban"}
                description="Tạo phòng ban rồi gán thành viên vào phòng ban ở trang Thành viên." />
            )}
          </div>
        )}
      </Card>
      {editing && (
        <DepartmentModal
          department={editing === "new" ? null : editing}
          members={(members.data ?? []).filter((m) => m.status === "active")}
          onClose={() => setEditing(null)}
          onSaved={() => { setEditing(null); list.reload(); }}
        />
      )}
    </>
  );
}

function DepartmentModal({ department, members, onClose, onSaved }: {
  department: Department | null;
  members: Member[];
  onClose: () => void;
  onSaved: () => void;
}) {
  const { t } = useLanguage();
  const { client, run } = useDesk();
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const body = {
      name: String(form.get("name") ?? ""),
      description: String(form.get("description") ?? ""),
      managerId: String(form.get("managerId") ?? ""),
    };
    setBusy(true);
    try {
      const ok = await run(async () => {
        if (department?.id) await client.patch(`/departments/${department.id}`, body);
        else await client.post("/departments", body);
        return true;
      }, department ? "Đã cập nhật phòng ban." : "Đã tạo phòng ban.");
      if (ok) onSaved();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={department ? department.name : t("Tạo phòng ban")} eyebrow="PHÒNG BAN" icon="building" onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <label>{t("Tên phòng ban")}<input name="name" defaultValue={department?.name ?? ""} required minLength={2} maxLength={80} autoFocus /></label>
        {department && <p className="hint">{t("Đổi tên sẽ cập nhật tên phòng ban cho mọi thành viên, công việc, dự án, lịch họp, đề xuất và tài liệu đang thuộc phòng ban này.")}</p>}
        <label>{t("Mô tả")}<textarea name="description" defaultValue={department?.description ?? ""} maxLength={300} rows={3} /></label>
        <label>{t("Trưởng phòng")}
          <select name="managerId" defaultValue={department?.managerId ?? ""}>
            <option value="">{t("Chưa chọn")}</option>
            {members.map((m) => <option key={m.id} value={m.id}>{m.name} · {m.email}</option>)}
          </select>
        </label>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang lưu…") : department ? t("Lưu thay đổi") : t("Tạo phòng ban")}</button>
        </div>
      </form>
    </Modal>
  );
}
