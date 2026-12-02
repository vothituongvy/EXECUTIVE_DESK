"use client";

import { FormEvent, useState } from "react";
import { Approval } from "@/lib/api";
import { approvalStatusLabels, formatDate, formatMoney } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Badge, Card, Empty, ErrorBox, Loading, Modal, Notice, PageHeader, Tabs } from "./ui";

const statusTone = { pending: "amber", approved: "green", rejected: "red", changes_requested: "blue", withdrawn: "gray" } as const;
const historyLabels: Record<string, string> = {
  submitted: "Gửi đề xuất", resubmitted: "Gửi lại", approve: "Duyệt", reject: "Từ chối", request_changes: "Yêu cầu bổ sung", withdrawn: "Rút lại",
};

export function ApprovalRow({ approval, onOpen, perspective }: { approval: Approval; onOpen: (a: Approval) => void; perspective: "inbox" | "outbox" | "all" }) {
  const { t, language } = useLanguage();
  return (
    <button className="approval-row" onClick={() => onOpen(approval)}>
      <span className="approval-main">
        <strong>{approval.title}</strong>
        <span>
          {perspective === "outbox" ? `${t("Gửi")} ${approval.approverName}` : `${t("Từ")} ${approval.requesterName} · ${approval.department}`}
          {approval.isDelegatedToMe && <> · <em>{t("duyệt thay")} {approval.approverName}</em></>}
          {" · "}{formatDate(approval.createdAt, false, language)}
        </span>
      </span>
      {approval.amount != null && <span className="amount">{formatMoney(approval.amount, language)}</span>}
      <Badge tone={statusTone[approval.status]}>{approvalStatusLabels[approval.status]}</Badge>
    </button>
  );
}

type Box = "inbox" | "outbox" | "all";

export function ApprovalsPage({ openNew }: { openNew: boolean }) {
  const { t } = useLanguage();
  const { client, can, me } = useDesk();
  const canApprove = can("approvals.approve") || me.delegatedToMe.some((d) => d.permissions.some((p) => p.startsWith("approvals.")));
  const [box, setBox] = useState<Box>(canApprove ? "inbox" : "outbox");
  const [status, setStatus] = useState(box === "inbox" ? "pending" : "");
  const [creating, setCreating] = useState(openNew);
  const [selected, setSelected] = useState<Approval | null>(null);

  const approvals = useResource(() => client.get<{ items: Approval[]; canSeeAll: boolean }>(`/approvals?box=${box}&status=${status}`), [box, status]);
  const tabs: { id: Box; label: string }[] = [
    ...(canApprove ? [{ id: "inbox" as const, label: "Chờ tôi duyệt" }] : []),
    { id: "outbox", label: "Đề xuất của tôi" },
    ...(approvals.data?.canSeeAll || can("approvals.view", "department") ? [{ id: "all" as const, label: "Tất cả trong phạm vi" }] : []),
  ];

  return (
    <>
      <PageHeader
        icon="approval"
        tone="amber"
        title="Phê duyệt"
        description="Gửi đề xuất (chi phí, tạm ứng, mua sắm…), theo dõi tiến độ và xử lý các đề xuất đang chờ bạn."
        actions={can("approvals.create") && <button className="btn primary" onClick={() => setCreating(true)}><Icon name="send" /> {t("Gửi đề xuất")}</button>}
      />
      {me.delegatedToMe.some((d) => d.permissions.some((p) => p.startsWith("approvals."))) && (
        <Notice tone="teal" icon="key">
          {t("Bạn đang được ủy quyền duyệt thay:")} <strong>{me.delegatedToMe.filter((d) => d.permissions.some((p) => p.startsWith("approvals."))).map((d) => d.grantorName).join(", ")}</strong>.
        </Notice>
      )}
      <Card>
        <div className="toolbar">
          <Tabs value={box} onChange={(b) => { setBox(b); setStatus(b === "inbox" ? "pending" : ""); }} items={tabs} />
          <select value={status} onChange={(e) => setStatus(e.target.value)} aria-label={t("Lọc trạng thái")}>
            <option value="">{t("Mọi trạng thái")}</option>
            {Object.entries(approvalStatusLabels).map(([id, label]) => <option key={id} value={id}>{t(label)}</option>)}
          </select>
        </div>
        {approvals.error && <ErrorBox message={approvals.error} onRetry={approvals.reload} />}
        {approvals.loading && !approvals.data ? <Loading /> : approvals.data?.items.length ? (
          <div className="list">{approvals.data.items.map((a) => <ApprovalRow key={a.id} approval={a} onOpen={setSelected} perspective={box} />)}</div>
        ) : (
          <Empty icon={box === "inbox" ? "check" : "approval"} title={box === "inbox" ? "Không có đề xuất nào chờ bạn" : "Chưa có đề xuất"} description={box === "outbox" ? "Bấm “Gửi đề xuất” để tạo đề xuất đầu tiên." : undefined} />
        )}
      </Card>
      {creating && <NewApprovalModal onClose={() => setCreating(false)} />}
      {selected && <ApprovalDetailModal approval={selected} onClose={() => setSelected(null)} />}
    </>
  );
}

