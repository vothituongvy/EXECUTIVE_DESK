"use client";

import { ReactNode, useEffect, useState } from "react";
import { initials } from "@/lib/format";
import { Icon, IconName } from "./icons";
import { useLanguage } from "@/lib/i18n";

export type Tone = "gray" | "green" | "red" | "amber" | "blue" | "violet" | "teal";

// ───────────── Đầu trang ─────────────

/** Tiêu đề trang thống nhất: icon phân hệ, tên, mô tả ngắn và nút thao tác chính. Hướng dẫn chi tiết nằm ở trang "Hướng dẫn sử dụng". */
export function PageHeader({ icon, tone = "green", title, description, actions }: {
  icon: IconName; tone?: Tone; title: ReactNode; description?: ReactNode; actions?: ReactNode;
}) {
  const { t } = useLanguage();
  return (
    <header className="page-header">
      <div className="page-title-row">
        <span className={`page-icon tone-${tone}`}><Icon name={icon} size={22} /></span>
        <div className="page-title">
          <h1>{translateNode(title, t)}</h1>
          {description && <p>{translateNode(description, t)}</p>}
        </div>
        {actions && <div className="page-actions">{actions}</div>}
      </div>
    </header>
  );
}

// ───────────── Thẻ số liệu ─────────────

export function StatCard({ icon, tone, label, value, hint, bad, onClick }: {
  icon: IconName; tone: Tone; label: string; value: ReactNode; hint?: ReactNode; bad?: boolean; onClick?: () => void;
}) {
  const { t } = useLanguage();
  return (
    <button className="stat" onClick={onClick} disabled={!onClick}>
      <span className={`stat-icon tone-${tone}`}><Icon name={icon} size={20} /></span>
      <span className="stat-body">
        <span className="stat-label">{t(label)}</span>
        <strong className="stat-value">{value}</strong>
        {hint && <small className={bad ? "bad" : ""}>{translateNode(hint, t)}</small>}
      </span>
    </button>
  );
}

// ───────────── Khối giao diện cơ bản ─────────────

export function Modal({ title, eyebrow, icon, onClose, children, wide = false }: { title: string; eyebrow?: string; icon?: IconName; onClose: () => void; children: ReactNode; wide?: boolean }) {
  const { t } = useLanguage();
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => event.key === "Escape" && onClose();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);
  return (
    <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div className={`modal-card ${wide ? "wide" : ""}`} role="dialog" aria-modal="true" aria-label={t(title)}>
        <div className="modal-head">
          {icon && <span className="modal-icon"><Icon name={icon} size={20} /></span>}
          <div>
            {eyebrow && <p className="eyebrow">{t(eyebrow)}</p>}
            <h2>{t(title)}</h2>
          </div>
          <button type="button" className="icon-btn" onClick={onClose} aria-label={t("Đóng")}><Icon name="close" /></button>
        </div>
        {children}
      </div>
    </div>
  );
}

export function Empty({ title, description, action, icon = "inbox" }: { title: string; description?: ReactNode; action?: ReactNode; icon?: IconName }) {
  const { t } = useLanguage();
  return (
    <div className="empty-state">
      <span className="empty-icon"><Icon name={icon} size={22} /></span>
      <strong>{t(title)}</strong>
      {description && <span>{translateNode(description, t)}</span>}
      {action}
    </div>
  );
}

export function Avatar({ name, index = 0, size = "md", src }: { name: string; index?: number; size?: "sm" | "md" | "lg"; src?: string | null }) {
  if (src) {
    // eslint-disable-next-line @next/next/no-img-element -- ảnh đại diện là data URL nhỏ, không cần tối ưu qua next/image
    return <img className={`avatar avatar-img ${size}`} src={src} alt="" aria-hidden />;
  }
  return <span className={`avatar avatar-${index % 5} ${size}`} aria-hidden>{initials(name) || "?"}</span>;
}

