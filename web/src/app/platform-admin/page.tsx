"use client";

import { FormEvent, useCallback, useEffect, useMemo, useRef, useState } from "react";
import Link from "next/link";
import Image from "next/image";
import { useRouter } from "next/navigation";
import { Icon, IconName } from "@/components/icons";
import { AdministratorsPanel, CreateOrganizationPanel, OverviewPanel, PasswordPanel } from "@/components/platform-admin/panels";
import { Footer } from "@/components/shell";
import { TwoFactorPanel } from "@/components/two-factor";
import { Avatar, SearchInput } from "@/components/ui";
import { ApiError, createPlatformClient, loadPlatformSession, PlatformAdminInfo, PlatformAuditEntry, PlatformOrganization, PlatformOverview, PlatformSession, savePlatformSession } from "@/lib/api";
import { LanguageProvider, useLanguage } from "@/lib/i18n";

type ConsoleTab = "overview" | "organizations" | "administrators" | "audit" | "account";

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

export default function PlatformAdminPage() {
  return <LanguageProvider><PlatformAdminApp /></LanguageProvider>;
}

function PlatformAdminApp() {
  const router = useRouter();
  const [session, setSession] = useState<PlatformSession | null>(null);
  const [ready, setReady] = useState(false);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setSession(loadPlatformSession());
      setReady(true);
    }, 0);
    return () => window.clearTimeout(timer);
  }, []);

  useEffect(() => {
    if (ready && !session) router.replace("/");
  }, [ready, router, session]);

  const signOut = () => {
    savePlatformSession(null);
    setSession(null);
  };

  if (!ready || !session) return null;
  return <PlatformConsole session={session} onSignOut={signOut} />;
}

