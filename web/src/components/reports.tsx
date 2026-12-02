"use client";

import { useState } from "react";
import { ReportData } from "@/lib/api";
import { taskStatusLabels } from "@/lib/format";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { Card, Empty, ErrorBox, Loading, PageHeader } from "./ui";
import { useLanguage } from "@/lib/i18n";

export function ReportsPage() {
  const { client, can, me, people, scope } = useDesk();
  const { t } = useLanguage();
  const today = localDate(new Date());
  const firstDay = new Date();
  firstDay.setDate(firstDay.getDate() - 29);
  const [from, setFrom] = useState(localDate(firstDay));
  const [to, setTo] = useState(today);
  const [department, setDepartment] = useState("");
  const departments = scope("reports.view") === "organization"
    ? [...new Set(people.map((person) => person.department).filter(Boolean))].sort()
    : [me.department].filter(Boolean);

  const report = useResource(() => {
    const start = new Date(`${from}T00:00:00`);
    const end = new Date(`${to}T00:00:00`);
    end.setDate(end.getDate() + 1);
    const params = new URLSearchParams({ from: start.toISOString(), to: end.toISOString() });
    if (department) params.set("department", department);
    return client.get<ReportData>(`/reports?${params.toString()}`);
  }, [from, to, department]);

  function exportCsv() {
    if (!report.data) return;
    const data = report.data;
    const rows: unknown[][] = [
      [t("Báo cáo điều hành")],
      [t("Từ ngày"), from, t("Đến ngày"), to],
      [t("Phòng ban"), department || t("Tất cả phòng ban")],
      [],
      [t("Chỉ số"), t("Số lượng")],
      [t("Tổng công việc"), data.totalTasks],
      [t("Công việc quá hạn"), data.overdueTasks],
      ...data.statuses.map((item) => [t(taskStatusLabels[item.status]), item.count]),
      [],
      [t("Khối lượng công việc"), t("Phòng ban"), t("Số công việc")],
      ...data.workload.map((item) => [item.name, item.department, item.total]),
      [],
      [t("Tiến độ dự án"), t("Tổng công việc"), t("Hoàn thành"), t("Tỷ lệ hoàn thành")],
      ...data.projects.map((item) => [item.name, item.total, item.completed, `${item.total ? Math.round(item.completed / item.total * 100) : 0}%`]),
    ];
    const csv = `\uFEFF${rows.map((row) => row.map(csvCell).join(",")).join("\r\n")}`;
    const url = URL.createObjectURL(new Blob([csv], { type: "text/csv;charset=utf-8" }));
    const anchor = window.document.createElement("a");
    anchor.href = url;
    anchor.download = `executive-desk-report-${from}-${to}.csv`;
    anchor.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  return (
    <div className="report-page">
      <PageHeader icon="activity" tone="blue" title="Báo cáo điều hành" description="Theo dõi tiến độ, việc quá hạn và khối lượng theo phòng ban."
        actions={can("reports.export") && report.data && (
          <div className="report-actions">
            <button className="btn" onClick={() => window.print()}><Icon name="download" />{t("Lưu PDF")}</button>
            <button className="btn primary" onClick={exportCsv}><Icon name="download" />{t("Xuất CSV (Excel)")}</button>
          </div>
        )} />
      <Card className="report-filter-card report-no-print">
        <div className="report-filters">
          <label>{t("Từ ngày")}<input type="date" value={from} max={to} required onChange={(event) => event.target.value && setFrom(event.target.value)} /></label>
          <label>{t("Đến ngày")}<input type="date" value={to} min={from} max={today} required onChange={(event) => event.target.value && setTo(event.target.value)} /></label>
          <label>{t("Phòng ban")}
            <select value={department} onChange={(event) => setDepartment(event.target.value)}>
              <option value="">{t("Tất cả phòng ban")}</option>
              {departments.map((item) => <option key={item} value={item}>{item}</option>)}
            </select>
          </label>
        </div>
      </Card>
      {report.error && <ErrorBox message={report.error} onRetry={report.reload} />}
      {report.loading && !report.data ? <Loading /> : report.data && (
        <>
          <div className="report-kpis">
            <Card><span className="report-kpi-label">{t("Tổng công việc")}</span><strong>{report.data.totalTasks}</strong></Card>
            <Card><span className="report-kpi-label">{t("Công việc quá hạn")}</span><strong className={report.data.overdueTasks ? "bad" : ""}>{report.data.overdueTasks}</strong></Card>
            <Card><span className="report-kpi-label">{t("Dự án có công việc")}</span><strong>{report.data.projects.length}</strong></Card>
          </div>
          <div className="report-grid">
            <Card title="Trạng thái công việc" icon="tasks" tone="blue">
              {report.data.statuses.length ? (
                <div className="report-bars">
                  {report.data.statuses.map((item) => (
                    <div className="report-bar-row" key={item.status}>
                      <span>{t(taskStatusLabels[item.status])}</span>
                      <div><i style={{ width: `${report.data!.totalTasks ? item.count / report.data!.totalTasks * 100 : 0}%` }} /></div>
                      <strong>{item.count}</strong>
                    </div>
                  ))}
                </div>
              ) : <Empty title="Chưa có dữ liệu trong khoảng thời gian này" />}
            </Card>
            <Card title="Tiến độ dự án" icon="grid" tone="violet">
              {report.data.projects.length ? (
                <div className="report-projects">
                  {report.data.projects.map((item) => {
                    const percent = item.total ? Math.round(item.completed / item.total * 100) : 0;
                    return (
                      <div className="report-project" key={item.id}>
                        <div><strong>{item.name}</strong><span>{item.completed}/{item.total} · {percent}%</span></div>
                        <div className="project-progress"><i style={{ width: `${percent}%` }} /></div>
                      </div>
                    );
                  })}
                </div>
              ) : <Empty title="Chưa có dự án có công việc" />}
            </Card>
            <Card title="Khối lượng theo người thực hiện" icon="users" tone="teal" className="report-workload-card">
              {report.data.workload.length ? (
                <div className="report-table-wrap">
                  <table className="report-table">
                    <thead><tr><th>{t("Người thực hiện")}</th><th>{t("Phòng ban")}</th><th>{t("Công việc")}</th></tr></thead>
                    <tbody>{report.data.workload.map((item) => <tr key={`${item.assigneeId}:${item.department}`}><td>{item.name}</td><td>{item.department || "—"}</td><td>{item.total}</td></tr>)}</tbody>
                  </table>
                </div>
              ) : <Empty title="Chưa có dữ liệu trong khoảng thời gian này" />}
            </Card>
          </div>
          <p className="report-footnote">{t("Báo cáo tính các công việc được tạo trong khoảng thời gian đã chọn; dữ liệu tuân theo phạm vi quyền của bạn.")}</p>
        </>
      )}
    </div>
  );
}

function localDate(date: Date) {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, "0");
  const day = String(date.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

function csvCell(value: unknown) {
  const text = String(value ?? "");
  const safe = /^[=+\-@\t\r]/.test(text) ? `'${text}` : text;
  return `"${safe.replaceAll("\"", "\"\"")}"`;
}
