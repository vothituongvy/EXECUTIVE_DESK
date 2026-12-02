import { StatusBar } from "expo-status-bar";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { ActivityIndicator, KeyboardAvoidingView, Platform, Pressable, ScrollView, StatusBar as RNStatusBar, Text, TextInput, View } from "react-native";
import { ApiError, apiUrl, createClient, Me, Person, publicGet, publicPost, Session } from "./src/api";
import { connectHub } from "./src/realtime";
import { ApprovalsScreen, MeetingsScreen, Tab, TasksScreen, TodayScreen } from "./src/screens";
import { Button, colors, DeskProvider, ErrorText, Sheet, ui } from "./src/ui";

const topInset = Platform.OS === "android" ? (RNStatusBar.currentHeight ?? 24) : 50;

export default function App() {
  // Phiên chỉ giữ trong bộ nhớ. Muốn nhớ đăng nhập: cài expo-secure-store và lưu token ở đó (không dùng AsyncStorage cho token).
  const [session, setSession] = useState<Session | null>(null);
  return (
    <View style={{ flex: 1, backgroundColor: colors.canvas, paddingTop: topInset }}>
      <StatusBar style="dark" />
      {session ? <Workspace key={session.accessToken} session={session} onSession={setSession} onSignOut={() => setSession(null)} /> : <Login onSignedIn={setSession} />}
    </View>
  );
}

type DemoAccounts = { password: string; accounts: { email: string; name: string; position: string }[] };

