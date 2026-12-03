"use client";

import { FormEvent, useMemo, useState } from "react";
import {
  apiUrl, ApprovalInsights, DecisionCriterion, DecisionDetail, DecisionOption, DecisionSummary, RiskReport, WorkloadItem,
} from "@/lib/api";
import { formatDate, formatMoney } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Badge, Card, Empty, ErrorBox, Loading, Modal, Notice, PageHeader, StatCard, Tabs, Tone } from "./ui";

type DecisionTab = "risks" | "workload" | "matrix";

const riskTone: Record<string, Tone> = { "Cao": "red", "Trung bình": "amber", "Thấp": "gray" };
const loadTone: Record<string, Tone> = { "Quá tải": "red", "Bận": "amber", "Rảnh": "green" };

// ═════════════ TRANG HỖ TRỢ QUYẾT ĐỊNH ═════════════

export function DecisionsPage() {
  const [tab, setTab] = useState<DecisionTab>("risks");
  return (
    <>
      <PageHeader icon="sparkles" tone="violet" title="Hỗ trợ quyết định"
        description="Phân tích từ dữ liệu thật của tổ chức: rủi ro trễ hạn, khối lượng công việc và so sánh phương án. Mọi gợi ý đều kèm lý do; quyết định cuối cùng thuộc về bạn." />
      <div className="decision-tabs">
      <Tabs value={tab} onChange={setTab} items={[
        { id: "risks", label: "Rủi ro & ưu tiên" },
        { id: "workload", label: "Khối lượng & giao việc" },
        { id: "matrix", label: "So sánh phương án" },
      ]} />
      </div>
      {tab === "risks" && <RisksTab />}
      {tab === "workload" && <WorkloadTab />}
      {tab === "matrix" && <MatrixTab />}
    </>
  );
}

// ───────── Rủi ro & ưu tiên ─────────