export function NewApprovalModal({ onClose }: { onClose: () => void }) {
  const { t } = useLanguage();
  const { client, run, people, me } = useDesk();
  // Gợi ý người duyệt: người có quyền duyệt, ưu tiên cùng phòng ban.
  const approvers = people
    .filter((p) => p.canApprove && p.id !== me.id)
    .sort((a, b) => Number(b.department === me.department) - Number(a.department === me.department));
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const amount = String(form.get("amount") ?? "").replace(/[^\d]/g, "");
    setBusy(true);
    const result = await run(() => client.post("/approvals", {
      title: form.get("title"),
      description: form.get("description"),
      approverId: form.get("approverId"),
      amount: amount ? Number(amount) : null,
    }), "Đã gửi đề xuất.");
    setBusy(false);
    if (result) onClose();
  }

  return (
    <Modal title="Gửi đề xuất" eyebrow="PHÊ DUYỆT" icon="send" onClose={onClose}>
      <form className="form" onSubmit={submit}>
        <label>{t("Tiêu đề")}<input name="title" required minLength={2} autoFocus placeholder={t("VD: Tạm ứng công tác Hà Nội")} /></label>
        <label>{t("Nội dung")}<textarea name="description" rows={4} placeholder={t("Lý do, phương án, tài liệu kèm theo…")} /></label>
        <div className="grid-2">
          <label>{t("Người duyệt")}
            <select name="approverId" required defaultValue="">
              <option value="" disabled>{t("Chọn người duyệt")}</option>
              {approvers.map((p) => <option key={p.id} value={p.id}>{p.name} · {t(p.position || p.department)}</option>)}
            </select>
          </label>
          <label>{t("Số tiền (nếu có)")}<input name="amount" inputMode="numeric" placeholder={t("VD: 8500000")} /></label>
        </div>
        <Notice icon="info">{t("Danh sách chỉ gồm người có quyền duyệt, ưu tiên cùng phòng ban với bạn. Hệ thống sẽ kiểm tra lại thẩm quyền khi gửi.")}</Notice>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang gửi…") : t("Gửi")}</button>
        </div>
      </form>
    </Modal>
  );
}

export function ApprovalDetailModal({ approval, onClose }: { approval: Approval; onClose: () => void }) {
  const { t, language } = useLanguage();
  const { client, run } = useDesk();
  const [comment, setComment] = useState("");
  const [description, setDescription] = useState(approval.description);

  const decide = async (decision: "approve" | "reject" | "request_changes") => {
    const result = await run(() => client.post(`/approvals/${approval.id}/decision`, { decision, comment }),
      decision === "approve" ? "Đã duyệt." : decision === "reject" ? "Đã từ chối." : "Đã yêu cầu bổ sung.");
    if (result) onClose();
  };

  return (
    <Modal title={approval.title} eyebrow="ĐỀ XUẤT" icon="approval" onClose={onClose} wide>
      <dl className="details">
        <dt>{t("Trạng thái")}</dt><dd><Badge tone={statusTone[approval.status]}>{approvalStatusLabels[approval.status]}</Badge></dd>
        <dt>{t("Người đề xuất")}</dt><dd>{approval.requesterName} · {approval.department}</dd>
        <dt>{t("Người duyệt")}</dt><dd>{approval.approverName}{approval.onBehalf && approval.decidedByName && <span className="hint"> ({t("do")} {approval.decidedByName} {t("duyệt thay")})</span>}</dd>
        {approval.amount != null && <><dt>{t("Số tiền")}</dt><dd className="amount">{formatMoney(approval.amount, language)}</dd></>}
      </dl>
      {approval.canResubmit
        ? <label>{t("Nội dung (chỉnh sửa trước khi gửi lại)")}<textarea rows={4} value={description} onChange={(e) => setDescription(e.target.value)} /></label>
        : approval.description && <p className="description">{approval.description}</p>}
      {approval.decisionComment && <Notice tone="amber" icon="edit"><strong>{t("Ý kiến người duyệt:")}</strong> {approval.decisionComment}</Notice>}

      <ol className="timeline">
        {approval.history.map((h, i) => (
          <li key={i}><strong>{t(historyLabels[h.action] ?? h.action)}</strong> · {h.actorName} · {formatDate(h.at, true, language)}{h.comment && <p>{h.comment}</p>}</li>
        ))}
      </ol>

      {approval.canDecide && (
        <>
          {approval.isDelegatedToMe && <Notice tone="teal" icon="key">{t("Bạn đang duyệt thay")} <strong>{approval.approverName}</strong> {t("theo ủy quyền. Quyết định sẽ được ghi nhận tên bạn.")}</Notice>}
          <label>{t("Ý kiến (bắt buộc khi từ chối hoặc yêu cầu bổ sung)")}<textarea rows={2} value={comment} onChange={(e) => setComment(e.target.value)} /></label>
          <div className="modal-actions">
            <AsyncButton className="btn danger" disabled={!comment.trim()} onClick={() => decide("reject")}>{t("Từ chối")}</AsyncButton>
            <AsyncButton className="btn" disabled={!comment.trim()} onClick={() => decide("request_changes")}>{t("Yêu cầu bổ sung")}</AsyncButton>
            <AsyncButton className="btn primary" onClick={() => decide("approve")}>{t("Duyệt")}</AsyncButton>
          </div>
        </>
      )}
      {(approval.canWithdraw || approval.canResubmit) && (
        <div className="modal-actions">
          {approval.canWithdraw && <AsyncButton className="btn danger" confirm="Rút lại đề xuất này?" onClick={async () => {
            const ok = await run(async () => { await client.post(`/approvals/${approval.id}/withdraw`); return true; }, "Đã rút đề xuất.");
            if (ok) onClose();
          }}>{t("Rút lại")}</AsyncButton>}
          {approval.canResubmit && <AsyncButton onClick={async () => {
            const ok = await run(() => client.post(`/approvals/${approval.id}/resubmit`, { description }), "Đã gửi lại đề xuất.");
            if (ok) onClose();
          }}>{t("Gửi lại")}</AsyncButton>}
        </div>
      )}
      {!approval.canDecide && !approval.canWithdraw && <div className="modal-actions"><button className="btn primary" onClick={onClose}>{t("Đóng")}</button></div>}
    </Modal>
  );
}
