"use client";

import { FormEvent, useEffect, useState } from "react";
import { Meeting, saveBlob } from "@/lib/api";
import { formatTime, toLocalInput } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import { Icon } from "./icons";
import { AsyncButton, Badge, Card, Empty, ErrorBox, Loading, Modal, PageHeader, SearchInput } from "./ui";

const responseLabels: Record<string, string> = { pending: "Chưa phản hồi", accepted: "Tham dự", declined: "Đã từ chối" };

export function MeetingRow({ meeting, onOpen }: { meeting: Meeting; onOpen: (meeting: Meeting) => void }) {
  const { t, language } = useLanguage();
  // Thời điểm hiển thị cố định cho mỗi lần mount; danh sách tự tải lại khi có thay đổi.
  const [now] = useState(() => Date.now());
  const live = new Date(meeting.startsAt).getTime() <= now && new Date(meeting.endsAt).getTime() > now;
  return (
    <button className={`meeting-row ${meeting.status === "cancelled" ? "cancelled" : ""}`} onClick={() => onOpen(meeting)}>
      <span className="time">{formatTime(meeting.startsAt, language)}<small>{formatTime(meeting.endsAt, language)}</small></span>
      <span className="meeting-main">
        <strong>{meeting.title}</strong>
        <span className="meta-line"><Icon name="pin" size={13} />{meeting.location || t("Chưa có địa điểm")}<Icon name="users" size={13} />{meeting.attendees.length} {language === "en" ? meeting.attendees.length === 1 ? "person" : "people" : "người"} · {meeting.organizerName}</span>
      </span>
      {meeting.status === "cancelled" ? <Badge tone="red" icon="close">{t("Đã hủy")}</Badge>
        : live ? <Badge tone="green" icon="clock">{t("Đang diễn ra")}</Badge>
        : meeting.myResponse === "pending" ? <Badge tone="amber" icon="bell">{t("Cần phản hồi")}</Badge> : null}
    </button>
  );
}

function dayKey(value: string, language: "vi" | "en") {
  return new Date(value).toLocaleDateString(language === "en" ? "en-US" : "vi-VN", { weekday: "long", day: "2-digit", month: "2-digit" });
}

export function MeetingsPage({ openNew = false }: { openNew?: boolean }) {
  const { t, language } = useLanguage();
  const { client, run } = useDesk();
  const [weekOffset, setWeekOffset] = useState(0);
  const [creating, setCreating] = useState(openNew);
  const [selected, setSelected] = useState<Meeting | null>(null);

  const start = new Date();
  start.setHours(0, 0, 0, 0);
  start.setDate(start.getDate() - ((start.getDay() + 6) % 7) + weekOffset * 7); // Thứ Hai
  const end = new Date(start);
  end.setDate(end.getDate() + 7);

  const meetings = useResource(
    () => client.get<{ items: Meeting[]; canCreate: boolean; scope: string }>(`/meetings?from=${start.toISOString()}&to=${end.toISOString()}`),
    [weekOffset],
  );

  const groups = new Map<string, Meeting[]>();
  for (const meeting of meetings.data?.items ?? []) {
    const key = dayKey(meeting.startsAt, language);
    groups.set(key, [...(groups.get(key) ?? []), meeting]);
  }

  return (
    <>
      <PageHeader
        icon="calendar"
        tone="violet"
        title="Lịch họp"
        description={<>{t("Tuần")} {start.toLocaleDateString(language === "en" ? "en-US" : "vi-VN")} – {new Date(end.getTime() - 1).toLocaleDateString(language === "en" ? "en-US" : "vi-VN")} · {meetings.data?.scope === "organization" ? t("toàn tổ chức") : meetings.data?.scope === "department" ? t("phòng ban của bạn") : t("các cuộc họp bạn tham gia")}</>}
        actions={
          <>
            <div className="segmented">
              <button onClick={() => setWeekOffset((w) => w - 1)} aria-label={t("Tuần trước")}><Icon name="chevronLeft" /></button>
              <button onClick={() => setWeekOffset(0)} className={weekOffset === 0 ? "active" : ""}>{t("Tuần này")}</button>
              <button onClick={() => setWeekOffset((w) => w + 1)} aria-label={t("Tuần sau")}><Icon name="chevronRight" /></button>
            </div>
            <AsyncButton className="btn" onClick={() => run(async () => {
              saveBlob(await client.download("/meetings/export.ics?days=90"), "lich-hop-executive-desk.ics");
              return true;
            }, "Đã tải lịch họp. Mở tệp .ics để thêm vào Google Calendar hoặc Outlook.")}><Icon name="download" size={16} /> {t("Xuất lịch (.ics)")}</AsyncButton>
            {meetings.data?.canCreate && <button className="btn primary" onClick={() => setCreating(true)}><Icon name="plus" /> {t("Đặt lịch họp")}</button>}
          </>
        }
      />
      {meetings.error && <ErrorBox message={meetings.error} onRetry={meetings.reload} />}
      {meetings.loading && !meetings.data ? <Loading /> : groups.size === 0 ? (
        <Card><Empty icon="calendar" title="Không có cuộc họp trong tuần" description="Lịch họp bạn được mời sẽ hiện ở đây. Dùng nút ‹ › để xem tuần khác." /></Card>
      ) : (
        <div className="day-groups">
          {[...groups.entries()].map(([day, items]) => (
            <Card key={day} icon="calendar" tone="violet" title={day[0].toUpperCase() + day.slice(1)} subtitle={`${items.length} ${t("cuộc họp")}`}>
              <div className="list">{items.map((m) => <MeetingRow key={m.id} meeting={m} onOpen={setSelected} />)}</div>
            </Card>
          ))}
        </div>
      )}
      {creating && <NewMeetingModal onClose={() => setCreating(false)} />}
      {selected && <MeetingDetailModal meeting={selected} onClose={() => setSelected(null)} />}
    </>
  );
}

