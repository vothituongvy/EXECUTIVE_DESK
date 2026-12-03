import { useState } from "react";
import { Alert, Linking, Pressable, RefreshControl, ScrollView, Text, TextInput, View } from "react-native";
import { Approval, Home, Meeting, TaskItem } from "./api";
import { approvalStatusLabels, formatDate, formatMoney, formatTime, greeting, priorityLabels, relativeDue, taskStatusLabels } from "./format";
import { Badge, Button, colors, Empty, ErrorText, Loading, Section, Sheet, ui, useDesk, useResource } from "./ui";

export type Tab = "today" | "tasks" | "approvals" | "meetings";

const approvalTone = { pending: "amber", approved: "green", rejected: "red", changes_requested: "blue", withdrawn: "gray" } as const;

// ═════════════ Hàng dữ liệu dùng chung ═════════════

function TaskRow({ task, onOpen, showAssignee }: { task: TaskItem; onOpen: (t: TaskItem) => void; showAssignee?: boolean }) {
  const { client, run } = useDesk();
  const done = task.status === "done";
  return (
    <View style={ui.row}>
      <Pressable
        accessibilityLabel={done ? "Đánh dấu chưa xong" : "Đánh dấu hoàn thành"}
        disabled={!task.canChangeStatus}
        onPress={() => run(() => client.patch(`/tasks/${task.id}`, { status: done ? "in_progress" : "done" }), done ? undefined : "Đã hoàn thành.")}
        hitSlop={10}
        style={{ width: 26, height: 26, borderRadius: 13, borderWidth: 2, borderColor: done ? colors.green : "#C6CFD8", backgroundColor: done ? colors.green : "#fff", alignItems: "center", justifyContent: "center" }}
      >
        {done && <Text style={{ color: "#fff", fontWeight: "700" }}>✓</Text>}
      </Pressable>
      <Pressable style={ui.rowMain} onPress={() => onOpen(task)}>
        <Text style={[ui.rowTitle, done && { color: colors.muted, textDecorationLine: "line-through" }]} numberOfLines={2}>{task.title}</Text>
        <Text style={ui.rowSub} numberOfLines={1}>
          {showAssignee ? `${task.assigneeName} · ` : ""}
          <Text style={task.overdue ? { color: colors.red, fontWeight: "600" } : undefined}>{relativeDue(task.dueAt, done)}</Text>
        </Text>
      </Pressable>
      {task.priority === "urgent" || task.priority === "high" ? <Badge text={priorityLabels[task.priority]} tone={task.priority === "urgent" ? "red" : "amber"} /> : null}
    </View>
  );
}

function MeetingRow({ meeting, onOpen }: { meeting: Meeting; onOpen: (m: Meeting) => void }) {
  return (
    <Pressable style={[ui.row, meeting.status === "cancelled" && { opacity: 0.5 }]} onPress={() => onOpen(meeting)}>
      <View style={{ width: 52 }}>
        <Text style={{ fontWeight: "700", color: colors.ink }}>{formatTime(meeting.startsAt)}</Text>
        <Text style={ui.rowSub}>{formatTime(meeting.endsAt)}</Text>
      </View>
      <View style={ui.rowMain}>
        <Text style={ui.rowTitle} numberOfLines={1}>{meeting.title}</Text>
        <Text style={ui.rowSub} numberOfLines={1}>{meeting.location || "Chưa có địa điểm"} · {meeting.organizerName}</Text>
      </View>
      {meeting.status === "cancelled" ? <Badge text="Đã hủy" tone="red" /> : meeting.myResponse === "pending" ? <Badge text="Cần phản hồi" tone="amber" /> : null}
    </Pressable>
  );
}

function ApprovalRow({ approval, onOpen, outbox }: { approval: Approval; onOpen: (a: Approval) => void; outbox?: boolean }) {
  return (
    <Pressable style={ui.row} onPress={() => onOpen(approval)}>
      <View style={ui.rowMain}>
        <Text style={ui.rowTitle} numberOfLines={1}>{approval.title}</Text>
        <Text style={ui.rowSub} numberOfLines={1}>
          {outbox ? `Gửi ${approval.approverName}` : `Từ ${approval.requesterName}`}
          {approval.amount != null ? ` · ${formatMoney(approval.amount)}` : ""}
          {approval.isDelegatedToMe ? " · duyệt thay" : ""}
        </Text>
      </View>
      <Badge text={approvalStatusLabels[approval.status]} tone={approvalTone[approval.status]} />
    </Pressable>
  );
}