function Login({ onSignedIn }: { onSignedIn: (s: Session) => void }) {
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [demo, setDemo] = useState<DemoAccounts | null>(null);

  useEffect(() => {
    publicGet<DemoAccounts>("/api/demo/accounts").then(setDemo).catch(() => setDemo(null));
  }, []);

  const signIn = async () => {
    if (!email.trim() || !password) {
      setError("Vui lòng nhập email và mật khẩu.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      onSignedIn(await publicPost<Session>("/api/auth/login", { email: email.trim(), password }));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Không thể kết nối máy chủ.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === "ios" ? "padding" : undefined} style={{ flex: 1 }}>
      <ScrollView contentContainerStyle={{ padding: 24, gap: 4 }} keyboardShouldPersistTaps="handled">
        <View style={{ width: 52, height: 52, borderRadius: 14, backgroundColor: colors.greenSoft, alignItems: "center", justifyContent: "center", marginBottom: 18 }}>
          <Text style={{ color: colors.green, fontSize: 28, fontWeight: "700" }}>E</Text>
        </View>
        <Text style={ui.h1}>Executive Desk</Text>
        <Text style={ui.sub}>Việc hôm nay, lịch họp và đề xuất chờ duyệt – ngay trên điện thoại.</Text>
        <Text style={ui.label}>Email</Text>
        <TextInput style={ui.input} value={email} onChangeText={setEmail} autoCapitalize="none" autoComplete="email" keyboardType="email-address" placeholder="ban@congty.vn" placeholderTextColor="#9AA6B2" />
        <Text style={ui.label}>Mật khẩu</Text>
        <TextInput style={ui.input} value={password} onChangeText={setPassword} secureTextEntry autoComplete="password" onSubmitEditing={signIn} placeholderTextColor="#9AA6B2" />
        {!!error && <View style={{ marginTop: 12 }}><ErrorText text={error} /></View>}
        <View style={{ marginTop: 18 }}>
          {busy ? <ActivityIndicator color={colors.green} /> : <Button title="Đăng nhập" kind="primary" onPress={signIn} />}
        </View>
        {demo && (
          <View style={{ marginTop: 24, gap: 8 }}>
            <Text style={ui.rowSub}>Tài khoản demo (mật khẩu {demo.password}) – chạm để điền:</Text>
            <View style={{ flexDirection: "row", flexWrap: "wrap", gap: 8 }}>
              {demo.accounts.map((a) => (
                <Pressable key={a.email} onPress={() => { setEmail(a.email); setPassword(demo.password); }} style={[ui.card, { padding: 10, flexBasis: "47%", flexGrow: 1 }]}>
                  <Text style={{ fontWeight: "700", color: colors.ink }}>{a.name}</Text>
                  <Text style={ui.rowSub} numberOfLines={1}>{a.position}</Text>
                </Pressable>
              ))}
            </View>
          </View>
        )}
        <Text style={[ui.rowSub, { textAlign: "center", marginTop: 20 }]}>API: {apiUrl}</Text>
      </ScrollView>
    </KeyboardAvoidingView>
  );
}

function Workspace({ session, onSession, onSignOut }: { session: Session; onSession: (s: Session) => void; onSignOut: () => void }) {
  const client = useMemo(() => createClient(session.accessToken, session.organizationId), [session]);
  const [me, setMe] = useState<Me | null>(null);
  const [people, setPeople] = useState<Person[]>([]);
  const [error, setError] = useState("");
  const [tab, setTab] = useState<Tab>("today");
  const [tick, setTick] = useState(0);
  const [banner, setBanner] = useState<{ text: string; tone: string } | null>(null);
  const [profileOpen, setProfileOpen] = useState(false);
  const [profileVersion, setProfileVersion] = useState(0);
  const bannerTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  const notify = useCallback((text: string, tone = "info") => {
    setBanner({ text, tone });
    if (bannerTimer.current) clearTimeout(bannerTimer.current);
    bannerTimer.current = setTimeout(() => setBanner(null), 4000);
  }, []);
  const refresh = useCallback(() => setTick((t) => t + 1), []);

  useEffect(() => {
    let alive = true;
    Promise.all([client.get<Me>("/api/me"), client.get<Person[]>("/directory").catch(() => [] as Person[])])
      .then(([profile, directory]) => {
        if (!alive) return;
        setMe(profile);
        setPeople(directory);
      })
      .catch((cause: unknown) => {
        if (!alive) return;
        if (cause instanceof ApiError && cause.status === 401) onSignOut();
        else setError(cause instanceof Error ? cause.message : "Không tải được hồ sơ.");
      });
    return () => {
      alive = false;
    };
  }, [client, profileVersion, onSignOut]);

  useEffect(() => connectHub(apiUrl, session.accessToken, (name, payload) => {
    const p = (payload ?? {}) as Record<string, unknown>;
    const text: Record<string, string> = {
      "task.assigned": `Việc mới: ${p.title}`,
      "meeting.invited": `Mời họp: ${p.title}`,
      "meeting.cancelled": `Hủy họp: ${p.title}`,
      "approval.requested": `Đề xuất chờ duyệt: ${p.title}`,
      "approval.decided": `Đề xuất “${p.title}” đã được xử lý`,
      "delegation.created": "Bạn vừa được ủy quyền",
    };
    if (name === "permissions.changed" || name === "delegation.created") setProfileVersion((v) => v + 1);
    if (text[name]) notify(text[name]);
    refresh();
  }), [session.accessToken, notify, refresh]);

  if (error) return <View style={ui.page}><ErrorText text={error} onRetry={() => { setError(""); setProfileVersion((v) => v + 1); }} /><Button title="Đăng xuất" onPress={onSignOut} /></View>;
  if (!me) return <ActivityIndicator style={{ marginTop: 60 }} color={colors.green} />;

  const isGuest = me.kind === "guest";
  const tabs: { id: Tab; label: string; icon: string }[] = isGuest
    ? [{ id: "meetings", label: "Lịch họp", icon: "◷" }]
    : [
        { id: "today", label: "Hôm nay", icon: "☀" },
        { id: "tasks", label: "Công việc", icon: "✓" },
        { id: "approvals", label: "Phê duyệt", icon: "✎" },
        { id: "meetings", label: "Lịch họp", icon: "◷" },
      ];
  const current = tabs.some((t) => t.id === tab) ? tab : tabs[0].id;

  const switchOrg = async (organizationId: string) => {
    try {
      onSession(await client.post<Session>("/api/auth/switch-organization", { organizationId }));
    } catch (cause) {
      notify(cause instanceof Error ? cause.message : "Không chuyển được tổ chức.", "error");
    }
  };

  return (
    <DeskProvider value={{ client, me, people, tick, refresh, notify }}>
      <View style={{ flexDirection: "row", alignItems: "center", justifyContent: "space-between", paddingHorizontal: 16, paddingVertical: 10, borderBottomWidth: 1, borderBottomColor: colors.line, backgroundColor: "#fff" }}>
        <View style={{ flex: 1 }}>
          <Text style={{ fontWeight: "700", color: colors.ink }} numberOfLines={1}>{me.organizationName}</Text>
          <Text style={ui.rowSub} numberOfLines={1}>{me.position || me.roles.map((r) => r.name).join(", ")}</Text>
        </View>
        <Pressable onPress={() => setProfileOpen(true)} style={{ width: 38, height: 38, borderRadius: 19, backgroundColor: "#EFDFCC", alignItems: "center", justifyContent: "center" }} accessibilityLabel="Tài khoản">
          <Text style={{ fontWeight: "700", color: "#765339" }}>{me.name.split(" ").slice(-1)[0][0]}</Text>
        </Pressable>
      </View>
      {banner && (
        <Pressable onPress={() => setBanner(null)} style={{ margin: 10, padding: 12, borderRadius: 10, backgroundColor: banner.tone === "error" ? colors.red : banner.tone === "success" ? "#1D6B4C" : colors.navy }}>
          <Text style={{ color: "#fff" }}>{banner.text}</Text>
        </Pressable>
      )}
      <View style={{ flex: 1 }}>
        {current === "today" && <TodayScreen go={setTab} />}
        {current === "tasks" && <TasksScreen />}
        {current === "approvals" && <ApprovalsScreen />}
        {current === "meetings" && <MeetingsScreen />}
      </View>
      <View style={{ flexDirection: "row", borderTopWidth: 1, borderTopColor: colors.line, backgroundColor: "#fff", paddingBottom: Platform.OS === "ios" ? 24 : 6, paddingTop: 6 }}>
        {tabs.map((t) => (
          <Pressable key={t.id} onPress={() => setTab(t.id)} style={{ flex: 1, alignItems: "center", paddingVertical: 4 }} accessibilityRole="tab" accessibilityState={{ selected: current === t.id }}>
            <Text style={{ fontSize: 18, color: current === t.id ? colors.green : colors.muted }}>{t.icon}</Text>
            <Text style={{ fontSize: 12, fontWeight: current === t.id ? "700" : "500", color: current === t.id ? colors.green : colors.muted }}>{t.label}</Text>
          </Pressable>
        ))}
      </View>
      <Sheet visible={profileOpen} title={me.name} onClose={() => setProfileOpen(false)}>
        <Text style={ui.detail}>{me.email}</Text>
        <Text style={ui.detail}>Vai trò: {me.roles.map((r) => r.name).join(", ") || "Chưa có"}</Text>
        {session.organizations.length > 1 && (
          <>
            <Text style={ui.label}>Chuyển tổ chức</Text>
            {session.organizations.map((o) => (
              <Pressable key={o.id} disabled={o.id === session.organizationId} onPress={() => switchOrg(o.id)} style={[ui.row, { borderTopWidth: 1 }]}>
                <Text style={[ui.rowTitle, o.id === session.organizationId && { color: colors.green }]}>{o.name}</Text>
              </Pressable>
            ))}
          </>
        )}
        <Text style={[ui.rowSub, { marginTop: 12 }]}>Quản trị thành viên, vai trò và ủy quyền: dùng bản web.</Text>
        <View style={ui.actions}><Button title="Đăng xuất" kind="danger" onPress={onSignOut} /></View>
      </Sheet>
    </DeskProvider>
  );
}