export function NewMeetingModal({ onClose }: { onClose: () => void }) {
  const { t } = useLanguage();
  const { client, run, me, people, toast } = useDesk();
  const [attendees, setAttendees] = useState<string[]>([]);
  const [filter, setFilter] = useState("");
  const [busy, setBusy] = useState(false);
  const [isOnline, setIsOnline] = useState(false);
  const [googleCalendar, setGoogleCalendar] = useState<{ configured: boolean; connected: boolean } | null>(null);
  const [googleCalendarError, setGoogleCalendarError] = useState("");
  const start = new Date();
  start.setHours(start.getHours() + 1, 0, 0, 0);
  const end = new Date(start.getTime() + 60 * 60 * 1000);

  useEffect(() => {
    let active = true;
    client.get<{ configured: boolean; connected: boolean }>("/google-calendar/status")
      .then((status) => active && setGoogleCalendar(status))
      .catch((cause: unknown) => active && setGoogleCalendarError(
        cause instanceof Error ? cause.message : t("Không kiểm tra được kết nối Google Calendar."),
      ));
    return () => { active = false; };
  }, [client, t]);

  async function connectGoogleCalendar() {
    const result = await run(() => client.post<{ url: string }>("/google-calendar/connect"), "Đang mở kết nối Google Calendar.");
    if (result) window.location.assign(result.url);
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    setBusy(true);
    const result = await run(() => client.post<{ conflicts: string[] }>("/meetings", {
      title: form.get("title"),
      agenda: form.get("agenda"),
      location: form.get("location"),
      organizerId: form.get("organizerId") || null,
      startsAt: new Date(String(form.get("startsAt"))).toISOString(),
      endsAt: new Date(String(form.get("endsAt"))).toISOString(),
      attendeeIds: attendees,
      isOnline,
    }), "Đã gửi thư mời họp.");
    setBusy(false);
    if (result) {
      if (result.conflicts.length) toast(`${t("Lưu ý trùng lịch")}: ${result.conflicts.join(", ")}`, "info");
      onClose();
    }
  }

  const visible = people.filter((p) => p.id !== me.id && `${p.name} ${p.department}`.toLowerCase().includes(filter.toLowerCase()));
  const onlineReady = !isOnline || googleCalendar?.connected === true;

  return (
    <Modal title="Đặt lịch họp" eyebrow="CUỘC HỌP" icon="calendar" onClose={onClose} wide>
      <form className="form" onSubmit={submit}>
        <label>{t("Tên cuộc họp")}<input name="title" required minLength={2} autoFocus /></label>
        <div className="grid-3">
          <label>{t("Bắt đầu")}<input name="startsAt" type="datetime-local" required defaultValue={toLocalInput(start)} /></label>
          <label>{t("Kết thúc")}<input name="endsAt" type="datetime-local" required defaultValue={toLocalInput(end)} /></label>
          {!isOnline && <label>{t("Địa điểm")}<input name="location" /></label>}
        </div>
        <label className="check-line meeting-online-toggle">
          <input type="checkbox" checked={isOnline} onChange={(event) => setIsOnline(event.target.checked)} />
          <span>{t("Họp trực tuyến bằng Google Meet")}</span>
        </label>
        {isOnline && (
          <div className="google-calendar-connect">
            {googleCalendarError ? <p className="alert error">{googleCalendarError}</p>
              : googleCalendar?.connected ? (
                <>
                  <p className="hint">{t("Google Calendar đã được kết nối. Link Meet sẽ được tạo tự động.")}</p>
                  <button type="button" className="btn" onClick={connectGoogleCalendar}>{t("Kết nối lại Google Calendar")}</button>
                </>
              )
              : googleCalendar?.configured ? (
                <>
                  <p className="hint">{t("Kết nối tài khoản Google của bạn để tạo link Meet và gửi lời mời lịch.")}</p>
                  <button type="button" className="btn" onClick={connectGoogleCalendar}>{t("Kết nối Google Calendar")}</button>
                </>
              ) : googleCalendar ? <p className="alert error">{t("Google Calendar chưa được cấu hình trên máy chủ.")}</p>
                : <p className="hint">{t("Đang kiểm tra kết nối Google Calendar…")}</p>}
          </div>
        )}
        {me.supports.length > 0 && (
          <label>{t("Chủ trì")}
            <select name="organizerId" defaultValue={me.supports[0].id}>
              <option value={me.id}>{t("Tôi")}</option>
              {me.supports.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
            </select>
          </label>
        )}
        <label>{t("Nội dung / chương trình")}<textarea name="agenda" rows={3} /></label>
        <fieldset className="picker">
          <legend>{t("Người tham dự")} ({attendees.length}) <span className="hint">– {t("bạn tự động có trong danh sách")}</span></legend>
          <SearchInput className="search" label="Tìm người…" value={filter} onChange={setFilter} />
          <div className="picker-list">
            {visible.map((p) => (
              <label key={p.id} className="check-line">
                <input type="checkbox" checked={attendees.includes(p.id)} onChange={(e) => setAttendees((list) => e.target.checked ? [...list, p.id] : list.filter((x) => x !== p.id))} />
                <span className="meeting-attendee-info">
                  <strong>{p.name}</strong>
                  <small>{t(p.position || p.department)}</small>
                </span>
              </label>
            ))}
          </div>
        </fieldset>
        <div className="modal-actions">
          <button type="button" className="btn" onClick={onClose}>{t("Hủy")}</button>
          <button className="btn primary" disabled={busy || !onlineReady}>
            {busy ? t("Đang gửi…") : onlineReady ? t("Gửi thư mời") : t("Kết nối Google Calendar trước")}
          </button>
        </div>
      </form>
    </Modal>
  );
}

export function MeetingDetailModal({ meeting, onClose }: { meeting: Meeting; onClose: () => void }) {
  const { t, language } = useLanguage();
  const { client, run } = useDesk();
  const [minutes, setMinutes] = useState(meeting.minutes);
  const respond = (response: string) => run(async () => { await client.post(`/meetings/${meeting.id}/respond`, { response }); return true; }, "Đã gửi phản hồi.").then((ok) => ok && onClose());

  return (
    <Modal title={meeting.title} eyebrow="CUỘC HỌP" icon="calendar" onClose={onClose} wide>
      <dl className="details">
        <dt>{t("Thời gian")}</dt><dd>{new Date(meeting.startsAt).toLocaleString(language === "en" ? "en-US" : "vi-VN", { weekday: "long", day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" })} – {formatTime(meeting.endsAt, language)}</dd>
        <dt>{t("Địa điểm")}</dt><dd>{meeting.location || "—"}</dd>
        <dt>{t("Chủ trì")}</dt><dd>{meeting.organizerName}</dd>
      </dl>
      {meeting.status !== "cancelled" && meeting.isOnline && meeting.googleMeetUrl && (
        <a className="btn primary meeting-join" href={meeting.googleMeetUrl} target="_blank" rel="noopener noreferrer">
          {t("Tham gia Google Meet")}
        </a>
      )}
      {meeting.agenda && <p className="description">{meeting.agenda}</p>}
      <div className="attendees">
        {meeting.attendees.map((a) => <span key={a.userId} className={`attendee ${a.response}`}>{a.name}<small>{t(responseLabels[a.response])}</small></span>)}
      </div>
      {meeting.status === "cancelled" ? <p className="alert error">{t("Cuộc họp đã bị hủy.")}</p> : meeting.myResponse && (
        <div className="status-picker">
          <span className="hint">{t("Bạn sẽ tham dự?")}</span>
          <button className={`chip ${meeting.myResponse === "accepted" ? "active" : ""}`} onClick={() => respond("accepted")}>{t("Tham dự")}</button>
          <button className={`chip ${meeting.myResponse === "declined" ? "active" : ""}`} onClick={() => respond("declined")}>{t("Không tham dự")}</button>
        </div>
      )}
      {meeting.canManage && meeting.status !== "cancelled" && (
        <label>{t("Biên bản / kết luận cuộc họp")}
          <textarea rows={4} value={minutes} onChange={(e) => setMinutes(e.target.value)} aria-label={t("Ghi kết luận, chỉ đạo, người phụ trách…")} />
        </label>
      )}
      {!meeting.canManage && meeting.minutes && <div className="description"><strong>{t("Biên bản:")}</strong> {meeting.minutes}</div>}
      <div className="modal-actions">
        {meeting.canManage && meeting.status !== "cancelled" && (
          <>
            <AsyncButton className="btn danger" confirm="Hủy cuộc họp và báo cho mọi người?" onClick={async () => {
              const ok = await run(async () => { await client.post(`/meetings/${meeting.id}/cancel`); return true; }, "Đã hủy cuộc họp.");
              if (ok) onClose();
            }}>{t("Hủy họp")}</AsyncButton>
            <AsyncButton className="btn" disabled={minutes === meeting.minutes} onClick={async () => {
              const ok = await run(() => client.patch(`/meetings/${meeting.id}`, { minutes }), "Đã lưu biên bản.");
              if (ok) onClose();
            }}>{t("Lưu biên bản")}</AsyncButton>
          </>
        )}
        <button className="btn primary" onClick={onClose}>{t("Đóng")}</button>
      </div>
    </Modal>
  );
}
