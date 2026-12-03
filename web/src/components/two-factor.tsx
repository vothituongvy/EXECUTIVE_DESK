"use client";

import { FormEvent, useEffect, useState } from "react";
import { useLanguage } from "@/lib/i18n";
import { Icon } from "./icons";

type TwoFactorClient = {
  get: <T>(path: string) => Promise<T>;
  post: <T>(path: string, body?: unknown) => Promise<T>;
};

/**
 * Bật/tắt xác thực 2 lớp (mã 6 số từ Google Authenticator, Microsoft Authenticator…).
 * basePath: "/api/me/two-factor" (thành viên) hoặc "/api/platform/me/two-factor" (quản trị nền tảng).
 */
export function TwoFactorPanel({ client, basePath }: { client: TwoFactorClient; basePath: string }) {
  const { t } = useLanguage();
  const [enabled, setEnabled] = useState<boolean | null>(null);
  const [setup, setSetup] = useState<{ secret: string; uri: string } | null>(null);
  const [disabling, setDisabling] = useState(false);
  const [code, setCode] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    let active = true;
    client.get<{ enabled: boolean }>(basePath)
      .then((result) => { if (active) setEnabled(result.enabled); })
      .catch(() => { if (active) setEnabled(false); });
    return () => { active = false; };
  }, [client, basePath]);

  async function act(action: () => Promise<void>) {
    setBusy(true);
    setError("");
    setNotice("");
    try {
      await action();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : t("Đã có lỗi xảy ra."));
    } finally {
      setBusy(false);
    }
  }

  const start = () => act(async () => {
    setSetup(await client.post<{ secret: string; uri: string }>(`${basePath}/setup`, {}));
    setCode("");
  });

  const enable = (event: FormEvent) => {
    event.preventDefault();
    void act(async () => {
      const result = await client.post<{ message: string }>(`${basePath}/enable`, { code });
      setEnabled(true);
      setSetup(null);
      setCode("");
      setNotice(t(result.message));
    });
  };

  const disable = (event: FormEvent) => {
    event.preventDefault();
    void act(async () => {
      const result = await client.post<{ message?: string }>(`${basePath}/disable`, { password, code });
      setEnabled(false);
      setDisabling(false);
      setCode("");
      setPassword("");
      setNotice(t(result.message ?? "Đã tắt xác thực 2 lớp."));
    });
  };

  if (enabled === null) return <p className="hint">{t("Đang tải…")}</p>;

  return (
    <div className="two-factor">
      {notice && <div className="alert" role="status"><Icon name="check" /><span>{notice}</span></div>}
      {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{error}</span></div>}

      {enabled ? (
        disabling ? (
          <form className="form settings-form" onSubmit={disable}>
            <p className="hint">{t("Nhập mật khẩu và mã 6 số hiện tại để tắt xác thực 2 lớp.")}</p>
            <label>{t("Mật khẩu")}<input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" required /></label>
            <label>{t("Mã xác thực")}<input value={code} onChange={(e) => setCode(e.target.value)} inputMode="numeric" autoComplete="one-time-code" maxLength={7} required /></label>
            <div className="row-actions two-factor-actions">
              <button type="button" className="btn" onClick={() => setDisabling(false)}>{t("Hủy")}</button>
              <button className="btn danger" disabled={busy}>{busy ? t("Đang xử lý…") : t("Tắt xác thực 2 lớp")}</button>
            </div>
          </form>
        ) : (
          <div className="settings-language">
            <p><Icon name="shield" size={14} /> {t("Đang bật: mỗi lần đăng nhập cần thêm mã 6 số từ ứng dụng Authenticator.")}</p>
            <button type="button" className="btn" onClick={() => { setDisabling(true); setNotice(""); }}>{t("Tắt")}</button>
          </div>
        )
      ) : setup ? (
        <form className="form settings-form" onSubmit={enable}>
          <ol className="two-factor-steps">
            <li>{t("Cài Google Authenticator hoặc Microsoft Authenticator trên điện thoại.")}</li>
            <li>{t("Trong ứng dụng, chọn Thêm (+) → Nhập khóa thiết lập, đặt tên “Executive Desk” và nhập khóa sau (loại: dựa trên thời gian):")}</li>
          </ol>
          <code className="two-factor-secret">{setup.secret}</code>
          <p className="hint">{t("Nếu mở trang này trên chính điện thoại có ứng dụng Authenticator, bạn có thể bấm:")} <a href={setup.uri}>{t("Mở trong ứng dụng Authenticator")}</a></p>
          <label>{t("Nhập mã 6 số ứng dụng hiển thị")}<input value={code} onChange={(e) => setCode(e.target.value)} inputMode="numeric" autoComplete="one-time-code" maxLength={7} required autoFocus /></label>
          <div className="row-actions two-factor-actions">
            <button type="button" className="btn" onClick={() => setSetup(null)}>{t("Hủy")}</button>
            <button className="btn primary" disabled={busy}>{busy ? t("Đang xử lý…") : t("Xác nhận và bật")}</button>
          </div>
        </form>
      ) : (
        <div className="settings-language">
          <p>{t("Bảo vệ tài khoản bằng mã 6 số từ điện thoại, kể cả khi mật khẩu bị lộ. Khuyến nghị cho chủ sở hữu và quản trị viên.")}</p>
          <button type="button" className="btn primary" disabled={busy} onClick={() => void start()}>{t("Bắt đầu thiết lập")}</button>
        </div>
      )}
    </div>
  );
}