// ═════════════ Chi tiết ═════════════

function TaskSheet({ task, onClose }: { task: TaskItem | null; onClose: () => void }) {
  const { client, run } = useDesk();
  if (!task) return null;
  return (
    <Sheet visible title={task.title} onClose={onClose}>
      <Text style={ui.detail}>Người thực hiện: {task.assigneeName}</Text>
      <Text style={ui.detail}>Người giao: {task.requestedByName}</Text>
      <Text style={[ui.detail, task.overdue && { color: colors.red }]}>Hạn: {formatDate(task.dueAt, true)} ({relativeDue(task.dueAt, task.status === "done")})</Text>
      {!!task.description && <Text style={[ui.detail, { backgroundColor: colors.canvas, padding: 10, borderRadius: 8 }]}>{task.description}</Text>}
      <Text style={ui.label}>Trạng thái</Text>
      <View style={ui.chips}>
        {(Object.keys(taskStatusLabels) as TaskItem["status"][]).map((status) => (
          <Pressable
            key={status}
            disabled={!task.canChangeStatus || status === task.status}
            onPress={async () => { if (await run(() => client.patch(`/tasks/${task.id}`, { status }), "Đã cập nhật.")) onClose(); }}
            style={[ui.chip, status === task.status && ui.chipActive]}
          >
            <Text style={[ui.chipText, status === task.status && { color: colors.green }]}>{taskStatusLabels[status]}</Text>
          </Pressable>
        ))}
      </View>
      {!task.canChangeStatus && <Text style={[ui.rowSub, { marginTop: 8 }]}>Bạn chỉ xem được công việc này.</Text>}
    </Sheet>
  );
}

