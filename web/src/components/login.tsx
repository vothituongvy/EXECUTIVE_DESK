"use client";

import { FormEvent, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { apiUrl, publicGet, publicPost, savePlatformSession, saveSession, Session, WebLoginResult } from "@/lib/api";
import { Icon, IconName } from "./icons";
import { useLanguage } from "@/lib/i18n";

type DemoAccounts = { password: string; accounts: { email: string; name: string; position: string; description: string }[] };

const features: [IconName, string, string][] = [
  ["sun", "Một màn hình cho cả ngày", "Việc cần làm, lịch họp và đề xuất chờ duyệt – gom về trang Hôm nay."],
  ["tasks", "Giao việc, theo dõi đến cùng", "Biết ngay việc nào trễ hạn, ai đang vướng mắc."],
  ["approval", "Phê duyệt minh bạch", "Duyệt, từ chối, yêu cầu bổ sung – lưu đầy đủ lịch sử."],
  ["delegation", "Ủy quyền khi vắng mặt", "Trao quyền có thời hạn, tự thu hồi khi hết hạn."],
];

export function LoginScreen({ onSignedIn, inviteToken }: { onSignedIn: (session: Session) => void; inviteToken: string | null }) {
  const { language, t } = useLanguage();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [name, setName] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [demo, setDemo] = useState<DemoAccounts | null>(null);

  useEffect(() => {
    // Chỉ có ở môi trường Development: gợi ý tài khoản theo từng vai trò để thử giao diện.
    publicGet<DemoAccounts>("/api/demo/accounts").then(setDemo).catch(() => setDemo(null));
  }, []);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      if (inviteToken) {
        const session = await publicPost<Session>("/api/auth/invitations/accept", { token: inviteToken, password, displayName: name || null });
        savePlatformSession(null);
        onSignedIn(session);
      } else {
        const result = await publicPost<WebLoginResult>("/api/auth/web-login", { email, password });
        if (result.accountType === "platform") {
          saveSession(null);
          savePlatformSession(result.session);
          router.push("/platform-admin");
          return;
        }
        savePlatformSession(null);
        onSignedIn(result.session);
      }
    } catch (cause) {
      setError(cause instanceof Error && cause.message !== "Failed to fetch" ? cause.message : `${t("Không kết nối được máy chủ")} (${apiUrl}). ${t("Kiểm tra API đã chạy chưa.")}`);
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="login-screen">
      <section className="login-brand">
        <div className="brand light"><span className="brand-mark">E</span><span>executive<b>desk</b></span></div>
        <h1>{t("Điều hành rõ ràng,")}<br />{t("mọi người cùng nhịp.")}</h1>
        <p>{t("Nền tảng điều hành cho ban giám đốc, trợ lý, thư ký và các phòng ban.")}</p>
        <ul>
          {features.map(([icon, title, text]) => (
            <li key={title}><span><Icon name={icon} size={18} /></span><div><strong>{t(title)}</strong><small>{t(text)}</small></div></li>
          ))}
        </ul>
      </section>

      <section className="login-panel">
        <div className="login-card">
          <p className="eyebrow">{inviteToken ? t("LỜI MỜI THAM GIA") : t("ĐĂNG NHẬP")}</p>
          <h2>{inviteToken ? t("Tham gia tổ chức") : t("Chào mừng trở lại")}</h2>
          <p className="muted">
            {inviteToken
              ? t("Người mới: đặt mật khẩu (tối thiểu 12 ký tự). Đã có tài khoản Executive Desk: nhập mật khẩu hiện tại.")
              : t("Nhập email và mật khẩu. Hệ thống sẽ tự mở khu vực phù hợp.")}
          </p>
          <form onSubmit={submit} className="form">
            {inviteToken ? (
              <label>{t("Họ và tên")}<input value={name} onChange={(e) => setName(e.target.value)} placeholder={t("Để trống nếu đã có tài khoản")} autoComplete="name" /></label>
            ) : (
              <label>{t("Email")}<div className="input-icon"><Icon name="mail" size={16} /><input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoComplete="username" placeholder={language === "en" ? "name@company.com" : "ban@congty.vn"} /></div></label>
            )}
            <label>{t("Mật khẩu")}
              <div className="input-icon">
                <Icon name="lock" size={16} />
                <input type={showPassword ? "text" : "password"} value={password} onChange={(e) => setPassword(e.target.value)} required autoComplete={inviteToken ? "new-password" : "current-password"} />
                <button type="button" className="input-action" onClick={() => setShowPassword((v) => !v)} aria-label={t(showPassword ? "Ẩn mật khẩu" : "Hiện mật khẩu")} aria-pressed={showPassword}>
                  <Icon name={showPassword ? "eyeOff" : "eye"} size={18} />
                </button>
              </div>
            </label>
            {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{error}</span></div>}
            <button className="btn primary full lg" disabled={busy}>{busy ? t("Đang xử lý…") : inviteToken ? t("Tham gia") : t("Đăng nhập")} {!busy && <Icon name="arrowRight" />}</button>
          </form>
          <p className="login-help"><Icon name="help" size={14} /> {t("Quên mật khẩu hoặc chưa có tài khoản? Liên hệ quản trị viên tổ chức của bạn.")}</p>
        </div>

        {demo && !inviteToken && (
          <div className="demo-box">
            <p><Icon name="sparkles" size={14} /> <strong>{t("Môi trường thử nghiệm")}</strong> – {t("chọn một vai trò để điền sẵn (mật khẩu")} <code>{demo.password}</code>):</p>
            <div className="demo-list">
              {demo.accounts.map((account) => (
                <button key={account.email} type="button" title={t(account.description)} className={email === account.email ? "active" : ""}
                  onClick={() => { setEmail(account.email); setPassword(demo.password); }}>
                  <strong>{account.name}</strong>
                  <span>{t(account.position)}</span>
                </button>
              ))}
            </div>
          </div>
        )}
      </section>
    </main>
  );
}
