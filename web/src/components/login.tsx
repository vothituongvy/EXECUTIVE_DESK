"use client";

import { FormEvent, useEffect, useState } from "react";
import Image from "next/image";
import { useRouter } from "next/navigation";
import { ApiError, apiUrl, publicGet, publicPost, savePlatformSession, saveSession, Session, WebLoginResult } from "@/lib/api";
import { Icon, IconName } from "./icons";
import { LanguageSwitch, useLanguage } from "@/lib/i18n";

type DemoAccounts = { password: string; accounts: { email: string; name: string; position: string; description: string }[] };

const features: [IconName, string, string][] = [
  ["sun", "Một màn hình cho cả ngày", "Việc cần làm, lịch họp và đề xuất chờ duyệt – gom về trang Hôm nay."],
  ["tasks", "Giao việc, theo dõi đến cùng", "Biết ngay việc nào trễ hạn, ai đang vướng mắc."],
  ["approval", "Phê duyệt minh bạch", "Duyệt, từ chối, yêu cầu bổ sung – lưu đầy đủ lịch sử."],
  ["delegation", "Ủy quyền khi vắng mặt", "Trao quyền có thời hạn, tự thu hồi khi hết hạn."],
];

export function LoginScreen({ onSignedIn, inviteToken, resetToken = null, onResetDone }: {
  onSignedIn: (session: Session) => void;
  inviteToken: string | null;
  resetToken?: string | null;
  onResetDone?: () => void;
}) {
  const { t } = useLanguage();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [name, setName] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [demo, setDemo] = useState<DemoAccounts | null>(null);
  const [remember, setRemember] = useState(false);
  const [needsCode, setNeedsCode] = useState(false);
  const [code, setCode] = useState("");
  const [forgot, setForgot] = useState(false);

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
        const result = await publicPost<WebLoginResult>("/api/auth/web-login", {
          email, password, remember, twoFactorCode: needsCode ? code : null,
        });
        if (result.accountType === "platform") {
          saveSession(null);
          savePlatformSession(result.session);
          router.push("/platform-admin");
          return;
        }
        savePlatformSession(null);
        onSignedIn({ ...result.session, remember });
      }
    } catch (cause) {
      if (cause instanceof ApiError && cause.details?.requiresTwoFactor === true) {
        // Mật khẩu đúng, tài khoản bật xác thực 2 lớp: hỏi mã 6 số.
        if (needsCode) setError(cause.message);
        setNeedsCode(true);
        setCode("");
        return;
      }
      setError(cause instanceof Error && cause.message !== "Failed to fetch" ? cause.message : `${t("Không kết nối được máy chủ")} (${apiUrl}). ${t("Kiểm tra API đã chạy chưa.")}`);
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="login-screen">
      <section className="login-brand">
        <div className="brand light"><span className="brand-mark"><Image src="/executive-desk-mark.png" alt="" width={34} height={34} /></span><span>executive<b>desk</b></span></div>
        <h1>{t("Điều hành rõ ràng,")}<br />{t("mọi người cùng nhịp.")}</h1>
        <p>{t("Nền tảng điều hành cho ban giám đốc, trợ lý, thư ký và các phòng ban.")}</p>
        <ul>
          {features.map(([icon, title, text]) => (
            <li key={title}><span><Icon name={icon} size={18} /></span><div><strong>{t(title)}</strong><small>{t(text)}</small></div></li>
          ))}
        </ul>
      </section>

      <section className="login-panel">
        <div className="login-language"><LanguageSwitch /></div>
        {resetToken || forgot ? (
          <RecoveryCard resetToken={resetToken} initialEmail={email}
            onBack={() => { setForgot(false); onResetDone?.(); }} />
        ) : (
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
              <label>{t("Họ và tên")}<input value={name} onChange={(e) => setName(e.target.value)} autoComplete="name" /></label>
            ) : (
              <label>{t("Email")}<div className="input-icon"><Icon name="mail" size={16} /><input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoComplete="username" /></div></label>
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
            {needsCode && !inviteToken && (
              <label>{t("Mã xác thực 2 lớp")}
                <div className="input-icon">
                  <Icon name="shield" size={16} />
                  <input value={code} onChange={(e) => setCode(e.target.value)} inputMode="numeric" autoComplete="one-time-code"
                    pattern="[0-9 ]{6,7}" maxLength={7} placeholder="123 456" required autoFocus />
                </div>
                <span className="hint">{t("Mở ứng dụng Authenticator trên điện thoại và nhập mã 6 số của Executive Desk.")}</span>
              </label>
            )}
            {!inviteToken && (
              <div className="login-options">
                <label className="check-line login-remember">
                  <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
                  <span>{t("Ghi nhớ đăng nhập")}</span>
                </label>
                <button type="button" className="link-btn" onClick={() => { setForgot(true); setError(""); }}>{t("Quên mật khẩu?")}</button>
              </div>
            )}
            {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{error}</span></div>}
            <button className="btn primary full lg" disabled={busy}>{busy ? t("Đang xử lý…") : inviteToken ? t("Tham gia") : t("Đăng nhập")} {!busy && <Icon name="arrowRight" />}</button>
          </form>
          <p className="login-help"><Icon name="help" size={14} /> {t("Chưa có tài khoản? Liên hệ quản trị viên tổ chức để nhận lời mời.")}</p>
        </div>
        )}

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

/** Quên mật khẩu (gửi email) hoặc đặt mật khẩu mới từ liên kết trong email (?reset=...). */
function RecoveryCard({ resetToken, initialEmail, onBack }: { resetToken: string | null; initialEmail: string; onBack: () => void }) {
  const { t } = useLanguage();
  const [email, setEmail] = useState(initialEmail);
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError("");
    if (resetToken) {
      if (password.length < 12) return setError(t("Mật khẩu mới phải có ít nhất 12 ký tự."));
      if (password !== confirm) return setError(t("Xác nhận mật khẩu mới không khớp."));
    }
    setBusy(true);
    try {
      const result = resetToken
        ? await publicPost<{ message: string }>("/api/auth/reset-password", { token: resetToken, newPassword: password })
        : await publicPost<{ message: string }>("/api/auth/forgot-password", { email });
      setNotice(result.message);
    } catch (cause) {
      setError(cause instanceof Error && cause.message !== "Failed to fetch" ? cause.message : `${t("Không kết nối được máy chủ")} (${apiUrl}).`);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login-card">
      <p className="eyebrow">{t("KHÔI PHỤC TÀI KHOẢN")}</p>
      <h2>{resetToken ? t("Đặt mật khẩu mới") : t("Quên mật khẩu")}</h2>
      <p className="muted">
        {resetToken
          ? t("Chọn mật khẩu mới (tối thiểu 12 ký tự). Mọi phiên đăng nhập cũ sẽ bị đăng xuất.")
          : t("Nhập email đăng nhập. Nếu email có trong hệ thống, bạn sẽ nhận liên kết đặt lại mật khẩu (hiệu lực 30 phút).")}
      </p>
      {notice ? (
        <>
          <div className="alert" role="status"><Icon name="check" /><span>{notice}</span></div>
          <button type="button" className="btn primary full lg" onClick={onBack}>{t("Về trang đăng nhập")}</button>
        </>
      ) : (
        <form onSubmit={submit} className="form">
          {resetToken ? (
            <>
              <label>{t("Mật khẩu mới")}<div className="input-icon"><Icon name="lock" size={16} /><input type="password" value={password} onChange={(e) => setPassword(e.target.value)} minLength={12} maxLength={256} required autoComplete="new-password" /></div></label>
              <label>{t("Xác nhận mật khẩu mới")}<div className="input-icon"><Icon name="lock" size={16} /><input type="password" value={confirm} onChange={(e) => setConfirm(e.target.value)} required autoComplete="new-password" /></div></label>
            </>
          ) : (
            <label>{t("Email")}<div className="input-icon"><Icon name="mail" size={16} /><input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoComplete="username" /></div></label>
          )}
          {error && <div className="alert error" role="alert"><Icon name="alert" /><span>{error}</span></div>}
          <button className="btn primary full lg" disabled={busy}>{busy ? t("Đang xử lý…") : resetToken ? t("Lưu mật khẩu mới") : t("Gửi liên kết đặt lại")}</button>
          <div className="login-links"><button type="button" className="link-btn" onClick={onBack}>{t("← Quay lại đăng nhập")}</button></div>
        </form>
      )}
    </div>
  );
}