function PlatformConsole({ session, onSignOut }: { session: PlatformSession; onSignOut: () => void }) {
  const { language, t } = useLanguage();
  const client = useMemo(() => createPlatformClient(session.accessToken), [session.accessToken]);
  const [administrator, setAdministrator] = useState(session.administrator);
  const [tab, setTab] = useState<ConsoleTab>("overview");
  const [overview, setOverview] = useState<PlatformOverview | null>(null);
  const [organizations, setOrganizations] = useState<PlatformOrganization[]>([]);
  const [administrators, setAdministrators] = useState<PlatformAdminInfo[]>([]);
  const [audit, setAudit] = useState<PlatformAuditEntry[]>([]);
  const [recentActivity, setRecentActivity] = useState<PlatformAuditEntry[]>([]);
  const [recentActivityLoading, setRecentActivityLoading] = useState(false);
  const [query, setQuery] = useState("");
  const [queryInput, setQueryInput] = useState("");
  const [headerSearch, setHeaderSearch] = useState("");
  const [organizationStatus, setOrganizationStatus] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const [creatingOrganization, setCreatingOrganization] = useState(false);
  const [accountMenuOpen, setAccountMenuOpen] = useState(false);
  const skipOrganizationLoad = useRef(false);

  const handleError = useCallback((cause: unknown) => {
    if (cause instanceof ApiError && (cause.status === 401 || cause.status === 403)) {
      onSignOut();
      return;
    }
    setError(cause instanceof Error ? cause.message : t("Đã xảy ra lỗi."));
  }, [onSignOut, t]);

  const loadOverview = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      setOverview(await client.get<PlatformOverview>("/api/platform/overview"));
    } catch (cause) {
      handleError(cause);
    } finally {
      setLoading(false);
    }
  }, [client, handleError]);

  const loadRecentActivity = useCallback(async () => {
    setRecentActivityLoading(true);
    try {
      setRecentActivity(await client.get<PlatformAuditEntry[]>("/api/platform/audit?limit=6"));
    } catch (cause) {
      handleError(cause);
    } finally {
      setRecentActivityLoading(false);
    }
  }, [client, handleError]);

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
      if (tab === "overview") {
        void loadOverview();
        void loadRecentActivity();
      }
      else if (tab === "organizations") {
        if (skipOrganizationLoad.current) skipOrganizationLoad.current = false;
        else void loadOrganizations();
      }
      else if (tab === "administrators") void loadAdministrators();
      else if (tab === "audit") void loadAudit();
    }, 0);
    return () => window.clearTimeout(timer);
  }, [tab, loadOverview, loadRecentActivity, loadOrganizations, loadAdministrators, loadAudit]);

  useEffect(() => {
    if (!accountMenuOpen) return;
    const close = () => setAccountMenuOpen(false);
    const timer = window.setTimeout(() => window.addEventListener("click", close), 0);
    return () => {
      window.clearTimeout(timer);
      window.removeEventListener("click", close);
    };
  }, [accountMenuOpen]);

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
      await loadOverview();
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
      await loadOverview();
    } catch (cause) {
      handleError(cause);
    }
  };

  const date = (value: string) => new Intl.DateTimeFormat(language === "vi" ? "vi-VN" : "en-US", {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(value));

  const changeMyPassword = async (data: { currentPassword: string; newPassword: string }) => {
    setError("");
    setNotice("");
    try {
      await client.post("/api/platform/auth/change-password", data);
      setNotice(t("Mật khẩu đã được cập nhật. Vui lòng đăng nhập lại."));
      // Máy chủ đã thu hồi mọi phiên của tài khoản này.
      window.setTimeout(onSignOut, 1500);
      return true;
    } catch (cause) {
      handleError(cause);
      return false;
    }
  };

  const submitHeaderSearch = (event: FormEvent) => {
    event.preventDefault();
    const search = headerSearch.trim();
    setQuery(search);
    setQueryInput(search);
    setOrganizationStatus("");
    setError("");
    setNotice("");
    if (tab !== "organizations") {
      skipOrganizationLoad.current = true;
      setTab("organizations");
    }
    void loadOrganizations(search, "");
  };

  const navigateTab = (next: ConsoleTab) => {
    setTab(next);
    setError("");
    setNotice("");
    setSidebarOpen(false);
    setAccountMenuOpen(false);
    if (next === "organizations") {
      setQuery("");
      setQueryInput("");
      setOrganizationStatus("");
    }
  };

  const tabs: { id: ConsoleTab; label: string; icon: IconName }[] = [
    { id: "overview", label: t("Tổng quan"), icon: "grid" },
    { id: "organizations", label: t("Tổ chức"), icon: "building" },
    { id: "administrators", label: t("Quản trị viên"), icon: "users" },
    { id: "audit", label: t("Nhật ký hệ thống"), icon: "audit" },
    { id: "account", label: t("Tài khoản"), icon: "user" },
  ];

  return (
    <div className="platform-page app-shell">
      {sidebarOpen && <div className="sidebar-backdrop" onClick={() => setSidebarOpen(false)} />}
      <aside className={`sidebar platform-nav-sidebar ${sidebarOpen ? "open" : ""}`}>
        <Link href="/platform-admin" className="brand"><span className="brand-mark"><Image src="/executive-desk-mark.png" alt="" width={34} height={34} /></span><span>executive<b>desk</b></span></Link>
        <div className="org-card">
          <span className="org-avatar"><Icon name="shield" size={17} /></span>
          <span className="org-text"><strong>{t("Quản trị nền tảng")}</strong><small>{t("Quản lý toàn hệ thống")}</small></span>
        </div>
        <nav aria-label={t("Điều hướng quản trị nền tảng")}>
          <p className="side-label">{t("Quản trị")}</p>
          {tabs.map((item) => (
            <button key={item.id} className={`nav-item ${tab === item.id ? "active" : ""}`}
              onClick={() => navigateTab(item.id)} aria-current={tab === item.id ? "page" : undefined}>
              <Icon name={item.icon} /><span className="nav-label">{item.label}</span>
            </button>
          ))}
        </nav>
      </aside>

      <div className="main-column">
        <header className="header">
          <button className="icon-btn only-sm" onClick={() => setSidebarOpen((open) => !open)} aria-label={t("Mở menu")} aria-expanded={sidebarOpen}><Icon name="menu" /></button>
          <form className="search-box platform-header-search" onSubmit={submitHeaderSearch}>
            <div className="search-field">
              <Icon name="search" size={16} />
              <input value={headerSearch} onChange={(event) => setHeaderSearch(event.target.value)}
                aria-label={t("Tìm kiếm tổ chức")} />
            </div>
          </form>
          <div className="header-right">
            <button className="icon-btn bell" aria-label={t("Mở nhật ký hệ thống")} title={t("Nhật ký hệ thống")}
              onClick={() => navigateTab("audit")}><Icon name="bell" size={20} /></button>
            <div className="dropdown">
              <button className="user-btn" onClick={(event) => { event.stopPropagation(); setAccountMenuOpen((open) => !open); }} aria-expanded={accountMenuOpen}>
                <Avatar name={administrator.displayName} />
                <span className="user-text hide-md"><strong>{administrator.displayName}</strong><small>{t("Quản trị viên hệ thống")}</small></span>
                <Icon name="chevronDown" size={14} />
              </button>
              {accountMenuOpen && (
                <div className="menu right account-menu" onClick={(event) => event.stopPropagation()}>
                  <div className="menu-profile"><strong>{administrator.displayName}</strong><small>{administrator.email}</small></div>
                  <button onClick={() => navigateTab("account")}><Icon name="settings" />{t("Tài khoản")}</button>
                  <button className="danger" onClick={onSignOut}><Icon name="logout" />{t("Đăng xuất")}</button>
                </div>
              )}
            </div>
          </div>
        </header>

        <main className="main">
          <div className="canvas">
        <div className="platform-title">
          <div>
            <p className="eyebrow">{t("BẢNG ĐIỀU KHIỂN NỀN TẢNG")}</p>
            <h1>{t("Quản lý toàn hệ thống")}</h1>
            <p className="muted">{t("Quản lý vòng đời tổ chức và tài khoản quản trị. Không truy cập dữ liệu công việc của các tổ chức.")}</p>
          </div>
        </div>

        <div className="platform-content">
        {error && <div className="alert error platform-alert" role="alert"><Icon name="alert" /><span>{error}</span></div>}
        {notice && <div className="alert platform-success" role="status"><Icon name="check" /><span>{notice}</span></div>}

        {tab === "overview" && (loading ? <section className="card platform-panel"><p className="platform-empty">{t("Đang tải…")}</p></section>
          : overview ? <OverviewPanel overview={overview} recentActivity={recentActivity} recentActivityLoading={recentActivityLoading}
            date={date} onViewAudit={() => navigateTab("audit")} /> : <section className="card platform-panel"><p className="platform-empty">{t("Chưa có dữ liệu thống kê.")}</p></section>)}

        {tab === "organizations" && creatingOrganization && <CreateOrganizationPanel
          onCancel={() => setCreatingOrganization(false)}
          onCreate={async (data) => {
            setError("");
            setNotice("");
            try {
              const created = await client.post<{ name: string; owner: { email: string }; ownerCreated: boolean }>("/api/platform/organizations", data);
              setNotice(`${t("Đã tạo tổ chức")} "${created.name}". ${created.ownerCreated ? t("Owner mới có thể đăng nhập bằng email và mật khẩu tạm thời vừa nhập:") : t("Đã thêm tài khoản có sẵn làm Owner:")} ${created.owner.email}`);
              setCreatingOrganization(false);
              await loadOrganizations(query, organizationStatus);
              await loadAudit();
              await loadOverview();
              return true;
            } catch (cause) {
              handleError(cause);
              return false;
            }
          }}
        />}

        {tab === "organizations" && (
          <section className="card platform-panel">
            <div className="platform-panel-heading">
              <div><h2>{t("Tổ chức")}</h2><p>{t("Tìm kiếm, xem người quản trị liên hệ và thay đổi trạng thái tổ chức.")}</p></div>
              <div className="platform-heading-actions"><span className="badge tone-blue">{organizations.length} / 300</span><button type="button" className="btn primary small" onClick={() => { setCreatingOrganization((open) => !open); setError(""); setNotice(""); }}><Icon name="plus" size={16} />{t("Tạo tổ chức")}</button></div>
            </div>
            <form className="platform-filters" onSubmit={(event) => { event.preventDefault(); const search = queryInput.trim(); setQuery(search); void loadOrganizations(search, organizationStatus); }}>
              <SearchInput className="platform-search" label="Tìm theo tên hoặc mã tổ chức" value={queryInput} onChange={setQueryInput} />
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
              await loadOverview();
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
        {tab === "account" && <>
          <PasswordPanel onChangePassword={changeMyPassword} />
          <section className="card platform-panel platform-two-factor">
            <div className="platform-panel-heading"><div><h2>{t("Xác thực 2 lớp")}</h2><p>{t("Bắt buộc nên bật cho tài khoản quản trị nền tảng.")}</p></div></div>
            <div className="platform-two-factor-body"><TwoFactorPanel client={client} basePath="/api/platform/me/two-factor" /></div>
          </section>
        </>}
          </div>
          </div>
        </main>
        <Footer />
      </div>
    </div>
  );
}