function MeetingSheet({ meeting, onClose }: { meeting: Meeting | null; onClose: () => void }) {
  const { client, run } = useDesk();
  if (!meeting) return null;
  const meetUrl = meeting.googleMeetUrl;
  const respond = async (response: string) => {
    if (await run(async () => { await client.post(`/meetings/${meeting.id}/respond`, { response }); return true; }, "Đã gửi phản hồi.")) onClose();
  };
  return (
    <Sheet visible title={meeting.title} onClose={onClose}>
      <Text style={ui.detail}>{new Date(meeting.startsAt).toLocaleString("vi-VN", { weekday: "long", day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" })} – {formatTime(meeting.endsAt)}</Text>
      <Text style={ui.detail}>Địa điểm: {meeting.location || "—"}</Text>
      <Text style={ui.detail}>Chủ trì: {meeting.organizerName}</Text>
      {!!meeting.agenda && <Text style={[ui.detail, { backgroundColor: colors.canvas, padding: 10, borderRadius: 8 }]}>{meeting.agenda}</Text>}
      {meeting.status !== "cancelled" && meeting.isOnline && meetUrl && (
        <Button
          title="Tham gia Google Meet"
          kind="primary"
          onPress={async () => {
            try {
              await Linking.openURL(meetUrl);
            } catch {
              Alert.alert("Không thể mở Google Meet", "Hãy thử mở lại liên kết hoặc dùng ứng dụng Google Meet.");
            }
          }}
        />
      )}
      <Text style={ui.label}>Người tham dự</Text>
      {meeting.attendees.map((a) => (
        <Text key={a.userId} style={ui.rowSub}>• {a.name} – {a.response === "accepted" ? "Tham dự" : a.response === "declined" ? "Từ chối" : "Chưa phản hồi"}</Text>
      ))}
      {!!meeting.minutes && <><Text style={ui.label}>Biên bản</Text><Text style={ui.detail}>{meeting.minutes}</Text></>}
      {meeting.myResponse && meeting.status !== "cancelled" && (
        <View style={ui.actions}>
          <Button title="Không tham dự" kind="danger" disabled={meeting.myResponse === "declined"} onPress={() => respond("declined")} />
          <Button title="Tham dự" kind="primary" disabled={meeting.myResponse === "accepted"} onPress={() => respond("accepted")} />
        </View>
      )}
    </Sheet>
  );
}

function ApprovalSheet({ approval, onClose }: { approval: Approval | null; onClose: () => void }) {
  const { client, run } = useDesk();
  const [comment, setComment] = useState("");
  if (!approval) return null;
  const decide = async (decision: "approve" | "reject" | "request_changes") => {
    if ((decision !== "approve") && !comment.trim()) {
      Alert.alert("Cần ghi lý do", "Vui lòng nhập ý kiến để người đề xuất biết cần làm gì.");
      return;
    }
    const ok = await run(() => client.post(`/approvals/${approval.id}/decision`, { decision, comment }),
      decision === "approve" ? "Đã duyệt." : decision === "reject" ? "Đã từ chối." : "Đã yêu cầu bổ sung.");
    if (ok) {
      setComment("");
      onClose();
    }
  };
  return (
    <Sheet visible title={approval.title} onClose={onClose}>
      <View style={{ flexDirection: "row", marginBottom: 8 }}><Badge text={approvalStatusLabels[approval.status]} tone={approvalTone[approval.status]} /></View>
      <Text style={ui.detail}>Người đề xuất: {approval.requesterName} · {approval.department}</Text>
      <Text style={ui.detail}>Người duyệt: {approval.approverName}{approval.onBehalf && approval.decidedByName ? ` (do ${approval.decidedByName} duyệt thay)` : ""}</Text>
      {approval.amount != null && <Text style={[ui.detail, { fontWeight: "700" }]}>Số tiền: {formatMoney(approval.amount)}</Text>}
      {!!approval.description && <Text style={[ui.detail, { backgroundColor: colors.canvas, padding: 10, borderRadius: 8 }]}>{approval.description}</Text>}
      {!!approval.decisionComment && <Text style={ui.info}>Ý kiến: {approval.decisionComment}</Text>}
      {approval.canDecide && (
        <>
          {approval.isDelegatedToMe && <Text style={[ui.info, { marginTop: 8 }]}>Bạn đang duyệt thay {approval.approverName} theo ủy quyền.</Text>}
          <Text style={ui.label}>Ý kiến (bắt buộc khi từ chối / yêu cầu bổ sung)</Text>
          <TextInput style={[ui.input, { minHeight: 70, textAlignVertical: "top", paddingTop: 10 }]} multiline value={comment} onChangeText={setComment} />
          <View style={ui.actions}>
            <Button title="Từ chối" kind="danger" onPress={() => decide("reject")} />
            <Button title="Bổ sung" onPress={() => decide("request_changes")} />
            <Button title="Duyệt" kind="primary" onPress={() => decide("approve")} />
          </View>
        </>
      )}
      {approval.canWithdraw && (
        <View style={ui.actions}>
          <Button title="Rút đề xuất" kind="danger" onPress={() => Alert.alert("Rút đề xuất?", approval.title, [
            { text: "Không", style: "cancel" },
            { text: "Rút lại", style: "destructive", onPress: async () => { if (await run(async () => { await client.post(`/approvals/${approval.id}/withdraw`); return true; }, "Đã rút đề xuất.")) onClose(); } },
          ])} />
        </View>
      )}
    </Sheet>
  );
}

// ═════════════ Màn hình ═════════════

export function TodayScreen({ go }: { go: (tab: Tab) => void }) {
  const { client, me, can } = useDesk();
  const [task, setTask] = useState<TaskItem | null>(null);
  const [meeting, setMeeting] = useState<Meeting | null>(null);
  const [approval, setApproval] = useState<Approval | null>(null);
  const start = new Date();
  start.setHours(0, 0, 0, 0);
  const end = new Date(start.getTime() + 86_400_000);
  const home = useResource(() => client.get<Home>(`/home?from=${start.toISOString()}&to=${end.toISOString()}`), []);

  if (home.loading && !home.data) return <Loading />;
  if (!home.data) return <View style={ui.page}><ErrorText text={home.error ?? "Không tải được dữ liệu."} onRetry={home.reload} /></View>;
  const d = home.data;
  const showApprovals = can("approvals.approve") || d.counts.approvalsWaiting > 0;

  const stat = (label: string, value: number, hint: string, tab: Tab, bad = false) => (
    <Pressable key={label} onPress={() => go(tab)} style={[ui.card, { flexBasis: "47%", flexGrow: 1, padding: 12 }]}>
      <Text style={ui.rowSub}>{label}</Text>
      <Text style={{ fontSize: 28, fontWeight: "700", color: colors.ink }}>{value}</Text>
      <Text style={[ui.rowSub, bad && { color: colors.red, fontWeight: "600" }]}>{hint}</Text>
    </Pressable>
  );

  return (
    <ScrollView contentContainerStyle={ui.page} refreshControl={<RefreshControl refreshing={home.loading} onRefresh={home.reload} />}>
      <View>
        <Text style={ui.h1}>{greeting()}, {me.name.split(" ").slice(-1)[0]}</Text>
        <Text style={ui.sub}>{new Date().toLocaleDateString("vi-VN", { weekday: "long", day: "2-digit", month: "long" })}</Text>
      </View>
      {d.supporting.length > 0 && <Text style={ui.info}>Bạn đang hỗ trợ {d.supporting.map((s) => s.name).join(", ")}.</Text>}
      {me.delegatedToMe.length > 0 && <Text style={ui.info}>Bạn đang được ủy quyền bởi {me.delegatedToMe.map((x) => x.grantorName).join(", ")}.</Text>}
      <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 10 }}>
        {stat("Việc đang mở", d.counts.openTasks, d.counts.overdueTasks ? `${d.counts.overdueTasks} quá hạn` : "Đúng tiến độ", "tasks", d.counts.overdueTasks > 0)}
        {stat("Họp hôm nay", d.counts.meetingsToday, d.meetings[0] ? `Tiếp theo ${formatTime(d.meetings[0].startsAt)}` : "Không có lịch", "meetings")}
        {showApprovals && stat("Chờ tôi duyệt", d.counts.approvalsWaiting, "Đề xuất", "approvals", d.counts.approvalsWaiting > 0)}
        {stat("Đã giao đi", d.counts.followUps, d.counts.overdueFollowUps ? `${d.counts.overdueFollowUps} trễ hạn` : "Đang theo dõi", "tasks", d.counts.overdueFollowUps > 0)}
      </View>
      <Section title="Việc của tôi">
        {d.myTasks.length ? d.myTasks.map((t) => <TaskRow key={t.id} task={t} onOpen={setTask} />) : <Empty text="Không có việc nào đang mở" />}
      </Section>
      <Section title="Lịch hôm nay">
        {d.meetings.length ? d.meetings.map((m) => <MeetingRow key={m.id} meeting={m} onOpen={setMeeting} />) : <Empty text="Hôm nay không có cuộc họp" />}
      </Section>
      {showApprovals && (
        <Section title="Chờ tôi duyệt">
          {d.approvalsWaiting.length ? d.approvalsWaiting.map((a) => <ApprovalRow key={a.id} approval={a} onOpen={setApproval} />) : <Empty text="Không có đề xuất chờ duyệt" />}
        </Section>
      )}
      {d.followUps.length > 0 && (
        <Section title="Việc đã giao – cần theo dõi">
          {d.followUps.map((t) => <TaskRow key={t.id} task={t} onOpen={setTask} showAssignee />)}
        </Section>
      )}
      <TaskSheet task={task} onClose={() => setTask(null)} />
      <MeetingSheet meeting={meeting} onClose={() => setMeeting(null)} />
      <ApprovalSheet approval={approval} onClose={() => setApproval(null)} />
    </ScrollView>
  );
}

export function TasksScreen() {
  const { client, run, can } = useDesk();
  const [view, setView] = useState<"mine" | "assigned_by_me">("mine");
  const [task, setTask] = useState<TaskItem | null>(null);
  const [title, setTitle] = useState("");
  const tasks = useResource(() => client.get<{ items: TaskItem[] }>(`/tasks?view=${view}&status=open`), [view]);

  const quickAdd = async () => {
    if (title.trim().length < 2) return;
    const tomorrow = new Date();
    tomorrow.setDate(tomorrow.getDate() + 1);
    tomorrow.setHours(17, 0, 0, 0);
    if (await run(() => client.post("/tasks", { title, dueAt: tomorrow.toISOString() }), "Đã thêm việc.")) setTitle("");
  };

  return (
    <ScrollView contentContainerStyle={ui.page} keyboardShouldPersistTaps="handled" refreshControl={<RefreshControl refreshing={tasks.loading} onRefresh={tasks.reload} />}>
      <Text style={ui.h1}>Công việc</Text>
      <View style={ui.chips}>
        {([["mine", "Việc của tôi"], ["assigned_by_me", "Tôi đã giao"]] as const).map(([id, label]) => (
          <Pressable key={id} onPress={() => setView(id)} style={[ui.chip, view === id && ui.chipActive]}>
            <Text style={[ui.chipText, view === id && { color: colors.green }]}>{label}</Text>
          </Pressable>
        ))}
      </View>
      {view === "mine" && can("tasks.create") && (
        <View style={{ flexDirection: "row", gap: 8 }}>
          <TextInput style={[ui.input, { flex: 1 }]} placeholder="Thêm nhanh việc cho tôi…" value={title} onChangeText={setTitle} onSubmitEditing={quickAdd} returnKeyType="done" />
          <Button title="Thêm" kind="primary" onPress={quickAdd} />
        </View>
      )}
      {tasks.error && <ErrorText text={tasks.error} onRetry={tasks.reload} />}
      <Section title={view === "mine" ? "Chưa hoàn thành" : "Đang theo dõi"}>
        {tasks.loading && !tasks.data ? <Loading /> : tasks.data?.items.length
          ? tasks.data.items.map((t) => <TaskRow key={t.id} task={t} onOpen={setTask} showAssignee={view !== "mine"} />)
          : <Empty text="Không có công việc" />}
      </Section>
      <TaskSheet task={task} onClose={() => setTask(null)} />
    </ScrollView>
  );
}

export function ApprovalsScreen() {
  const { client, can, me } = useDesk();
  const canApprove = can("approvals.approve") || me.delegatedToMe.some((d) => d.permissions.some((p) => p.startsWith("approvals.")));
  const [box, setBox] = useState<"inbox" | "outbox">(canApprove ? "inbox" : "outbox");
  const [approval, setApproval] = useState<Approval | null>(null);
  const list = useResource(() => client.get<{ items: Approval[] }>(`/approvals?box=${box}${box === "inbox" ? "&status=pending" : ""}`), [box]);

  return (
    <ScrollView contentContainerStyle={ui.page} refreshControl={<RefreshControl refreshing={list.loading} onRefresh={list.reload} />}>
      <Text style={ui.h1}>Phê duyệt</Text>
      <View style={ui.chips}>
        {canApprove && (
          <Pressable onPress={() => setBox("inbox")} style={[ui.chip, box === "inbox" && ui.chipActive]}><Text style={ui.chipText}>Chờ tôi duyệt</Text></Pressable>
        )}
        <Pressable onPress={() => setBox("outbox")} style={[ui.chip, box === "outbox" && ui.chipActive]}><Text style={ui.chipText}>Đề xuất của tôi</Text></Pressable>
      </View>
      {list.error && <ErrorText text={list.error} onRetry={list.reload} />}
      <Section title={box === "inbox" ? "Đang chờ bạn" : "Đã gửi"}>
        {list.loading && !list.data ? <Loading /> : list.data?.items.length
          ? list.data.items.map((a) => <ApprovalRow key={a.id} approval={a} onOpen={setApproval} outbox={box === "outbox"} />)
          : <Empty text={box === "inbox" ? "Không có đề xuất chờ bạn" : "Chưa có đề xuất"} />}
      </Section>
      <Text style={ui.rowSub}>Gửi đề xuất mới trên bản web để đính kèm đầy đủ nội dung.</Text>
      <ApprovalSheet approval={approval} onClose={() => setApproval(null)} />
    </ScrollView>
  );
}

export function MeetingsScreen() {
  const { client } = useDesk();
  const [meeting, setMeeting] = useState<Meeting | null>(null);
  const start = new Date();
  start.setHours(0, 0, 0, 0);
  const end = new Date(start.getTime() + 7 * 86_400_000);
  const list = useResource(() => client.get<{ items: Meeting[] }>(`/meetings?from=${start.toISOString()}&to=${end.toISOString()}`), []);

  const groups = new Map<string, Meeting[]>();
  for (const m of list.data?.items ?? []) {
    const key = new Date(m.startsAt).toLocaleDateString("vi-VN", { weekday: "long", day: "2-digit", month: "2-digit" });
    groups.set(key, [...(groups.get(key) ?? []), m]);
  }

  return (
    <ScrollView contentContainerStyle={ui.page} refreshControl={<RefreshControl refreshing={list.loading} onRefresh={list.reload} />}>
      <Text style={ui.h1}>Lịch họp</Text>
      <Text style={ui.sub}>7 ngày tới</Text>
      {list.error && <ErrorText text={list.error} onRetry={list.reload} />}
      {list.loading && !list.data ? <Loading /> : groups.size === 0 ? <Section title="Lịch trống"><Empty text="Không có cuộc họp trong 7 ngày tới" /></Section>
        : [...groups.entries()].map(([day, items]) => (
          <Section key={day} title={day[0].toUpperCase() + day.slice(1)}>
            {items.map((m) => <MeetingRow key={m.id} meeting={m} onOpen={setMeeting} />)}
          </Section>
        ))}
      <MeetingSheet meeting={meeting} onClose={() => setMeeting(null)} />
    </ScrollView>
  );
}
