"use client";

import { useEffect, useRef, useState } from "react";
import { useDesk } from "./desk-context";
import { Icon } from "./icons";
import { useLanguage } from "@/lib/i18n";

type ChatLine = { from: "me" | "bot"; text: string };

export function Assistant() {
  const { client, me } = useDesk();
  const { language, t } = useLanguage();
  const initialLine: ChatLine = {
    from: "bot",
    text: language === "en"
      ? `Hello ${me.name}! I'm your internal assistant. Ask me for a summary of your day, your tasks, meetings or pending approvals, how to use Executive Desk, or ready-made templates for minutes, emails and approval requests.`
      : `Xin chào ${me.name}! Tôi là trợ lý nội bộ. Bạn có thể hỏi: tóm tắt ngày làm việc, việc của tôi, việc trễ hạn, lịch họp, đề xuất chờ duyệt, cách dùng Executive Desk, hoặc lấy mẫu biên bản họp, email, tờ trình.`,
  };
  const [lines, setLines] = useState<ChatLine[]>([]);
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const list = useRef<HTMLDivElement>(null);

  useEffect(() => {
    list.current?.scrollTo({ top: list.current.scrollHeight, behavior: "smooth" });
  }, [lines, busy, error]);

  const ask = async (question: string) => {
    const trimmed = question.trim();
    if (!trimmed || busy) return;
    const history = lines.length > 0 && lines[lines.length - 1].from === "me" ? lines.slice(0, -1) : lines;
    const messages = [
      ...history.map((line) => ({
        role: line.from === "me" ? "user" : "assistant",
        content: line.text.slice(0, 2000),
      })),
      { role: "user", content: trimmed },
    ].slice(-6);
    setLines((current) => [...current, { from: "me" as const, text: trimmed }].slice(-12));
    setText("");
    setError("");
    setBusy(true);
    try {
      const result = await client.post<{ answer: string }>("/assistant/chat", { language, messages });
      setLines((current) => [...current, { from: "bot" as const, text: result.answer }].slice(-12));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : t("Không thể kết nối trợ lý AI."));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="assistant">
      <div className="chat" ref={list} aria-live="polite">
        {(lines.length ? lines : [initialLine]).map((line, i) => (
          <div key={i} className={`bubble ${line.from}`}>
            {line.text}
          </div>
        ))}
        {busy && <div className="bubble bot">{t("Đang suy nghĩ…")}</div>}
        {error && <div className="bubble bot assistant-error" role="alert">{error}</div>}
      </div>
      <div className="chips">
        {[
          "Tóm tắt hôm nay",
          "Việc trễ hạn của tôi",
          "Lịch họp tuần này",
          "Đề xuất chờ duyệt",
          "Soạn biên bản họp",
          "Cách xuất báo cáo ra Excel hoặc PDF?",
        ].map((suggestion) => (
          <button key={suggestion} disabled={busy} onClick={() => void ask(t(suggestion))}>{t(suggestion)}</button>
        ))}
      </div>
      <form className="chat-input" onSubmit={(event) => { event.preventDefault(); void ask(text); }}>
        <input value={text} onChange={(event) => setText(event.target.value)} aria-label={t("Câu hỏi cho trợ lý")} disabled={busy} maxLength={2000} />
        <button className="icon-btn" aria-label={t("Gửi")} disabled={busy || !text.trim()}><Icon name="send" size={16} /></button>
      </form>
      <p className="panel-note">{t("Trợ lý chạy nội bộ trên máy chủ của hệ thống, không gửi câu hỏi ra dịch vụ AI bên ngoài. Chỉ hiển thị dữ liệu bạn có quyền xem.")}</p>
    </div>
  );
}