function RisksTab() {
  const { client } = useDesk();
  const { t, language } = useLanguage();
  const report = useResource(() => client.get<RiskReport>("/decisions/risks"), []);
  if (report.loading && !report.data) return <Loading />;
  if (report.error || !report.data) return <ErrorBox message={report.error ?? "Không tải được dữ liệu."} onRetry={report.reload} />;
  const r = report.data;

  return (
    <>
      <div className="stats">
        <StatCard icon="tasks" tone="blue" label="Việc đang mở" value={r.openTasks} hint="Trong phạm vi bạn xem" />
        <StatCard icon="alert" tone="red" label="Trễ hạn" value={r.overdue} bad={r.overdue > 0} />
        <StatCard icon="clock" tone="amber" label="Đến hạn trong 48 giờ" value={r.dueSoon} />
        <StatCard icon="flag" tone="violet" label="Rủi ro cao" value={r.highRisk} hint={`${r.blocked} ${t("việc bị chặn")}`} bad={r.highRisk > 0} />
      </div>
      <div className="decision-grid">
        <Card icon="alert" tone="red" title="Việc cần chú ý trước" subtitle="Xếp theo điểm rủi ro (0–100)">
          {r.tasks.length === 0 ? <Empty icon="check" title="Chưa thấy việc nào có nguy cơ đáng kể" /> : (
            <ul className="risk-list">
              {r.tasks.map((item) => (
                <li key={item.taskId}>
                  <div className="risk-head">
                    <Badge tone={riskTone[item.level]}>{t(item.level)} · {item.score}</Badge>
                    <strong>{item.title}</strong>
                  </div>
                  <span className="hint">{item.assigneeName}{item.department && ` · ${item.department}`}{item.dueAt && ` · ${t("hạn")} ${formatDate(item.dueAt, true, language)}`}</span>
                  <span className="risk-reasons">{item.reasons.join(" · ")}</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
        <div className="decision-side">
          <Card icon="grid" tone="amber" title="Dự án đáng lo">
            {r.projects.length === 0 ? <p className="hint">{t("Không có dự án nào có việc trễ, bị chặn hoặc sắp đến hạn.")}</p> : (
              <ul className="risk-list compact">
                {r.projects.map((p) => (
                  <li key={p.projectId}>
                    <div className="risk-head"><strong>{p.name}</strong><span className="hint">{p.open} {t("việc mở")}</span></div>
                    <span className="risk-reasons">{p.overdue} {t("trễ")} · {p.blocked} {t("bị chặn")} · {p.dueSoon} {t("đến hạn trong 3 ngày")}</span>
                  </li>
                ))}
              </ul>
            )}
          </Card>
          <Card icon="users" tone="blue" title="Khối lượng theo người">
            {r.workload.length === 0 ? <p className="hint">{t("Chưa có dữ liệu.")}</p> : <WorkloadBars items={r.workload} />}
          </Card>
        </div>
      </div>
    </>
  );
}

function WorkloadBars({ items }: { items: WorkloadItem[] }) {
  const { t } = useLanguage();
  const max = Math.max(1, ...items.map((x) => x.load));
  return (
    <div className="workload-bars">
      {items.map((x) => (
        <div key={x.userId} className="workload-bar" title={x.reasons.join(" · ")}>
          <span className="workload-name">{x.name}</span>
          <div><i className={`tone-${loadTone[x.level]}`} style={{ width: `${Math.max(4, (x.load / max) * 100)}%` }} /></div>
          <Badge tone={loadTone[x.level]}>{t(x.level)}</Badge>
        </div>
      ))}
    </div>
  );
}

// ───────── Khối lượng & giao việc ─────────

function WorkloadTab() {
  const { client, people } = useDesk();
  const { t } = useLanguage();
  const [department, setDepartment] = useState("");
  const departments = useMemo(() => [...new Set(people.map((p) => p.department).filter(Boolean))].sort(), [people]);
  const list = useResource(
    () => client.get<WorkloadItem[]>(`/decisions/assignees${department ? `?department=${encodeURIComponent(department)}` : ""}`),
    [department]);

  return (
    <Card icon="users" tone="blue" title="Ai phù hợp nhận việc mới?"
      subtitle="Điểm phù hợp tính từ số việc đang mở, việc trễ, việc sắp đến hạn, việc ưu tiên cao và tỉ lệ hoàn thành đúng hạn 90 ngày.">
      <div className="toolbar">
        <select value={department} onChange={(e) => setDepartment(e.target.value)} aria-label={t("Lọc phòng ban")}>
          <option value="">{t("Mọi phòng ban")}</option>
          {departments.map((d) => <option key={d} value={d}>{d}</option>)}
        </select>
        <span className="hint">{t("Chỉ gồm những người bạn được phép giao việc.")}</span>
      </div>
      {list.error ? (
        <div className="workload-error">
          <ErrorBox
            message={list.error === "Failed to fetch" ? "Không kết nối được máy chủ API." : list.error}
            onRetry={list.reload}
          />
          {list.error === "Failed to fetch" && (
            <p className="hint">
              {t("Kiểm tra API đang chạy, địa chỉ API và quyền CORS cho trang web này.")} <code>{apiUrl}</code>
            </p>
          )}
        </div>
      ) : list.loading ? <Loading /> : (
        <div className="table-wrap">
          <table>
            <thead><tr><th>{t("Thành viên")}</th><th>{t("Mở / Trễ / Sắp hạn")}</th><th>{t("Đúng hạn 90 ngày")}</th><th>{t("Mức tải")}</th><th>{t("Phù hợp")}</th></tr></thead>
            <tbody>
              {(list.data ?? []).map((x) => (
                <tr key={x.userId} title={x.reasons.join(" · ")}>
                  <td><strong>{x.name}</strong><br /><span className="hint">{x.department}{x.position && ` · ${x.position}`}</span></td>
                  <td>{x.open} / <span className={x.overdue ? "overdue" : ""}>{x.overdue}</span> / {x.dueSoon}</td>
                  <td>{x.onTimeRate == null ? <span className="hint">{t("Chưa đủ dữ liệu")}</span> : `${Math.round(x.onTimeRate * 100)}%`}</td>
                  <td><Badge tone={loadTone[x.level]}>{t(x.level)}</Badge></td>
                  <td><div className="suitability"><div><i style={{ width: `${x.suitability}%` }} /></div><span>{x.suitability}</span></div></td>
                </tr>
              ))}
            </tbody>
          </table>
          {(list.data ?? []).length === 0 && <Empty icon="users" title="Không có thành viên trong phạm vi giao việc của bạn" />}
        </div>
      )}
    </Card>
  );
}

/** Gợi ý người nhận ngay trong form tạo việc: bấm để chọn. */
export function AssigneeSuggestions({ onPick, selected, disabled = false }: {
  onPick: (userId: string) => void;
  selected: string | string[];
  disabled?: boolean;
}) {
  const { client } = useDesk();
  const { t } = useLanguage();
  const list = useResource(() => client.get<WorkloadItem[]>("/decisions/assignees"), []);
  const top = (list.data ?? []).slice(0, 3);
  if (top.length <= 1) return null;
  return (
    <div className="assignee-suggestions">
      <span className="hint"><Icon name="sparkles" size={13} /> {t("Gợi ý người nhận (theo khối lượng hiện tại):")}</span>
      <div className="assignee-chips">
        {top.map((x) => (
          <button type="button" key={x.userId} disabled={disabled}
            className={`chip ${(Array.isArray(selected) ? selected.includes(x.userId) : selected === x.userId) ? "active" : ""}`} onClick={() => onPick(x.userId)}
            title={x.reasons.join(" · ")}>
            {x.name} · {x.open} {t("việc")} · {t(x.level)}
          </button>
        ))}
      </div>
    </div>
  );
}

/** Phân tích đề xuất trong màn hình duyệt. */
export function ApprovalInsightsPanel({ approvalId }: { approvalId: string }) {
  const { client } = useDesk();
  const { t, language } = useLanguage();
  const data = useResource(() => client.get<ApprovalInsights>(`/approvals/${approvalId}/insights`), [approvalId]);
  if (data.loading && !data.data) return <p className="hint">{t("Đang phân tích…")}</p>;
  if (data.error || !data.data) return null;
  const d = data.data;
  const flagTone: Record<string, Tone> = { warning: "amber", info: "blue", ok: "green" };
  return (
    <section className="insights">
      <h3><Icon name="sparkles" size={15} /> {t("Phân tích hỗ trợ quyết định")}</h3>
      <p className="insights-summary">{t(d.summary)}</p>
      <ul className="insight-flags">
        {d.flags.map((f, i) => <li key={i}><Badge tone={flagTone[f.level]}>{f.level === "warning" ? t("Lưu ý") : f.level === "ok" ? t("Ổn") : t("Thông tin")}</Badge> {t(f.text)}</li>)}
      </ul>
      <dl className="details insight-numbers">
        <dt>{t("Phòng")} {d.department.name || "—"}</dt>
        <dd>{d.department.decidedCount} {t("đề xuất đã xử lý trong 12 tháng")}{d.department.approvalRate != null && ` · ${t("duyệt")} ${Math.round(d.department.approvalRate * 100)}%`}</dd>
        {d.department.medianAmount != null && <>
          <dt>{t("Mức thường được duyệt")}</dt>
          <dd>{t("trung vị")} {formatMoney(d.department.medianAmount, language)} · {t("75% đề xuất ≤")} {formatMoney(d.department.p75Amount, language)}
            {d.department.amountPercentile != null && ` · ${t("đề xuất này cao hơn")} ${Math.max(0, d.department.amountPercentile - 1)}% ${t("đề xuất đã duyệt")}`}</dd>
        </>}
        <dt>{t("Người đề xuất (12 tháng)")}</dt>
        <dd>{d.requester.total} {t("đề xuất")} · {d.requester.approved} {t("duyệt")} · {d.requester.rejected} {t("từ chối")} · {d.requester.changesRequested} {t("yêu cầu bổ sung")}</dd>
      </dl>
    </section>
  );
}

// ───────── So sánh phương án ─────────

/** Cùng công thức với máy chủ: Σ(trọng số × điểm) / Σ(trọng số × 5) × 100, ô chưa chấm tính 3. */
function rank(options: DecisionOption[], criteria: DecisionCriterion[], scores: Record<string, number>) {
  const max = criteria.reduce((sum, c) => sum + c.weight * 5, 0);
  return options
    .map((o) => ({
      key: o.key,
      name: o.name || "—",
      score: max ? Math.round((criteria.reduce((sum, c) => sum + c.weight * (scores[`${o.key}|${c.key}`] ?? 3), 0) / max) * 1000) / 10 : 0,
    }))
    .sort((a, b) => b.score - a.score);
}

function nextKey(prefix: string, keys: string[]) {
  const used = keys.map((k) => Number(k.slice(prefix.length))).filter((n) => Number.isFinite(n));
  return `${prefix}${(used.length ? Math.max(...used) : 0) + 1}`;
}

function MatrixTab() {
  const { client } = useDesk();
  const { t, language } = useLanguage();
  const list = useResource(() => client.get<{ canCreate: boolean; items: DecisionSummary[] }>("/decisions"), []);
  const [editing, setEditing] = useState<DecisionDetail | "new" | null>(null);
  const [viewing, setViewing] = useState<string | null>(null);

  return (
    <>
      <Card icon="sparkles" tone="violet" title="So sánh phương án"
        subtitle="Liệt kê các phương án và tiêu chí (có trọng số), chấm điểm 1–5. Hệ thống xếp hạng, kiểm tra độ vững và lưu lại quyết định."
        action={list.data?.canCreate && <button className="btn primary" onClick={() => setEditing("new")}><Icon name="plus" /> {t("Tạo phân tích")}</button>}>
        {list.error && <ErrorBox message={list.error} onRetry={list.reload} />}
        {list.loading && !list.data ? <Loading /> : (list.data?.items ?? []).length === 0 ? (
          <Empty icon="sparkles" title="Chưa có phân tích nào"
            description={list.data?.canCreate ? "Ví dụ: chọn nhà cung cấp, chọn phương án mở chi nhánh, chọn ứng viên." : "Vai trò của bạn chưa có quyền tạo phân tích quyết định."} />
        ) : (
          <div className="table-wrap">
            <table>
              <thead><tr><th>{t("Vấn đề")}</th><th>{t("Dẫn đầu / Đã chọn")}</th><th>{t("Trạng thái")}</th><th>{t("Cập nhật")}</th></tr></thead>
              <tbody>
                {list.data!.items.map((d) => (
                  <tr key={d.id} className="clickable" onClick={() => setViewing(d.id)}>
                    <td><strong>{d.title}</strong><br /><span className="hint">{d.optionCount} {t("phương án")} · {d.criterionCount} {t("tiêu chí")} · {d.createdByName}</span></td>
                    <td>{d.chosen ? <><Icon name="check" size={14} /> {d.chosen}</> : d.leading ?? "—"}</td>
                    <td>{d.status === "decided" ? <Badge tone="green">{t("Đã chốt")}</Badge> : <Badge>{t("Đang cân nhắc")}</Badge>}</td>
                    <td>{formatDate(d.updatedAt, false, language)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
      {viewing && (
        <DecisionView id={viewing} onClose={() => setViewing(null)} onChanged={list.reload}
          onEdit={(detail) => { setViewing(null); setEditing(detail); }} />
      )}
      {editing && (
        <DecisionEditor initial={editing === "new" ? null : editing} onClose={() => setEditing(null)}
          onSaved={(id) => { setEditing(null); list.reload(); setViewing(id); }} />
      )}
    </>
  );
}

function DecisionEditor({ initial, onClose, onSaved }: { initial: DecisionDetail | null; onClose: () => void; onSaved: (id: string) => void }) {
  const { client, run } = useDesk();
  const { t } = useLanguage();
  const [title, setTitle] = useState(initial?.title ?? "");
  const [context, setContext] = useState(initial?.context ?? "");
  const [options, setOptions] = useState<DecisionOption[]>(initial?.options ?? [
    { key: "o1", name: "", note: "" }, { key: "o2", name: "", note: "" },
  ]);
  const [criteria, setCriteria] = useState<DecisionCriterion[]>(initial?.criteria ?? [
    { key: "c1", name: "Chi phí", weight: 8 }, { key: "c2", name: "Hiệu quả", weight: 7 }, { key: "c3", name: "Rủi ro", weight: 5 },
  ]);
  const [scores, setScores] = useState<Record<string, number>>(() =>
    Object.fromEntries((initial?.scores ?? []).map((s) => [`${s.optionKey}|${s.criterionKey}`, s.score])));
  const [busy, setBusy] = useState(false);
  const ranking = rank(options.filter((o) => o.name.trim()), criteria.filter((c) => c.name.trim()), scores);

  async function save(event: FormEvent) {
    event.preventDefault();
    const body = {
      title, context,
      options: options.filter((o) => o.name.trim()),
      criteria: criteria.filter((c) => c.name.trim()),
      scores: Object.entries(scores).map(([key, score]) => {
        const [optionKey, criterionKey] = key.split("|");
        return { optionKey, criterionKey, score };
      }),
    };
    setBusy(true);
    const result = await run(() => initial
      ? client.put<DecisionDetail>(`/decisions/${initial.id}`, body)
      : client.post<DecisionDetail>("/decisions", body), "Đã lưu phân tích.");
    setBusy(false);
    if (result) onSaved(result.id);
  }

  return (
    <Modal title={initial ? t("Sửa phân tích") : t("Phân tích quyết định mới")} eyebrow="SO SÁNH PHƯƠNG ÁN" icon="sparkles" onClose={onClose} wide>
      <form className="form" onSubmit={save}>
        <label>{t("Vấn đề cần quyết định")}<input value={title} onChange={(e) => setTitle(e.target.value)} required minLength={3} maxLength={200}
          placeholder={t("VD: Chọn nhà cung cấp phần mềm kế toán")} /></label>
        <label>{t("Bối cảnh (không bắt buộc)")}<textarea rows={2} value={context} onChange={(e) => setContext(e.target.value)} maxLength={3000} /></label>

        <fieldset className="picker">
          <legend>{t("Phương án")} ({options.length}/8)</legend>
          {options.map((o, i) => (
            <div key={o.key} className="matrix-row">
              <input value={o.name} onChange={(e) => setOptions((list) => list.map((x, j) => j === i ? { ...x, name: e.target.value } : x))}
                placeholder={`${t("Phương án")} ${i + 1}`} maxLength={120} aria-label={`${t("Phương án")} ${i + 1}`} />
              <input value={o.note} onChange={(e) => setOptions((list) => list.map((x, j) => j === i ? { ...x, note: e.target.value } : x))}
                placeholder={t("Ghi chú")} maxLength={500} aria-label={t("Ghi chú")} />
              <button type="button" className="icon-btn" disabled={options.length <= 2} aria-label={t("Xóa")}
                onClick={() => setOptions((list) => list.filter((_, j) => j !== i))}><Icon name="trash" size={16} /></button>
            </div>
          ))}
          {options.length < 8 && <button type="button" className="btn small" onClick={() => setOptions((list) => [...list, { key: nextKey("o", list.map((x) => x.key)), name: "", note: "" }])}><Icon name="plus" size={14} /> {t("Thêm phương án")}</button>}
        </fieldset>

        <fieldset className="picker">
          <legend>{t("Tiêu chí và trọng số (1 = ít quan trọng, 10 = rất quan trọng)")}</legend>
          {criteria.map((c, i) => (
            <div key={c.key} className="matrix-row">
              <input value={c.name} onChange={(e) => setCriteria((list) => list.map((x, j) => j === i ? { ...x, name: e.target.value } : x))}
                placeholder={`${t("Tiêu chí")} ${i + 1}`} maxLength={120} aria-label={`${t("Tiêu chí")} ${i + 1}`} />
              <select value={c.weight} aria-label={t("Trọng số")}
                onChange={(e) => setCriteria((list) => list.map((x, j) => j === i ? { ...x, weight: Number(e.target.value) } : x))}>
                {Array.from({ length: 10 }, (_, n) => n + 1).map((n) => <option key={n} value={n}>{t("Trọng số")} {n}</option>)}
              </select>
              <button type="button" className="icon-btn" disabled={criteria.length <= 1} aria-label={t("Xóa")}
                onClick={() => setCriteria((list) => list.filter((_, j) => j !== i))}><Icon name="trash" size={16} /></button>
            </div>
          ))}
          {criteria.length < 10 && <button type="button" className="btn small" onClick={() => setCriteria((list) => [...list, { key: nextKey("c", list.map((x) => x.key)), name: "", weight: 5 }])}><Icon name="plus" size={14} /> {t("Thêm tiêu chí")}</button>}
          <p className="hint">{t("Mẹo: với tiêu chí kiểu “Chi phí” hay “Rủi ro”, chấm điểm cao cho phương án rẻ hơn / ít rủi ro hơn (5 luôn là tốt nhất).")}</p>
        </fieldset>

        <div className="table-wrap">
          <table className="matrix-table">
            <thead><tr><th>{t("Chấm điểm 1–5")}</th>{options.map((o, i) => <th key={o.key}>{o.name || `${t("Phương án")} ${i + 1}`}</th>)}</tr></thead>
            <tbody>
              {criteria.map((c, ci) => (
                <tr key={c.key}>
                  <td>{c.name || `${t("Tiêu chí")} ${ci + 1}`} <span className="hint">×{c.weight}</span></td>
                  {options.map((o) => {
                    const key = `${o.key}|${c.key}`;
                    return (
                      <td key={key}>
                        <select value={scores[key] ?? 3} aria-label={`${o.name} – ${c.name}`}
                          onChange={(e) => setScores((map) => ({ ...map, [key]: Number(e.target.value) }))}>
                          {[1, 2, 3, 4, 5].map((n) => <option key={n} value={n}>{n}</option>)}
                        </select>
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        {ranking.length > 0 && (
          <div className="ranking">
            <strong>{t("Xếp hạng tạm thời")}</strong>
            {ranking.map((r, i) => (
              <div key={r.key} className="ranking-row"><span>{i + 1}. {r.name}</span><div><i style={{ width: `${r.score}%` }} /></div><b>{r.score}</b></div>
            ))}
          </div>
        )}

        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy}>{busy ? t("Đang lưu…") : t("Lưu phân tích")}</button>
        </div>
      </form>
    </Modal>
  );
}

function DecisionView({ id, onClose, onChanged, onEdit }: { id: string; onClose: () => void; onChanged: () => void; onEdit: (d: DecisionDetail) => void }) {
  const { client, run } = useDesk();
  const { t, language } = useLanguage();
  const detail = useResource(() => client.get<DecisionDetail>(`/decisions/${id}`), [id]);
  const [choice, setChoice] = useState("");
  const [outcome, setOutcome] = useState("");
  const d = detail.data;

  return (
    <Modal title={d?.title ?? t("Phân tích quyết định")} eyebrow="SO SÁNH PHƯƠNG ÁN" icon="sparkles" onClose={onClose} wide>
      {detail.error && <ErrorBox message={detail.error} onRetry={detail.reload} />}
      {!d ? <Loading /> : (
        <>
          {d.context && <p className="description">{d.context}</p>}
          <div className="ranking">
            {d.ranking.map((r) => (
              <div key={r.key} className={`ranking-row ${d.chosenOptionKey === r.key ? "chosen" : ""}`}>
                <span>{r.rank}. {r.name}{d.chosenOptionKey === r.key && <> <Icon name="check" size={14} /></>}</span>
                <div><i style={{ width: `${r.score}%` }} /></div><b>{r.score}</b>
              </div>
            ))}
          </div>
          <Notice tone={d.margin < 5 || d.sensitiveCriteria.length > 0 ? "amber" : "teal"} icon="sparkles">{t(d.advice)}</Notice>
          <div className="table-wrap">
            <table className="matrix-table">
              <thead><tr><th>{t("Tiêu chí")}</th>{d.options.map((o) => <th key={o.key} title={o.note}>{o.name}</th>)}</tr></thead>
              <tbody>
                {d.criteria.map((c) => (
                  <tr key={c.key}>
                    <td>{c.name} <span className="hint">×{c.weight}</span></td>
                    {d.options.map((o) => <td key={o.key}>{d.scores.find((s) => s.optionKey === o.key && s.criterionKey === c.key)?.score ?? 3}</td>)}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className="hint">{t("Tạo bởi")} {d.createdByName} · {formatDate(d.createdAt, true, language)}
            {d.status === "decided" && d.decidedAt && <> · {t("Chốt bởi")} {d.decidedByName} · {formatDate(d.decidedAt, true, language)}</>}</p>
          {d.status === "decided" ? (
            d.outcome && <Notice tone="green" icon="check"><strong>{t("Kết luận:")}</strong> {d.outcome}</Notice>
          ) : d.canEdit && (
            <fieldset className="picker">
              <legend>{t("Chốt quyết định")}</legend>
              <div className="matrix-row">
                <select value={choice} onChange={(e) => setChoice(e.target.value)} aria-label={t("Phương án được chọn")}>
                  <option value="">{t("Chọn phương án…")}</option>
                  {d.ranking.map((r) => <option key={r.key} value={r.key}>{r.rank}. {r.name} ({r.score})</option>)}
                </select>
                <input value={outcome} onChange={(e) => setOutcome(e.target.value)} placeholder={t("Lý do / ghi chú kết luận")} maxLength={2000} />
              </div>
              <p className="hint">{t("Bạn có thể chọn phương án khác phương án dẫn đầu; hãy ghi rõ lý do để lưu lại.")}</p>
            </fieldset>
          )}
          <div className="modal-actions">
            {d.canDelete && (
              <AsyncButton className="btn danger" confirm="Xóa phân tích này?" onClick={async () => {
                const ok = await run(async () => { await client.del(`/decisions/${d.id}`); return true; }, "Đã xóa phân tích.");
                if (ok) { onChanged(); onClose(); }
              }}>{t("Xóa")}</AsyncButton>
            )}
            {d.canEdit && d.status !== "decided" && <button className="btn" onClick={() => onEdit(d)}><Icon name="edit" size={14} /> {t("Sửa")}</button>}
            {d.canEdit && d.status !== "decided" && (
              <AsyncButton className="btn primary" disabled={!choice} onClick={async () => {
                const ok = await run(() => client.post(`/decisions/${d.id}/decide`, { optionKey: choice, outcome }), "Đã chốt quyết định.");
                if (ok) { onChanged(); detail.reload(); }
              }}>{t("Chốt quyết định")}</AsyncButton>
            )}
            <button className="btn" onClick={onClose}>{t("Đóng")}</button>
          </div>
        </>
      )}
    </Modal>
  );
}
