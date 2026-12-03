"use client";

import { FormEvent, useMemo, useState } from "react";
import { DepartmentList, Invitation, Member, Role } from "@/lib/api";
import { formatDate } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { levelLabel } from "./admin-constants";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Avatar, Badge, Card, Empty, ErrorBox, Loading, Modal, PageHeader, SearchInput } from "./ui";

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

  const official = useResource(() => client.get<DepartmentList>("/departments").catch(() => null), []);
  const departments = useMemo(() => [...new Set([
    ...(official.data?.departments ?? []).map((d) => d.name),
    ...(members.data ?? []).map((m) => m.department),
  ].filter(Boolean))].sort(), [members.data, official.data]);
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
          <SearchInput className="search" label="Tìm tên, email, chức danh, vai trò…" value={query} onChange={setQuery} />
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
                    <td><div className="member-cell"><Avatar name={m.name} index={index} src={m.avatarUrl} /><div><strong>{t(m.name)}{m.id === me.id && ` (${t("bạn")})`}</strong><span>{m.email}</span></div></div></td>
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
          <label>{t("Chức danh")}<input name="position" defaultValue={member.position} /></label>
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
        {canManageRoles && !isSelf && <ResetPasswordBox member={member} />}
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary">{t("Lưu")}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Quản trị viên đặt lại mật khẩu: tạo mật khẩu tạm (hiện một lần), người dùng phải đổi khi đăng nhập. */
function ResetPasswordBox({ member }: { member: Member }) {
  const { t } = useLanguage();
  const { client, run, toast } = useDesk();
  const [result, setResult] = useState<{ temporaryPassword: string; emailed: boolean } | null>(null);

  return (
    <fieldset className="picker reset-password-box">
      <legend>{t("Mật khẩu")}</legend>
      {result ? (
        <>
          <p className="hint">{result.emailed ? t("Đã gửi mật khẩu tạm qua email cho thành viên. Mật khẩu tạm (chỉ hiện một lần):") : t("Gửi mật khẩu tạm này cho thành viên qua kênh an toàn (chỉ hiện một lần):")}</p>
          <div className="copy-box"><code>{result.temporaryPassword}</code>
            <button type="button" className="btn small" onClick={() => navigator.clipboard.writeText(result.temporaryPassword).then(() => toast(t("Đã sao chép."), "success"))}><Icon name="copy" size={14} /> {t("Sao chép")}</button>
          </div>
        </>
      ) : (
        <div className="reset-password-row">
          <span className="hint">{t("Thành viên quên mật khẩu hoặc mất điện thoại xác thực 2 lớp? Tạo mật khẩu tạm; mọi phiên đăng nhập của họ sẽ bị đăng xuất.")}</span>
          <AsyncButton className="btn small" confirm={`${t("Đặt lại mật khẩu cho")} ${member.name}?`} onClick={async () => {
            const data = await run(() => client.post<{ temporaryPassword: string; emailed: boolean }>(`/members/${member.id}/reset-password`, {}), "Đã đặt lại mật khẩu.");
            if (data) setResult(data);
          }}>{t("Đặt lại mật khẩu")}</AsyncButton>
        </div>
      )}
    </fieldset>
  );
}

function InviteModal({ roles, departments, onClose, onDone }: { roles: Role[]; departments: string[]; onClose: () => void; onDone: () => void }) {
  const { t } = useLanguage();
  const { client, run, can, me, toast } = useDesk();
  const orgWide = can("members.create", "organization");
  const [roleIds, setRoleIds] = useState<string[]>(roles.filter((r) => r.key === "employee").map((r) => r.id));
  const [link, setLink] = useState("");
  const [sentTo, setSentTo] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const result = await run(() => client.post<{ inviteUrl: string; email: string; emailSent?: boolean }>("/invitations", {
      email: form.get("email"),
      displayName: form.get("displayName"),
      department: orgWide ? form.get("department") : me.department,
      position: form.get("position"),
      kind: form.get("kind"),
      roleIds,
    }), "Đã tạo lời mời.");
    if (result) {
      setLink(result.inviteUrl);
      setSentTo(result.emailSent ? result.email : "");
      onDone();
    }
  }

  if (link)
    return (
      <Modal title="Lời mời đã sẵn sàng" eyebrow="MỜI THÀNH VIÊN" icon="mail" onClose={onClose}>
        {sentTo
          ? <p className="muted"><Icon name="check" size={14} /> {t("Đã gửi email mời tới")} <strong>{sentTo}</strong>. {t("Bạn vẫn có thể sao chép đường dẫn dưới đây để gửi qua kênh khác (hiệu lực 7 ngày, dùng một lần):")}</p>
          : <p className="muted">{t("Gửi đường dẫn này cho người được mời (hiệu lực 7 ngày, dùng một lần):")}</p>}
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
