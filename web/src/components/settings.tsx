"use client";

import { FormEvent, useState } from "react";
import { useDesk } from "./desk-context";
import { Icon } from "./icons";
import { LanguageSwitch, useLanguage } from "@/lib/i18n";
import { Card, PageHeader } from "./ui";

export type NotificationSettings = { tasks: boolean; meetings: boolean; approvals: boolean; delegations: boolean };
const notificationOptions: { key: keyof NotificationSettings; label: string }[] = [
  { key: "tasks", label: "Công việc" },
  { key: "meetings", label: "Lịch họp" },
  { key: "approvals", label: "Phê duyệt" },
  { key: "delegations", label: "Ủy quyền" },
];

export function SettingsPage({ notificationSettings, onNotificationSettingsChange }: {
  notificationSettings: NotificationSettings;
  onNotificationSettingsChange: (settings: NotificationSettings) => void;
}) {
  const { t } = useLanguage();

  return (
    <>
      <PageHeader icon="settings" tone="blue" title="Cài đặt" description="Quản lý ngôn ngữ, thông báo và mật khẩu tài khoản." />
      <div className="settings-content">
        <Card icon="bell" tone="blue" title={t("Cài đặt thông báo")}>
          <div className="notification-settings">
            {notificationOptions.map(({ key, label }) => (
              <label key={key} className="notification-setting">
                <span>{t(label)}</span>
                <input type="checkbox" checked={notificationSettings[key]}
                  onChange={(event) => onNotificationSettingsChange({ ...notificationSettings, [key]: event.target.checked })} />
              </label>
            ))}
          </div>
        </Card>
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
