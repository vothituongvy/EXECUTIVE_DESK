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
      ? `Hello ${me.name}! I'm your internal assistant: I can explain Executive Desk, plan work, draft emails, minutes and approval requests, and support work decisions. I don't answer non-work questions or access your organization's live records.`
      : `Xin chào ${me.name}! Tôi là trợ lý nội bộ: hướng dẫn dùng Executive Desk, lập kế hoạch công việc, soạn email/biên bản/tờ trình và hỗ trợ quyết định công việc. Tôi không trả lời câu hỏi ngoài công việc và không truy cập dữ liệu thực tế của tổ chức.`,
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
          "Giải thích chức năng dự án và Kanban",
          "Cách xuất báo cáo ra Excel hoặc PDF?",
          "Soạn giúp tôi biên bản họp ngắn gọn",
          "Phân quyền cho thành viên như thế nào?",
        ].map((suggestion) => (
          <button key={suggestion} disabled={busy} onClick={() => void ask(t(suggestion))}>{t(suggestion)}</button>
        ))}
      </div>
      <form className="chat-input" onSubmit={(event) => { event.preventDefault(); void ask(text); }}>
        <input value={text} onChange={(event) => setText(event.target.value)} aria-label={t("Câu hỏi cho trợ lý")} disabled={busy} maxLength={2000} />
        <button className="icon-btn" aria-label={t("Gửi")} disabled={busy || !text.trim()}><Icon name="send" size={16} /></button>
      </form>
      <p className="panel-note">{t("Câu hỏi được gửi tới Gemini miễn phí; nội dung có thể được dùng để cải thiện dịch vụ. Không nhập dữ liệu công ty hoặc thông tin nhạy cảm.")}</p>
    </div>
  );
}