export function Badge({ tone = "gray", children, icon }: { tone?: Tone; children: ReactNode; icon?: IconName }) {
  const { t } = useLanguage();
  return <span className={`badge tone-${tone}`}>{icon && <Icon name={icon} size={12} />}{translateNode(children, t)}</span>;
}

export function Card({ title, subtitle, icon, tone = "gray", action, children, className = "" }: {
  title?: string; subtitle?: string; icon?: IconName; tone?: Tone; action?: ReactNode; children: ReactNode; className?: string;
}) {
  const { t } = useLanguage();
  return (
    <section className={`card ${className}`}>
      {(title || action) && (
        <div className="card-heading">
          {icon && <span className={`card-icon tone-${tone}`}><Icon name={icon} size={16} /></span>}
          <div className="card-title">
            {title && <h2>{t(title)}</h2>}
            {subtitle && <p>{t(subtitle)}</p>}
          </div>
          {action}
        </div>
      )}
      {children}
    </section>
  );
}

export function Tabs<T extends string>({ value, onChange, items }: { value: T; onChange: (value: T) => void; items: { id: T; label: string; count?: number }[] }) {
  const { t } = useLanguage();
  return (
    <div className="tabs" role="tablist">
      {items.map((item) => (
        <button key={item.id} role="tab" aria-selected={value === item.id} className={value === item.id ? "active" : ""} onClick={() => onChange(item.id)}>
          {t(item.label)}
          {item.count ? <span className="tab-count">{item.count}</span> : null}
        </button>
      ))}
    </div>
  );
}

export function Loading({ text = "Đang tải…" }: { text?: string }) {
  const { t } = useLanguage();
  return <div className="loading" aria-live="polite"><span />{t(text)}</div>;
}

export function ErrorBox({ message, onRetry }: { message: string; onRetry?: () => void }) {
  const { t } = useLanguage();
  return (
    <div className="alert error" role="alert">
      <Icon name="alert" />
      <span>{t(message)}</span>
      {onRetry && <button onClick={onRetry}>{t("Thử lại")}</button>}
    </div>
  );
}

export function Notice({ tone = "blue", icon = "info", children }: { tone?: Tone; icon?: IconName; children: ReactNode }) {
  return <div className={`notice tone-${tone}`}><Icon name={icon} /><div>{children}</div></div>;
}

/** Nút có trạng thái "đang xử lý" để tránh bấm hai lần. */
export function AsyncButton({ onClick, children, className = "btn primary", disabled, confirm }: { onClick: () => Promise<unknown>; children: ReactNode; className?: string; disabled?: boolean; confirm?: string }) {
  const { t } = useLanguage();
  const [busy, setBusy] = useState(false);
  return (
    <button
      type="button"
      className={className}
      disabled={busy || disabled}
      onClick={async () => {
        if (confirm && !window.confirm(t(confirm))) return;
        setBusy(true);
        try {
          await onClick();
        } finally {
          setBusy(false);
        }
      }}
    >
      {busy ? t("Đang xử lý…") : translateNode(children, t)}
    </button>
  );
}

function translateNode(value: ReactNode, t: (text: string) => string): ReactNode {
  return typeof value === "string" ? t(value) : value;
}

// ───────────── Ô tìm kiếm ─────────────

/** Ô tìm kiếm thống nhất: biểu tượng kính lúp bên trái, cùng kiểu với ô tìm kiếm trên thanh đầu trang. */
export function SearchInput({ value, onChange, label, className = "" }: {
  value: string;
  onChange: (value: string) => void;
  label: string;
  className?: string;
}) {
  const { t } = useLanguage();
  return (
    <label className={`search-field search-input ${className}`.trim()}>
      <Icon name="search" size={16} />
      <input type="search" value={value} onChange={(event) => onChange(event.target.value)} aria-label={t(label)} placeholder={t(label)} />
    </label>
  );
}
