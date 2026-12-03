"use client";

import { FormEvent, useState } from "react";
import { Icon } from "@/components/icons";
import { PlatformAdminInfo, PlatformAuditEntry, PlatformOverview } from "@/lib/api";
import { useLanguage } from "@/lib/i18n";

const auditActionLabels: Record<string, string> = {
  "organization.suspended": "Đã tạm ngưng tổ chức",
  "organization.active": "Đã kích hoạt lại tổ chức",
  "organization.created": "Đã tạo tổ chức",
  "platform_admin.bootstrap": "Đã khởi tạo quản trị viên nền tảng",
  "platform_admin.created": "Đã tạo quản trị viên nền tảng",
  "platform_admin.suspended": "Đã vô hiệu hóa quản trị viên nền tảng",
  "platform_admin.active": "Đã kích hoạt lại quản trị viên nền tảng",
  "platform_admin.password_changed": "Đã đổi mật khẩu quản trị viên nền tảng",
};

export function OverviewPanel({ overview, recentActivity, recentActivityLoading, date, onViewAudit }: {
  overview: PlatformOverview;
  recentActivity: PlatformAuditEntry[];
  recentActivityLoading: boolean;
  date: (value: string) => string;
  onViewAudit: () => void;
}) {
  const { language, t } = useLanguage();
  const formatNumber = (value: number) => new Intl.NumberFormat(language === "vi" ? "vi-VN" : "en-US").format(value);
  const charts = [
    { title: t("Tổ chức theo trạng thái"), values: [{ label: t("Hoạt động"), value: overview.organizations.active, tone: "active" }, { label: t("Tạm ngưng"), value: overview.organizations.suspended, tone: "suspended" }] },
    { title: t("Thành viên theo trạng thái"), values: [{ label: t("Hoạt động"), value: overview.members.active, tone: "active" }, { label: t("Đã tạm ngưng"), value: overview.members.suspended, tone: "suspended" }] },
    { title: t("Quản trị viên theo trạng thái"), values: [{ label: t("Hoạt động"), value: overview.administrators.active, tone: "active" }, { label: t("Đã tạm ngưng"), value: overview.administrators.suspended, tone: "suspended" }] },
  ];
  const stats = [
    { label: t("Tổng tổ chức"), value: overview.organizations.total, icon: "building" as const, tone: "blue" },
    { label: t("Tổ chức đang hoạt động"), value: overview.organizations.active, icon: "check" as const, tone: "green" },
    { label: t("Tổ chức tạm ngưng"), value: overview.organizations.suspended, icon: "alert" as const, tone: "red" },
    { label: t("Tổ chức mới 30 ngày"), value: overview.organizations.createdLast30Days, icon: "plus" as const, tone: "blue" },
    { label: t("Tổng thành viên"), value: overview.members.total, icon: "users" as const, tone: "purple" },
    { label: t("Thành viên mới 30 ngày"), value: overview.members.joinedLast30Days, icon: "plus" as const, tone: "green" },
    { label: t("Tổng admin nền tảng"), value: overview.administrators.total, icon: "shield" as const, tone: "purple" },
    { label: t("Admin mới 30 ngày"), value: overview.administrators.createdLast30Days, icon: "plus" as const, tone: "green" },
  ];

  return (
    <div className="platform-overview">
      <div className="platform-stat-grid">
        {stats.map((stat) => (
          <article className={`card platform-stat-card tone-${stat.tone}`} key={stat.label}>
            <span className="platform-stat-icon"><Icon name={stat.icon} size={19} /></span>
            <span>{stat.label}</span>
            <strong>{formatNumber(stat.value)}</strong>
          </article>
        ))}
      </div>
      <div className="platform-chart-grid">
        {charts.map((chart) => {
          const max = Math.max(...chart.values.map((item) => item.value), 1);
          return (
            <section className="card platform-chart-card" key={chart.title}>
              <div className="platform-panel-heading"><div><h2>{chart.title}</h2><p>{t("Số liệu hiện tại trên toàn hệ thống.")}</p></div></div>
              <div className="platform-chart-rows">
                {chart.values.map((item) => (
                  <div className="platform-chart-row" key={item.label}>
                    <span>{item.label}</span>
                    <div className="platform-chart-track" role="img" aria-label={`${item.label}: ${formatNumber(item.value)}`}>
                      <span className={`platform-chart-fill ${item.tone}`} style={{ width: `${item.value / max * 100}%` }} />
                    </div>
                    <strong>{formatNumber(item.value)}</strong>
                  </div>
                ))}
              </div>
            </section>
          );
        })}
      </div>
      <section className="card platform-panel platform-activity-card">
        <div className="platform-panel-heading">
          <div><h2>{t("Hoạt động gần đây")}</h2><p>{t("Hoạt động trên nền tảng trong thời gian gần đây.")}</p></div>
          <button className="btn small" onClick={onViewAudit}>{t("Xem nhật ký đầy đủ")}</button>
        </div>
        {recentActivityLoading ? <p className="platform-empty">{t("Đang tải…")}</p> : recentActivity.length === 0
          ? <p className="platform-empty">{t("Chưa có hoạt động nền tảng gần đây.")}</p>
          : <div className="platform-audit-list">{recentActivity.map((entry) => (
            <article className="platform-audit-row" key={entry.id}>
              <span className="platform-audit-icon"><Icon name="audit" size={17} /></span>
              <div><strong>{t(auditActionLabels[entry.action] ?? entry.action)}</strong><small>{entry.actorEmail} · {entry.targetName}</small>{entry.details && <p>{entry.details}</p>}</div>
              <time>{date(entry.createdAt)}</time>
            </article>
          ))}</div>}
      </section>
    </div>
  );
}

