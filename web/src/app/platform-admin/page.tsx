"use client";

import { FormEvent, useCallback, useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { Icon, IconName } from "@/components/icons";
import { ApiError, createPlatformClient, loadPlatformSession, PlatformAdminInfo, PlatformAuditEntry, PlatformOrganization, PlatformSession, publicPost, savePlatformSession } from "@/lib/api";
import { LanguageProvider, useLanguage } from "@/lib/i18n";

type ConsoleTab = "organizations" | "administrators" | "audit";

const auditActionLabels: Record<string, string> = {
  "organization.suspended": "Đã tạm ngưng tổ chức",
  "organization.active": "Đã kích hoạt lại tổ chức",
  "platform_admin.bootstrap": "Đã khởi tạo quản trị viên nền tảng",
  "platform_admin.created": "Đã tạo quản trị viên nền tảng",
  "platform_admin.suspended": "Đã vô hiệu hóa quản trị viên nền tảng",
  "platform_admin.active": "Đã kích hoạt lại quản trị viên nền tảng",
  "platform_admin.password_changed": "Đã đổi mật khẩu quản trị viên nền tảng",
};

export default function PlatformAdminPage() {
  return <LanguageProvider><PlatformAdminApp /></LanguageProvider>;
}

function PlatformAdminApp() {
  const { t } = useLanguage();
  const [session, setSession] = useState<PlatformSession | null>(null);
  const [ready, setReady] = useState(false);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSession(loadPlatformSession());
      setReady(true);
    }, 0);
    return () => window.clearTimeout(timer);
  }, []);

  const signIn = (next: PlatformSession) => {
    savePlatformSession(next);
    setSession(next);
  };
  const signOut = () => {
    savePlatformSession(null);
    setSession(null);
  };

  if (!ready) return <main className="center-screen"><p>{t("Đang kiểm tra…")}</p></main>;
  if (!session) return <PlatformLogin onSignedIn={signIn} />;
  return <PlatformConsole session={session} onSignOut={signOut} />;
}

function PlatformLogin({ onSignedIn }: { onSignedIn: (session: PlatformSession) => void }) {
  const { t } = useLanguage();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      onSignedIn(await publicPost<PlatformSession>("/api/platform/auth/login", { email, password }));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : t("Đăng nhập không thành công."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="platform-login-page">
      <section className="platform-login-card">
        <div className="brand"><span className="brand-mark"><Icon name="shield" size={19} /></span><span>executive<b>desk</b></span></div>
        <p className="eyebrow">{t("KHU VỰC QUẢN TRỊ NỀN TẢNG")}</p>
        <h1>{t("Quản lý toàn hệ thống")}</h1>
        <p className="muted">{t("Đăng nhập dành riêng cho quản trị viên nền tảng. Tài khoản này không thuộc bất kỳ tổ chức nào.")}</p>
        <form className="form" onSubmit={submit}>
          <label>{t("Email")}<input type="email" autoComplete="username" required value={email} onChange={(event) => setEmail(event.target.value)} /></label>
          <label>{t("Mật khẩu")}<input type="password" autoComplete="current-password" required value={password} onChange={(event) => setPassword(event.target.value)} /></label>
          {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{error}</span></div>}
          <button className="btn primary full lg" disabled={busy}>{busy ? t("Đang xử lý…") : t("Đăng nhập quản trị")}</button>
        </form>
        <Link className="platform-back-link" href="/">{t("Quay lại trang đăng nhập tổ chức")}</Link>
      </section>
    </main>
  );
}

