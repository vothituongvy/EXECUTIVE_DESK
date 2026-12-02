"use client";

import { FormEvent, useState } from "react";
import { Delegation } from "@/lib/api";
import { formatDate, toLocalInput } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { describePermission } from "@/lib/permissions";
import { useDesk, useResource } from "./desk-context";
import { Icon, IconName } from "./icons";
import { AsyncButton, Badge, Card, Empty, ErrorBox, Loading, Modal, Notice, PageHeader, Tabs } from "./ui";

const statusInfo = {
  active: { label: "Đang hiệu lực", tone: "green" },
  scheduled: { label: "Sắp hiệu lực", tone: "blue" },
  expired: { label: "Hết hạn", tone: "gray" },
  revoked: { label: "Đã thu hồi", tone: "red" },
} as const;

export function DelegationsPage() {
  const { t, language } = useLanguage();
  const { client, run, me, can } = useDesk();
  const seeAll = can("delegations.view", "organization");
  const [tab, setTab] = useState<"mine" | "all">("mine");
  const [creating, setCreating] = useState(false);
  const delegations = useResource(() => client.get<Delegation[]>("/delegations"), []);
  const options = useResource(() => client.get<string[]>("/delegations/options"), []);

  const items = (delegations.data ?? []).filter((d) => tab === "all" || d.direction !== "other");

  return (
    <>
      <PageHeader
        icon="delegation"
        tone="teal"
        title="Ủy quyền"
        description="Trao quyền tạm thời cho đồng nghiệp khi bạn vắng mặt (công tác, nghỉ phép). Quyền tự hết hạn và có thể thu hồi bất cứ lúc nào."
        actions={me.kind === "member" && <button className="btn primary" disabled={!options.data?.length} onClick={() => setCreating(true)}><Icon name="plus" /> {t("Ủy quyền mới")}</button>}
      />
      {!options.loading && options.data?.length === 0 && me.kind === "member" && (
        <Notice icon="info">{t("Vai trò hiện tại của bạn chưa có quyền nghiệp vụ nào có thể ủy quyền (ví dụ quyền duyệt, giao việc). Bạn vẫn có thể xem các ủy quyền người khác trao cho mình.")}</Notice>
      )}
      <div className="rules">
        {([
          ["shield", "Không vượt quyền", "Chỉ ủy quyền được quyền nghiệp vụ bạn đang có theo vai trò; không ủy quyền quyền quản trị."],
          ["clock", "Tối đa 30 ngày", "Hết hạn tự thu hồi. Bạn có thể thu hồi sớm bất cứ lúc nào."],
          ["lock", "Mất quyền theo người cấp", "Nếu quyền của người cấp bị thu hồi, ủy quyền cũng mất hiệu lực ngay."],
          ["audit", "Ghi nhận rõ ràng", "Mọi thao tác theo ủy quyền đều ghi tên người thực hiện và “duyệt thay”."],
        ] as [IconName, string, string][]).map(([icon, title, text]) => (
          <div key={title}><span className="rule-icon"><Icon name={icon} size={16} /></span><strong>{t(title)}</strong><span>{t(text)}</span></div>
        ))}
      </div>
      <Card>
        {seeAll && <div className="toolbar"><Tabs value={tab} onChange={setTab} items={[{ id: "mine", label: "Liên quan đến tôi" }, { id: "all", label: "Toàn tổ chức" }]} /></div>}
        {delegations.error && <ErrorBox message={delegations.error} onRetry={delegations.reload} />}
        {delegations.loading && !delegations.data ? <Loading /> : items.length === 0 ? <Empty icon="delegation" title="Chưa có ủy quyền" description="Ủy quyền bạn trao đi hoặc nhận được sẽ hiển thị tại đây." /> : (
          <div className="list">
            {items.map((d) => (
              <div key={d.id} className="delegation-row">
                <div>
                  <strong>{d.grantorName} <Icon name="arrowRight" size={14} /> {d.delegateName}</strong>
                  <span>{formatDate(d.startsAt, true, language)} – {formatDate(d.endsAt, true, language)}{d.reason && ` · ${d.reason}`}</span>
                  <div className="perm-tags">{d.permissions.map((p) => <span key={p}>{describePermission(p, t)}</span>)}</div>
                </div>
                <Badge tone={statusInfo[d.status].tone}>{statusInfo[d.status].label}</Badge>
                {d.canRevoke && (
                  <AsyncButton className="btn small danger" confirm="Thu hồi ủy quyền này ngay?" onClick={() => run(async () => { await client.del(`/delegations/${d.id}`); return true; }, "Đã thu hồi ủy quyền.")}>{t("Thu hồi")}</AsyncButton>
                )}
              </div>
            ))}
          </div>
        )}
      </Card>
      {creating && <NewDelegationModal options={options.data ?? []} onClose={() => setCreating(false)} />}
    </>
  );
}

function NewDelegationModal({ options, onClose }: { options: string[]; onClose: () => void }) {
  const { t } = useLanguage();
  const { client, run, people, me } = useDesk();
  const [selected, setSelected] = useState<string[]>([]);
  const start = new Date();
  const end = new Date();
  end.setDate(end.getDate() + 3);
  end.setHours(18, 0, 0, 0);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const ok = await run(() => client.post("/delegations", {
      delegateUserId: form.get("delegateUserId"),
      permissions: selected,
      startsAt: new Date(String(form.get("startsAt"))).toISOString(),
      endsAt: new Date(String(form.get("endsAt"))).toISOString(),
      reason: form.get("reason"),
    }), "Đã tạo ủy quyền.");
    if (ok) onClose();
  }

  return (
    <Modal title="Ủy quyền tạm thời" eyebrow="ỦY QUYỀN" icon="delegation" onClose={onClose} wide>
      <form className="form" onSubmit={submit}>
        <div className="grid-2">
          <label>{t("Người nhận")}
            <select name="delegateUserId" required defaultValue="">
              <option value="" disabled>{t("Chọn người được ủy quyền")}</option>
              {people.filter((p) => p.id !== me.id).map((p) => <option key={p.id} value={p.id}>{p.name} · {t(p.position || p.department)}</option>)}
            </select>
          </label>
          <label>{t("Lý do")}<input name="reason" placeholder={t("VD: Công tác nước ngoài")} maxLength={300} /></label>
        </div>
        <div className="grid-2">
          <label>{t("Từ")}<input name="startsAt" type="datetime-local" required defaultValue={toLocalInput(start)} /></label>
          <label>{t("Đến")}<input name="endsAt" type="datetime-local" required defaultValue={toLocalInput(end)} /></label>
        </div>
        <fieldset className="picker">
          <legend>{t("Quyền được ủy quyền")} ({selected.length})</legend>
          <div className="picker-list">
            {options.map((p) => (
              <label key={p} className="check-line">
                <input type="checkbox" checked={selected.includes(p)} onChange={(e) => setSelected((list) => e.target.checked ? [...list, p] : list.filter((x) => x !== p))} />
                <span>{describePermission(p, t)}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={selected.length === 0}>{t("Xác nhận ủy quyền")}</button>
        </div>
      </form>
    </Modal>
  );
}
