"use client";

import { FormEvent, useMemo, useState } from "react";
import { AuditEntry, Invitation, Member, Overview, Role } from "@/lib/api";
import { auditLabels, formatDate } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { adminModules, adminScopedModules, businessModules, describePermission, moduleActions, moduleLabels, actionLabels, Scope, scopeLabels, scopes } from "@/lib/permissions";
import { useDesk, useResource } from "./desk-context";
import type { Section } from "./home";
import { Icon } from "./icons";
import { AsyncButton, Avatar, Badge, Card, Empty, ErrorBox, Loading, Modal, Notice, PageHeader, StatCard } from "./ui";

// ═════════════ TỔNG QUAN TỔ CHỨC ═════════════

export function OverviewPage({ navigate }: { navigate: (section: Section) => void }) {
  const { t, language } = useLanguage();
  const { client, me } = useDesk();
  const overview = useResource(() => client.get<Overview>("/overview"), []);
  if (overview.loading && !overview.data) return <Loading />;
  if (overview.error || !overview.data) return <ErrorBox message={overview.error ?? "Không tải được dữ liệu."} onRetry={overview.reload} />;
  const o = overview.data;
  const issues = [
    o.membersWithoutRole ? { text: `${o.membersWithoutRole} ${t("thành viên chưa có vai trò – họ chỉ có quyền cơ bản.")}`, go: "members" as const } : null,
    o.pendingInvites ? { text: `${o.pendingInvites} ${t("lời mời chưa được chấp nhận.")}`, go: "members" as const } : null,
    o.suspendedCount ? { text: `${o.suspendedCount} ${t("tài khoản đang bị khóa.")}`, go: "members" as const } : null,
  ].filter((x) => x !== null);

  return (
    <>
      <PageHeader
        icon="grid"
        tone="gray"
        title={`${t("Tổng quan")} ${o.scope === "department" ? `${t("phòng")} ${t(me.department)}` : t(me.organizationName)}`}
        description="Tình trạng thành viên, vai trò và quyền truy cập. Nội dung công việc, phê duyệt của người dùng không hiển thị ở khu vực quản trị."
      />
      <div className="stats">
        <StatCard icon="users" tone="blue" label="Thành viên hoạt động" value={o.memberCount} hint={`${o.guestCount} ${language === "en" ? o.guestCount === 1 ? "guest" : "guests" : "khách"}`} onClick={() => navigate("members")} />
        <StatCard icon="mail" tone="violet" label="Lời mời đang chờ" value={o.pendingInvites} hint="Hết hạn sau 7 ngày" onClick={() => navigate("members")} />
        <StatCard icon="shield" tone="green" label="Vai trò" value={o.roleCount} hint="Gồm vai trò mặc định" onClick={() => navigate("roles")} />
        <StatCard icon="delegation" tone="teal" label="Ủy quyền hiệu lực" value={o.activeDelegations} hint="Tự hết hạn" onClick={() => navigate("delegations")} />
      </div>
      <div className="home-grid">
        <Card icon="alert" tone="amber" title="Cần xử lý">
          {issues.length ? <ul className="issues">{issues.map((i) => <li key={i.text}><span>{i.text}</span><button className="link" onClick={() => navigate(i.go)}>{t("Xem")} →</button></li>)}</ul>
            : <Empty icon="check" title="Mọi thứ đều ổn" description="Không có thành viên thiếu vai trò hay lời mời tồn đọng." />}
        </Card>
        <Card icon="building" tone="blue" title="Thành viên theo phòng ban">
          <div className="bars">
            {o.departments.map((d) => (
              <div key={d.name} className="bar-row">
                <span>{t(d.name)}</span>
                <div><i style={{ width: `${(d.count / Math.max(...o.departments.map((x) => x.count))) * 100}%` }} /></div>
                <strong>{d.count}</strong>
              </div>
            ))}
          </div>
        </Card>
      </div>
    </>
  );
}

// ═════════════ THÀNH VIÊN ═════════════

