"use client";

import { FormEvent, useState } from "react";
import { Role } from "@/lib/api";
import { useLanguage } from "@/lib/i18n";
import { adminModules, adminScopedModules, businessModules, describePermission, moduleActions, moduleLabels, actionLabels, Scope, scopeLabels, scopes } from "@/lib/permissions";
import { levelLabel } from "./admin-constants";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Badge, ErrorBox, Loading, Modal, Notice, PageHeader } from "./ui";

// ═════════════ VAI TRÒ & QUYỀN ═════════════



export function RolesPage() {
  const { t, language } = useLanguage();
  const { client, run, can } = useDesk();
  const roles = useResource(() => client.get<Role[]>("/roles"), []);
  const [editing, setEditing] = useState<Role | "new" | null>(null);
  const canManage = can("roles.manage", "organization");

  const groups = (["organization", "department", "business"] as const).map((level) => ({ level, items: (roles.data ?? []).filter((r) => r.level === level) }));

  return (
    <>
      <PageHeader
        icon="shield"
        tone="green"
        title="Vai trò & quyền"
        description="Vai trò quyết định mỗi người được xem và làm gì. Một người có thể giữ nhiều vai trò."
        actions={canManage && <button className="btn primary" onClick={() => setEditing("new")}><Icon name="plus" /> {t("Vai trò tùy chỉnh")}</button>}
      />
      {roles.error && <ErrorBox message={roles.error} onRetry={roles.reload} />}
      {roles.loading && !roles.data ? <Loading /> : groups.map((group) => group.items.length > 0 && (
        <section key={group.level} className="role-group">
          <h3>{t(levelLabel[group.level])}</h3>
          <div className="roles-grid">
            {group.items.map((role) => (
              <article key={role.id} className="card role-card">
                <div className="role-card-top">
                  <strong>{t(role.name)}</strong>
                  {role.isSystem ? <Badge>{t("Mặc định")}</Badge> : <Badge tone="violet">{t("Tùy chỉnh")}</Badge>}
                </div>
                <p>{t(role.description || "Chưa có mô tả.")}</p>
                <div className="perm-tags">
                  {role.permissions.slice(0, 5).map((p) => <span key={p}>{describePermission(p, t)}</span>)}
                  {role.permissions.length > 5 && <span>+{role.permissions.length - 5} {t("quyền khác")}</span>}
                </div>
                <div className="role-card-footer">
                  <span className="meta-line"><Icon name="users" size={13} />{role.memberCount} {language === "en" ? role.memberCount === 1 ? "person" : "people" : "người"}</span>
                  {canManage && role.key !== "owner" && (
                    <span className="actions">
                      <button className="btn small" disabled={!role.assignableByMe} onClick={() => setEditing(role)}>{t("Sửa quyền")}</button>
                      {!role.isSystem && <AsyncButton className="btn small danger" confirm={`${t("Xóa vai trò")} “${role.name}”?`}
                        onClick={() => run(async () => { await client.del(`/roles/${role.id}`); return true; }, "Đã xóa vai trò.")}>{t("Xóa")}</AsyncButton>}
                    </span>
                  )}
                </div>
              </article>
            ))}
          </div>
        </section>
      ))}
      {editing && <RoleEditor role={editing === "new" ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function toMatrix(permissions: string[]) {
  const matrix: Record<string, Scope> = {};
  for (const raw of permissions) {
    if (raw.startsWith("!")) continue;
    const [key, scope = "organization"] = raw.split(":");
    matrix[key] = scope as Scope;
  }
  return matrix;
}

function RoleEditor({ role, onClose }: { role: Role | null; onClose: () => void }) {
  const { t } = useLanguage();
  const { client, run } = useDesk();
  const [matrix, setMatrix] = useState<Record<string, Scope>>(toMatrix(role?.permissions ?? []));
  const denies = (role?.permissions ?? []).filter((p) => p.startsWith("!"));
  const [showAdmin, setShowAdmin] = useState((role?.permissions ?? []).some((p) => adminModules.includes(p.replace("!", "").split(".")[0])));

  const permissions = [
    ...Object.entries(matrix).map(([key, scope]) => (scope === "organization" ? key : `${key}:${scope}`)),
    ...denies,
  ];

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const body = { name: form.get("name"), description: form.get("description"), permissions };
    const ok = await run(() => (role ? client.put(`/roles/${role.id}`, body) : client.post("/roles", body)), role ? "Đã cập nhật vai trò." : "Đã tạo vai trò.");
    if (ok) onClose();
  }

  const renderModule = (module: string) => (
    <tr key={module}>
      <th scope="row">{t(moduleLabels[module])}</th>
      {moduleActions[module].map((action) => {
        const key = `${module}.${action}`;
        const value = matrix[key] ?? "";
        const options = adminScopedModules.has(module) ? (["organization"] as Scope[]) : [...scopes];
        return (
          <td key={action}>
            <label className={`cell ${value ? "on" : ""}`}>
              <span>{t(actionLabels[action])}</span>
              <select value={value} onChange={(e) => setMatrix((m) => {
                const next = { ...m };
                if (e.target.value) next[key] = e.target.value as Scope;
                else delete next[key];
                return next;
              })}>
                <option value="">—</option>
                {options.map((s) => <option key={s} value={s}>{t(scopeLabels[s])}</option>)}
              </select>
            </label>
          </td>
        );
      })}
    </tr>
  );

  return (
    <Modal title={role ? `${t("Sửa vai trò")}: ${role.name}` : "Vai trò tùy chỉnh"} eyebrow="VAI TRÒ & QUYỀN" icon="shield" onClose={onClose} wide>
      <form className="form" onSubmit={submit}>
        <div className="grid-2">
          <label>{t("Tên vai trò")}<input name="name" defaultValue={role?.name ?? ""} required minLength={2} maxLength={80} readOnly={role?.isSystem} /></label>
          <label>{t("Mô tả")}<input name="description" defaultValue={role?.description ?? ""} maxLength={500} /></label>
        </div>
        <Notice icon="info">{t("Mỗi ô là một hành động. Chọn phạm vi:")} <b>{t("Của tôi")}</b> ({t("do mình tạo")}) · <b>{t("Liên quan")}</b> ({t("được giao/mời, hoặc của lãnh đạo mình hỗ trợ")}) · <b>{t("Phòng ban")}</b> · <b>{t("Toàn tổ chức")}</b>. {t("Ô màu xanh là quyền đang bật. Bạn chỉ cấp được quyền nằm trong phạm vi quyền của mình.")}</Notice>
        <div className="matrix-wrap">
          <table className="matrix"><tbody>{businessModules.map(renderModule)}</tbody></table>
          <button type="button" className="link" onClick={() => setShowAdmin((v) => !v)}>{showAdmin ? t("Ẩn") : t("Hiện")} {t("quyền quản trị (thành viên, vai trò, nhật ký…)")}</button>
          {showAdmin && <table className="matrix admin"><tbody>{adminModules.map(renderModule)}</tbody></table>}
        </div>
        {denies.length > 0 && <p className="hint">{t("Quyền bị cấm được giữ nguyên:")} {denies.map((permission) => describePermission(permission, t)).join(", ")}</p>}
        <div className="modal-actions">
          <span className="hint">{permissions.length} {t("quyền")}</span>
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={permissions.length === 0}>{t("Lưu vai trò")}</button>
        </div>
      </form>
    </Modal>
  );
}