function PlatformConsole({ session, onSignOut }: { session: PlatformSession; onSignOut: () => void }) {
  const { language, t } = useLanguage();
  const client = useMemo(() => createPlatformClient(session.accessToken), [session.accessToken]);
  const [administrator, setAdministrator] = useState(session.administrator);
  const [tab, setTab] = useState<ConsoleTab>("organizations");
  const [organizations, setOrganizations] = useState<PlatformOrganization[]>([]);
  const [administrators, setAdministrators] = useState<PlatformAdminInfo[]>([]);
  const [audit, setAudit] = useState<PlatformAuditEntry[]>([]);
  const [query, setQuery] = useState("");
  const [organizationStatus, setOrganizationStatus] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const handleError = useCallback((cause: unknown) => {
    if (cause instanceof ApiError && (cause.status === 401 || cause.status === 403)) {
      onSignOut();
      return;
    }
    setError(cause instanceof Error ? cause.message : t("Đã xảy ra lỗi."));
  }, [onSignOut, t]);

  const loadOrganizations = useCallback(async (search = "", status = "") => {
    const params = new URLSearchParams();
    if (search.trim()) params.set("q", search.trim());
    if (status) params.set("status", status);
    const suffix = params.toString();
    setLoading(true);
    setError("");
    try {
      const result = await client.get<{ organizations: PlatformOrganization[] }>(`/api/platform/organizations${suffix ? `?${suffix}` : ""}`);
      setOrganizations(result.organizations);
    } catch (cause) {
      handleError(cause);
    } finally {
      setLoading(false);
    }
  }, [client, handleError]);

  const loadAdministrators = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      setAdministrators(await client.get<PlatformAdminInfo[]>("/api/platform/administrators"));
    } catch (cause) {
      handleError(cause);
    } finally {
      setLoading(false);
    }
  }, [client, handleError]);

  const loadAudit = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      setAudit(await client.get<PlatformAuditEntry[]>("/api/platform/audit"));
    } catch (cause) {
      handleError(cause);
    } finally {
      setLoading(false);
    }
  }, [client, handleError]);

  useEffect(() => {
    client.get<PlatformAdminInfo>("/api/platform/me")
      .then(setAdministrator)
      .catch(handleError);
  }, [client, handleError]);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      if (tab === "organizations") void loadOrganizations();
      else if (tab === "administrators") void loadAdministrators();
      else void loadAudit();
    }, 0);
    return () => window.clearTimeout(timer);
  }, [tab, loadOrganizations, loadAdministrators, loadAudit]);

  const changeOrganizationStatus = async (organization: PlatformOrganization) => {
    const status = organization.status === "active" ? "suspended" : "active";
    const reason = window.prompt(t("Nhập lý do thay đổi trạng thái tổ chức:"));
    if (!reason?.trim()) return;
    setError("");
    setNotice("");
    try {
      await client.patch(`/api/platform/organizations/${organization.id}/status`, { status, reason });
      setNotice(status === "suspended" ? t("Đã tạm ngưng tổ chức.") : t("Đã kích hoạt lại tổ chức."));
      await loadOrganizations(query, organizationStatus);
      if (tab !== "audit") await loadAudit();
    } catch (cause) {
      handleError(cause);
    }
  };

  const changeAdministratorStatus = async (target: PlatformAdminInfo) => {
    const status = target.status === "active" ? "suspended" : "active";
    const reason = window.prompt(t("Nhập lý do thay đổi trạng thái quản trị viên:"));
    if (!reason?.trim()) return;
    setError("");
    setNotice("");
    try {
      await client.patch(`/api/platform/administrators/${target.id}/status`, { status, reason });
      setNotice(status === "suspended" ? t("Đã vô hiệu hóa quản trị viên.") : t("Đã kích hoạt lại quản trị viên."));
      await loadAdministrators();
      await loadAudit();
    } catch (cause) {
      handleError(cause);
    }
  };

  const date = (value: string) => new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-US", {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(value));

  const tabs: { id: ConsoleTab; label: string; icon: IconName }[] = [
    { id: "organizations", label: t("Tổ chức"), icon: "building" },
    { id: "administrators", label: t("Quản trị viên"), icon: "users" },
    { id: "audit", label: t("Nhật ký hệ thống"), icon: "audit" },
  ];

  return (
    <main className="platform-page">
      <header className="platform-header">
        <Link href="/" className="brand"><span className="brand-mark"><Icon name="shield" size={19} /></span><span>executive<b>desk</b></span></Link>
        <div className="platform-account">
          <span><strong>{administrator.displayName}</strong><small>{administrator.email}</small></span>
          <button className="btn small" onClick={onSignOut}><Icon name="logout" size={16} />{t("Đăng xuất")}</button>
        </div>
      </header>

      <div className="platform-main">
        <div className="platform-title">
          <div>
            <p className="eyebrow">{t("BẢNG ĐIỀU KHIỂN NỀN TẢNG")}</p>
            <h1>{t("Quản lý toàn hệ thống")}</h1>
            <p className="muted">{t("Quản lý vòng đời tổ chức và tài khoản quản trị. Không truy cập dữ liệu công việc của các tổ chức.")}</p>
          </div>
          <Link className="platform-back-link" href="/">{t("Vào ứng dụng tổ chức")}</Link>
        </div>

        <nav className="platform-tabs" aria-label={t("Điều hướng quản trị nền tảng")}>
          {tabs.map((item) => (
            <button key={item.id} className={tab === item.id ? "platform-tab active" : "platform-tab"} onClick={() => { setTab(item.id); setError(""); setNotice(""); }}>
              <Icon name={item.icon} size={17} />{item.label}
            </button>
          ))}
        </nav>

        {error && <div className="alert error platform-alert" role="alert"><Icon name="alert" /><span>{error}</span></div>}
        {notice && <div className="alert platform-success" role="status"><Icon name="check" /><span>{notice}</span></div>}

        {tab === "organizations" && (
          <section className="card platform-panel">
            <div className="platform-panel-heading">
              <div><h2>{t("Tổ chức")}</h2><p>{t("Tìm kiếm, xem người quản trị liên hệ và thay đổi trạng thái tổ chức.")}</p></div>
              <span className="badge tone-blue">{organizations.length} / 300</span>
            </div>
            <form className="platform-filters" onSubmit={(event) => { event.preventDefault(); void loadOrganizations(query, organizationStatus); }}>
              <label className="platform-search"><Icon name="search" size={16} /><input value={query} onChange={(event) => setQuery(event.target.value)} placeholder={t("Tìm theo tên hoặc mã tổ chức")} /></label>
              <select aria-label={t("Lọc trạng thái tổ chức")} value={organizationStatus} onChange={(event) => setOrganizationStatus(event.target.value)}>
                <option value="">{t("Tất cả trạng thái")}</option><option value="active">{t("Đang hoạt động")}</option><option value="suspended">{t("Đang tạm ngưng")}</option>
              </select>
              <button className="btn primary" disabled={loading}><Icon name="search" size={16} />{t("Tìm kiếm")}</button>
            </form>
            {loading ? <p className="platform-empty">{t("Đang tải…")}</p> : organizations.length === 0 ? <p className="platform-empty">{t("Không tìm thấy tổ chức.")}</p> : (
              <div className="table-wrap">
                <table className="platform-table">
                  <thead><tr><th>{t("Tổ chức")}</th><th>{t("Quản trị liên hệ")}</th><th>{t("Thành viên")}</th><th>{t("Trạng thái")}</th><th>{t("Thao tác")}</th></tr></thead>
                  <tbody>{organizations.map((organization) => (
                    <tr key={organization.id}>
                      <td><strong>{organization.name}</strong><small>{organization.slug} · {organization.createdAt ? date(organization.createdAt) : t("Chưa ghi nhận")}</small></td>
                      <td>{organization.owner ? <><strong>{organization.owner.name}</strong><small>{organization.owner.email}</small></> : <span className="muted">{t("Chưa có quản trị viên")}</span>}</td>
                      <td>{organization.activeMembers} {t("hoạt động")}<small>{organization.suspendedMembers} {t("đã tạm ngưng")}</small></td>
                      <td><span className={`badge ${organization.status === "active" ? "tone-green" : "tone-red"}`}>{organization.status === "active" ? t("Hoạt động") : t("Tạm ngưng")}</span></td>
                      <td><button className={`btn small ${organization.status === "active" ? "danger" : ""}`} onClick={() => void changeOrganizationStatus(organization)}>
                        {organization.status === "active" ? t("Tạm ngưng") : t("Kích hoạt lại")}
                      </button></td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            )}
          </section>
        )}

        {tab === "administrators" && <AdministratorsPanel
          administrators={administrators}
          currentId={administrator.id}
          loading={loading}
          onCreate={async (data) => {
            setError("");
            setNotice("");
            try {
              await client.post("/api/platform/administrators", data);
              setNotice(t("Đã tạo quản trị viên nền tảng."));
              await loadAdministrators();
              await loadAudit();
              return true;
            } catch (cause) {
              handleError(cause);
              return false;
            }
          }}
          onChangePassword={async (data) => {
            setError("");
            setNotice("");
            try {
              await client.post("/api/platform/auth/change-password", data);
              setNotice(t("Mật khẩu đã được cập nhật."));
              await loadAudit();
              return true;
            } catch (cause) {
              handleError(cause);
              return false;
            }
          }}
          onChangeStatus={(target) => void changeAdministratorStatus(target)}
          date={date}
        />}

        {tab === "audit" && (
          <section className="card platform-panel">
            <div className="platform-panel-heading"><div><h2>{t("Nhật ký hệ thống")}</h2><p>{t("Lưu các thay đổi trạng thái tổ chức và tài khoản quản trị.")}</p></div></div>
            {loading ? <p className="platform-empty">{t("Đang tải…")}</p> : audit.length === 0 ? <p className="platform-empty">{t("Chưa có nhật ký nền tảng.")}</p> : (
              <div className="platform-audit-list">{audit.map((entry) => (
                <article className="platform-audit-row" key={entry.id}>
                  <span className="platform-audit-icon"><Icon name="audit" size={17} /></span>
                  <div><strong>{t(auditActionLabels[entry.action] ?? entry.action)}</strong><small>{entry.actorEmail} · {entry.targetName}</small>{entry.details && <p>{entry.details}</p>}</div>
                  <time>{date(entry.createdAt)}</time>
                </article>
              ))}</div>
            )}
          </section>
        )}
      </div>
    </main>
  );
}

function AdministratorsPanel({ administrators, currentId, loading, onCreate, onChangePassword, onChangeStatus, date }: {
  administrators: PlatformAdminInfo[];
  currentId: string;
  loading: boolean;
  onCreate: (data: { email: string; displayName: string; password: string }) => Promise<boolean>;
  onChangePassword: (data: { currentPassword: string; newPassword: string }) => Promise<boolean>;
  onChangeStatus: (administrator: PlatformAdminInfo) => void;
  date: (value: string) => string;
}) {
  const { t } = useLanguage();
  const [email, setEmail] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [password, setPassword] = useState("");
  const [creating, setCreating] = useState(false);
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [passwordError, setPasswordError] = useState("");
  const [changingPassword, setChangingPassword] = useState(false);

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

  async function submitPasswordChange(event: FormEvent) {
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
        <div className="platform-panel-heading"><div><h2>{t("Thêm quản trị viên")}</h2><p>{t("Chia sẻ mật khẩu ban đầu an toàn và yêu cầu đổi sau khi đăng nhập.")}</p></div></div>
        <form className="form" onSubmit={submit}>
          <label>{t("Họ và tên")}<input required maxLength={100} value={displayName} onChange={(event) => setDisplayName(event.target.value)} /></label>
          <label>{t("Email")}<input type="email" required maxLength={254} value={email} onChange={(event) => setEmail(event.target.value)} /></label>
          <label>{t("Mật khẩu tạm thời (tối thiểu 12 ký tự)")}<input type="password" required minLength={12} maxLength={256} autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} /></label>
          <button className="btn primary" disabled={creating}>{creating ? t("Đang tạo…") : t("Tạo quản trị viên")}</button>
        </form>
        <div className="platform-password-section">
          <div className="platform-panel-heading"><div><h2>{t("Đổi mật khẩu của tôi")}</h2><p>{t("Cập nhật mật khẩu đăng nhập quản trị nền tảng.")}</p></div></div>
          <form className="form" onSubmit={submitPasswordChange}>
            <label>{t("Mật khẩu hiện tại")}<input type="password" autoComplete="current-password" required maxLength={256} value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)} /></label>
            <label>{t("Mật khẩu mới")}<input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={newPassword} onChange={(event) => setNewPassword(event.target.value)} /></label>
            <label>{t("Xác nhận mật khẩu mới")}<input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={confirmPassword} onChange={(event) => setConfirmPassword(event.target.value)} /></label>
            {passwordError && <div className="alert error" role="alert"><Icon name="alert" /><span>{passwordError}</span></div>}
            <button className="btn" disabled={changingPassword}>{changingPassword ? t("Đang lưu…") : t("Đổi mật khẩu")}</button>
          </form>
        </div>
      </div>
    </section>
  );
}