export function AdministratorsPanel({ administrators, currentId, loading, onCreate, onChangeStatus, date }: {
  administrators: PlatformAdminInfo[];
  currentId: string;
  loading: boolean;
  onCreate: (data: { email: string; displayName: string; password: string }) => Promise<boolean>;
  onChangeStatus: (administrator: PlatformAdminInfo) => void;
  date: (value: string) => string;
}) {
  const { t } = useLanguage();
  const [email, setEmail] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [password, setPassword] = useState("");
  const [creating, setCreating] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setCreating(true);
    try {
      if (await onCreate({ email, displayName, password })) {
        setEmail("");
        setDisplayName("");
        setPassword("");
      }
    } finally {
      setCreating(false);
    }
  }

  return (
    <section className="platform-admin-grid">
      <div className="card platform-panel">
        <div className="platform-panel-heading"><div><h2>{t("Quản trị viên nền tảng")}</h2><p>{t("Các tài khoản này quản lý tổ chức, không thuộc tenant.")}</p></div></div>
        {loading ? <p className="platform-empty">{t("Đang tải…")}</p> : administrators.map((admin) => (
          <div className="platform-admin-row" key={admin.id}>
            <div><strong>{admin.displayName}</strong><small>{admin.email} · {date(admin.createdAt)}</small></div>
            <span className={`badge ${admin.status === "active" ? "tone-green" : "tone-red"}`}>{admin.status === "active" ? t("Hoạt động") : t("Đã vô hiệu hóa")}</span>
            <button className={`btn small ${admin.status === "active" ? "danger" : ""}`} disabled={admin.id === currentId && admin.status === "active"} onClick={() => onChangeStatus(admin)}>
              {admin.status === "active" ? t("Vô hiệu hóa") : t("Kích hoạt")}
            </button>
          </div>
        ))}
      </div>
      <div className="card platform-panel">
        <div className="platform-panel-heading"><div><h2>{t("Thêm quản trị viên nền tảng")}</h2><p>{t("Quản trị viên nền tảng quản lý mọi tổ chức và không thuộc tổ chức nào. Để thêm người vào một tổ chức, Owner của tổ chức đó mời từ trang Quản trị của tổ chức.")}</p></div></div>
        <form className="form" onSubmit={submit}>
          <label>{t("Họ và tên")}<input required maxLength={100} value={displayName} onChange={(event) => setDisplayName(event.target.value)} /></label>
          <label>{t("Email")}<input type="email" required maxLength={254} value={email} onChange={(event) => setEmail(event.target.value)} /></label>
          <label>{t("Mật khẩu tạm thời (tối thiểu 12 ký tự)")}<input type="password" required minLength={12} maxLength={256} autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} /></label>
          <button className="btn primary" disabled={creating}>{creating ? t("Đang tạo…") : t("Tạo quản trị viên")}</button>
        </form>
      </div>
    </section>
  );
}