export function MembersPage() {
  const { t, language } = useLanguage();
  const { client, can, me } = useDesk();
  const [query, setQuery] = useState("");
  const [department, setDepartment] = useState("");
  const [editing, setEditing] = useState<Member | null>(null);
  const [inviting, setInviting] = useState(false);
  const members = useResource(() => client.get<Member[]>("/members"), []);
  const canInvite = can("members.create", "department");
  const invitations = useResource(() => (canInvite ? client.get<Invitation[]>("/invitations") : Promise.resolve([] as Invitation[])), [canInvite]);
  const canManageRoles = can("members.manage", "organization");
  const roles = useResource(() => (canManageRoles || canInvite ? client.get<Role[]>("/roles") : Promise.resolve([] as Role[])), [canManageRoles, canInvite]);

  const departments = useMemo(() => [...new Set((members.data ?? []).map((m) => m.department).filter(Boolean))].sort(), [members.data]);
  const filtered = (members.data ?? []).filter((m) =>
    (!department || m.department === department)
    && `${m.name} ${m.email} ${m.position} ${m.roles.join(" ")}`.toLowerCase().includes(query.toLowerCase()));

  return (
    <>
      <PageHeader
        icon="users"
        tone="blue"
        title="Thành viên"
        description={can("members.view", "organization") ? "Toàn bộ thành viên của tổ chức." : `${t("Thành viên phòng")} ${me.department}.`}
        actions={canInvite && <button className="btn primary" onClick={() => setInviting(true)}><Icon name="mail" /> {t("Mời thành viên")}</button>}
      />
      {invitations.data && invitations.data.length > 0 && (
        <Card icon="mail" tone="violet" title={`${t("Lời mời đang chờ")} (${invitations.data.length})`}>
          <div className="list">
            {invitations.data.map((i) => (
              <div key={i.id} className="invite-row">
                <span><strong>{i.displayName || i.email}</strong> · {i.email} · {i.department || t("Chưa phân phòng")}</span>
                {i.expired ? <Badge tone="red">{t("Hết hạn")}</Badge> : <span className="hint">{t("Hết hạn")} {formatDate(i.expiresAt, false, language)}</span>}
                <AsyncButton className="btn small" onClick={async () => { await client.del(`/invitations/${i.id}`); invitations.reload(); }}>{t("Thu hồi")}</AsyncButton>
              </div>
            ))}
          </div>
        </Card>
      )}
      <Card>
        <div className="toolbar">
          <input className="search" placeholder={t("Tìm tên, email, chức danh, vai trò…")} value={query} onChange={(e) => setQuery(e.target.value)} />
          <select value={department} onChange={(e) => setDepartment(e.target.value)} aria-label={t("Lọc phòng ban")}>
            <option value="">{t("Mọi phòng ban")}</option>
            {departments.map((d) => <option key={d} value={d}>{t(d)}</option>)}
          </select>
        </div>
        {members.error && <ErrorBox message={members.error} onRetry={members.reload} />}
        {members.loading && !members.data ? <Loading /> : (
          <div className="table-wrap">
            <table>
              <thead><tr><th>{t("Thành viên")}</th><th>{t("Phòng ban · Chức danh")}</th><th>{t("Vai trò")}</th><th>{t("Trạng thái")}</th><th /></tr></thead>
              <tbody>
                {filtered.map((m, index) => (
                  <tr key={m.id}>
                    <td><div className="member-cell"><Avatar name={m.name} index={index} /><div><strong>{t(m.name)}{m.id === me.id && ` (${t("bạn")})`}</strong><span>{m.email}</span></div></div></td>
                    <td>{m.department ? t(m.department) : "—"}<br /><span className="hint">{t(m.position)}</span></td>
                    <td><div className="pills">{m.roles.length ? m.roles.map((r) => <span key={r} className="pill">{t(r)}</span>) : <span className="hint">Chưa có vai trò</span>}{m.kind === "guest" && <Badge tone="violet">Khách</Badge>}</div>
                      {m.supports.length > 0 && <span className="hint">{t("Hỗ trợ")}: {m.supports.map((s) => s.name).join(", ")}</span>}</td>
                    <td>{m.status === "active" ? <Badge tone="green" icon="check">{t("Hoạt động")}</Badge> : <Badge tone="amber" icon="lock">{t("Đã khóa")}</Badge>}</td>
                    <td>{(!m.isOwner || me.isOwner) && <button className="btn small" onClick={() => setEditing(m)}><Icon name="edit" size={14} /> {t("Sửa")}</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {filtered.length === 0 && <Empty icon="search" title="Không tìm thấy thành viên" description="Thử từ khóa khác hoặc bỏ lọc phòng ban." />}
          </div>
        )}
      </Card>
      {editing && <EditMemberModal member={editing} roles={roles.data ?? []} departments={departments} members={members.data ?? []} onClose={() => setEditing(null)} />}
      {inviting && <InviteModal roles={roles.data ?? []} departments={departments} onClose={() => setInviting(false)} onDone={invitations.reload} />}
    </>
  );
}

function EditMemberModal({ member, roles, departments, members, onClose }: { member: Member; roles: Role[]; departments: string[]; members: Member[]; onClose: () => void }) {
  const { t } = useLanguage();
  const { client, run, can, me } = useDesk();
  const canManageRoles = can("members.manage", "organization");
  const orgWide = can("members.update", "organization");
  const [roleIds, setRoleIds] = useState(member.roleIds);
  const [supports, setSupports] = useState(member.supports.map((s) => s.id));
  const isSelf = member.id === me.id;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const ok = await run(async () => {
      await client.patch(`/members/${member.id}`, {
        department: form.get("department"),
        position: form.get("position"),
        status: isSelf ? null : form.get("status"),
        supportsUserIds: supports,
      });
      const changed = roleIds.length !== member.roleIds.length || roleIds.some((id) => !member.roleIds.includes(id));
      if (canManageRoles && changed) await client.put(`/members/${member.id}/roles`, { roleIds });
      return true;
    }, "Đã cập nhật thành viên.");
    if (ok) onClose();
  }

  return (
    <Modal title={member.name} eyebrow="THÀNH VIÊN" icon="user" onClose={onClose} wide>
      <form className="form" onSubmit={submit}>
        <div className="grid-3">
          <label>{t("Phòng ban")}
            <input name="department" defaultValue={member.department} list="departments" readOnly={!orgWide} />
            <datalist id="departments">{departments.map((d) => <option key={d} value={d} />)}</datalist>
          </label>
          <label>{t("Chức danh")}<input name="position" defaultValue={member.position} placeholder={t("VD: Trưởng phòng Kinh doanh")} /></label>
          <label>{t("Trạng thái")}
            <select name="status" defaultValue={member.status} disabled={isSelf}>
              <option value="active">{t("Hoạt động")}</option>
              <option value="suspended">{t("Khóa tạm thời")}</option>
            </select>
          </label>
        </div>
        <fieldset className="picker">
          <legend>{t("Vai trò")} {!canManageRoles && <span className="hint">({t("chỉ quản trị tổ chức mới đổi được")})</span>}</legend>
          <div className="role-checks">
            {roles.map((role) => (
              <label key={role.id} className={`check-line ${!role.assignableByMe || isSelf ? "disabled" : ""}`} title={role.assignableByMe ? role.description : "Vai trò có quyền vượt quá quyền của bạn"}>
                <input type="checkbox" disabled={!canManageRoles || !role.assignableByMe || isSelf} checked={roleIds.includes(role.id)}
                  onChange={(e) => setRoleIds((list) => e.target.checked ? [...list, role.id] : list.filter((x) => x !== role.id))} />
                <span>{t(role.name)}</span><small>{t(levelLabel[role.level])}</small>
              </label>
            ))}
          </div>
        </fieldset>
        <fieldset className="picker">
          <legend>{t("Hỗ trợ lãnh đạo")} <span className="hint">({t("dành cho trợ lý, thư ký – được xem lịch và việc của người này")})</span></legend>
          <div className="role-checks">
            {members.filter((m) => m.id !== member.id && m.kind === "member" && m.status === "active").map((m) => (
              <label key={m.id} className="check-line">
                <input type="checkbox" checked={supports.includes(m.id)} onChange={(e) => setSupports((list) => e.target.checked ? [...list, m.id] : list.filter((x) => x !== m.id))} />
                <span>{m.name}</span><small>{m.position}</small>
              </label>
            ))}
          </div>
        </fieldset>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary">{t("Lưu")}</button>
        </div>
      </form>
    </Modal>
  );
}

function InviteModal({ roles, departments, onClose, onDone }: { roles: Role[]; departments: string[]; onClose: () => void; onDone: () => void }) {
  const { t } = useLanguage();
  const { client, run, can, me, toast } = useDesk();
  const orgWide = can("members.create", "organization");
  const [roleIds, setRoleIds] = useState<string[]>(roles.filter((r) => r.key === "employee").map((r) => r.id));
  const [link, setLink] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const result = await run(() => client.post<{ inviteUrl: string }>("/invitations", {
      email: form.get("email"),
      displayName: form.get("displayName"),
      department: orgWide ? form.get("department") : me.department,
      position: form.get("position"),
      kind: form.get("kind"),
      roleIds,
    }), "Đã tạo lời mời.");
    if (result) {
      setLink(result.inviteUrl);
      onDone();
    }
  }

  if (link)
    return (
      <Modal title="Lời mời đã sẵn sàng" eyebrow="MỜI THÀNH VIÊN" icon="mail" onClose={onClose}>
        <p className="muted">{t("Gửi đường dẫn này cho người được mời (hiệu lực 7 ngày, dùng một lần):")}</p>
        <div className="copy-box"><code>{link}</code><button className="btn small" onClick={() => navigator.clipboard.writeText(link).then(() => toast(t("Đã sao chép."), "success"))}><Icon name="copy" size={14} /> {t("Sao chép")}</button></div>
        <div className="modal-actions"><button className="btn primary" onClick={onClose}>{t("Xong")}</button></div>
      </Modal>
    );

  return (
    <Modal title="Mời thành viên" eyebrow="THÀNH VIÊN" icon="mail" onClose={onClose} wide>
      <form className="form" onSubmit={submit}>
        <div className="grid-2">
          <label>{t("Email")}<input name="email" type="email" required autoFocus /></label>
          <label>{t("Họ tên")}<input name="displayName" /></label>
        </div>
        <div className="grid-3">
          <label>{t("Phòng ban")}
            <input name="department" list="invite-departments" defaultValue={me.department} readOnly={!orgWide} />
            <datalist id="invite-departments">{departments.map((d) => <option key={d} value={d} />)}</datalist>
          </label>
          <label>{t("Chức danh")}<input name="position" /></label>
          <label>{t("Loại tài khoản")}
            <select name="kind" defaultValue="member">
              <option value="member">{t("Thành viên nội bộ")}</option>
              <option value="guest">{t("Khách / đối tác")}</option>
            </select>
          </label>
        </div>
        <fieldset className="picker">
          <legend>{t("Vai trò")}</legend>
          <div className="role-checks">
            {roles.filter((r) => r.key !== "owner").map((role) => (
              <label key={role.id} className={`check-line ${role.assignableByMe ? "" : "disabled"}`}>
                <input type="checkbox" disabled={!role.assignableByMe} checked={roleIds.includes(role.id)}
                  onChange={(e) => setRoleIds((list) => e.target.checked ? [...list, role.id] : list.filter((x) => x !== role.id))} />
                <span>{role.name}</span><small>{levelLabel[role.level]}</small>
              </label>
            ))}
          </div>
        </fieldset>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary">{t("Tạo lời mời")}</button>
        </div>
      </form>
    </Modal>
  );
}

// ═════════════ VAI TRÒ & QUYỀN ═════════════

const levelLabel = { organization: "Quản trị tổ chức", department: "Phòng ban", business: "Nghiệp vụ" } as const;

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
          <label>{t("Tên vai trò")}<input name="name" defaultValue={role?.name ?? ""} required minLength={2} maxLength={80} readOnly={role?.isSystem} placeholder={t("VD: Điều phối cuộc họp")} /></label>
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

function auditStyle(action: string): [import("./icons").IconName, "blue" | "green" | "teal" | "violet" | "amber" | "gray"] {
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
