"use client";

import { FormEvent, useState } from "react";
import { useDesk } from "./desk-context";
import { Icon } from "./icons";
import { LanguageSwitch, useLanguage } from "@/lib/i18n";
import { Card, PageHeader } from "./ui";

export function SettingsPage() {
  const { t } = useLanguage();

  return (
    <>
      <PageHeader icon="key" tone="blue" title="Cài đặt" description="Quản lý ngôn ngữ và mật khẩu tài khoản." />
      <div className="settings-content">
        <Card icon="activity" tone="blue" title={t("Ngôn ngữ hiển thị")}>
          <div className="settings-language">
            <p>{t("Chọn ngôn ngữ dùng trong ứng dụng.")}</p>
            <LanguageSwitch />
          </div>
        </Card>
        <Card icon="key" tone="gray" title={t("Đổi mật khẩu")} subtitle={t("Cập nhật mật khẩu đăng nhập cho tài khoản của bạn.")}>
          <PasswordForm />
        </Card>
      </div>
    </>
  );
}

function PasswordForm() {
  const { client, run } = useDesk();
  const { t } = useLanguage();
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmation, setConfirmation] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");

    if (newPassword.length < 12) {
      setError("Mật khẩu mới phải có ít nhất 12 ký tự.");
      return;
    }
    if (newPassword !== confirmation) {
      setError("Xác nhận mật khẩu mới không khớp.");
      return;
    }

    setBusy(true);
    try {
      const result = await run(
        () => client.post<{ message: string }>("/api/auth/change-password", { currentPassword, newPassword }),
        "Mật khẩu đã được cập nhật.",
      );
      if (result) {
        setCurrentPassword("");
        setNewPassword("");
        setConfirmation("");
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="form settings-form" onSubmit={submit}>
      <label>{t("Mật khẩu hiện tại")}
        <input type="password" value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)}
          autoComplete="current-password" maxLength={256} required />
      </label>
      <label>{t("Mật khẩu mới")}
        <input type="password" value={newPassword} onChange={(event) => setNewPassword(event.target.value)}
          autoComplete="new-password" minLength={12} maxLength={256} required />
      </label>
      <label>{t("Xác nhận mật khẩu mới")}
        <input type="password" value={confirmation} onChange={(event) => setConfirmation(event.target.value)}
          autoComplete="new-password" maxLength={256} required />
      </label>
      {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{t(error)}</span></div>}
      <button className="btn primary" type="submit" disabled={busy}>
        {busy ? t("Đang lưu…") : t("Đổi mật khẩu")}
      </button>
    </form>
  );
}