export function PasswordPanel({ onChangePassword }: {
  onChangePassword: (data: { currentPassword: string; newPassword: string }) => Promise<boolean>;
}) {
  const { t } = useLanguage();
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [passwordError, setPasswordError] = useState("");
  const [changingPassword, setChangingPassword] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setPasswordError("");
    if (newPassword !== confirmPassword) {
      setPasswordError(t("Xác nhận mật khẩu mới không khớp."));
      return;
    }
    setChangingPassword(true);
    try {
      if (await onChangePassword({ currentPassword, newPassword })) {
        setCurrentPassword("");
        setNewPassword("");
        setConfirmPassword("");
      }
    } finally {
      setChangingPassword(false);
    }
  }

  return (
    <section className="card platform-panel platform-account-panel">
      <div className="platform-panel-heading"><div><h2>{t("Bảo mật tài khoản")}</h2><p>{t("Đổi mật khẩu của tài khoản quản trị nền tảng.")}</p></div></div>
      <form className="form" onSubmit={submit}>
        <label>{t("Mật khẩu hiện tại")}<input type="password" autoComplete="current-password" required maxLength={256} value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)} /></label>
        <label>{t("Mật khẩu mới")}<input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={newPassword} onChange={(event) => setNewPassword(event.target.value)} /></label>
        <label>{t("Xác nhận mật khẩu mới")}<input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={confirmPassword} onChange={(event) => setConfirmPassword(event.target.value)} /></label>
        {passwordError && <div className="alert error" role="alert"><Icon name="alert" /><span>{passwordError}</span></div>}
        <button className="btn primary" disabled={changingPassword}>{changingPassword ? t("Đang lưu…") : t("Đổi mật khẩu")}</button>
      </form>
    </section>
  );
}

export function CreateOrganizationPanel({ onCreate, onCancel }: {
  onCreate: (data: { name: string; ownerEmail: string; ownerName: string; ownerPassword: string }) => Promise<boolean>;
  onCancel: () => void;
}) {
  const { t } = useLanguage();
  const [name, setName] = useState("");
  const [ownerName, setOwnerName] = useState("");
  const [ownerEmail, setOwnerEmail] = useState("");
  const [ownerPassword, setOwnerPassword] = useState("");
  const [creating, setCreating] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setCreating(true);
    try {
      if (await onCreate({ name, ownerEmail, ownerName, ownerPassword })) {
        setName("");
        setOwnerName("");
        setOwnerEmail("");
        setOwnerPassword("");
      }
    } finally {
      setCreating(false);
    }
  }

  return (
    <section className="card platform-panel platform-create-organization">
      <div className="platform-panel-heading">
        <div><h2>{t("Tạo tổ chức mới")}</h2><p>{t("Tổ chức được tạo kèm một chủ sở hữu (Owner). Owner đăng nhập để mời thành viên và phân quyền trong tổ chức.")}</p></div>
      </div>
      <form className="form platform-create-form" onSubmit={submit}>
        <label className="platform-create-full">{t("Tên tổ chức")}<input required maxLength={120} value={name} onChange={(event) => setName(event.target.value)} /></label>
        <label>{t("Họ và tên chủ sở hữu")}<input maxLength={100} value={ownerName} onChange={(event) => setOwnerName(event.target.value)} /></label>
        <label>{t("Email chủ sở hữu")}<input type="email" required maxLength={254} value={ownerEmail} onChange={(event) => setOwnerEmail(event.target.value)} /></label>
        <label className="platform-create-full">{t("Mật khẩu tạm thời (tối thiểu 12 ký tự)")}<input type="password" minLength={12} maxLength={256} autoComplete="new-password" value={ownerPassword} onChange={(event) => setOwnerPassword(event.target.value)} /></label>
        <p className="platform-create-hint platform-create-full">{t("Nếu email đã có tài khoản trong hệ thống, người đó được thêm làm Owner và giữ mật khẩu cũ; có thể bỏ trống họ tên và mật khẩu. Email phải khác email quản trị viên nền tảng.")}</p>
        <div className="platform-create-actions platform-create-full">
          <button type="button" className="btn" onClick={onCancel} disabled={creating}>{t("Hủy")}</button>
          <button className="btn primary" disabled={creating}>{creating ? t("Đang tạo…") : t("Tạo tổ chức")}</button>
        </div>
      </form>
    </section>
  );
}
