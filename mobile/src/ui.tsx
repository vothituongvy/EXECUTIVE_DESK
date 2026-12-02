import { createContext, ReactNode, useContext, useEffect, useState } from "react";
import { ActivityIndicator, Modal, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { Client, Me, Person } from "./api";
import { can, Scope } from "./permissions";

export const colors = {
  ink: "#1D2735",
  ink2: "#435163",
  muted: "#6B7889",
  line: "#E6EAEF",
  canvas: "#F5F6F8",
  navy: "#111D2B",
  green: "#23825E",
  greenSoft: "#E7F4EE",
  red: "#B4473D",
  redSoft: "#FDEEEC",
  amber: "#9A6A1F",
  amberSoft: "#FDF3E3",
  blue: "#3E68A8",
  blueSoft: "#EAF1FB",
};

type DeskValue = {
  client: Client;
  me: Me;
  people: Person[];
  tick: number;
  refresh: () => void;
  notify: (text: string, tone?: "info" | "error" | "success") => void;
  can: (key: string, atLeast?: Scope) => boolean;
  run: <T>(action: () => Promise<T>, success?: string) => Promise<T | undefined>;
};

const DeskContext = createContext<DeskValue | null>(null);

export function DeskProvider({ value, children }: { value: Omit<DeskValue, "can" | "run">; children: ReactNode }) {
  const run = async <T,>(action: () => Promise<T>, success?: string) => {
    try {
      const result = await action();
      if (success) value.notify(success, "success");
      value.refresh();
      return result;
    } catch (cause) {
      value.notify(cause instanceof Error ? cause.message : "Đã có lỗi xảy ra.", "error");
      return undefined;
    }
  };
  return <DeskContext.Provider value={{ ...value, run, can: (k, s) => can(value.me.permissions, k, s) }}>{children}</DeskContext.Provider>;
}

export function useDesk() {
  const value = useContext(DeskContext);
  if (!value) throw new Error("useDesk must be used inside DeskProvider");
  return value;
}

export function useResource<T>(load: () => Promise<T>, deps: unknown[]) {
  const { tick } = useDesk();
  const [state, setState] = useState<{ data?: T; error?: string; loading: boolean }>({ loading: true });
  const [version, setVersion] = useState(0);
  useEffect(() => {
    let alive = true;
    load()
      .then((data) => alive && setState({ data, loading: false }))
      .catch((cause: unknown) => alive && setState((s) => ({ ...s, loading: false, error: cause instanceof Error ? cause.message : "Không tải được dữ liệu." })));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick, version]);
  return { ...state, reload: () => setVersion((v) => v + 1) };
}

export function Section({ title, action, children }: { title: string; action?: ReactNode; children: ReactNode }) {
  return (
    <View style={ui.card}>
      <View style={ui.cardHeading}>
        <Text style={ui.cardTitle}>{title}</Text>
        {action}
      </View>
      {children}
    </View>
  );
}

export function Empty({ text }: { text: string }) {
  return <Text style={ui.empty}>{text}</Text>;
}

export function Loading() {
  return <ActivityIndicator style={{ marginTop: 40 }} color={colors.green} />;
}

export function ErrorText({ text, onRetry }: { text: string; onRetry?: () => void }) {
  return (
    <Pressable onPress={onRetry} style={ui.error}>
      <Text style={{ color: colors.red }}>{text}{onRetry ? " · Chạm để thử lại" : ""}</Text>
    </Pressable>
  );
}

type Tone = "gray" | "green" | "red" | "amber" | "blue";
const toneColors: Record<Tone, [string, string]> = {
  gray: ["#EEF1F4", colors.ink2],
  green: [colors.greenSoft, colors.green],
  red: [colors.redSoft, colors.red],
  amber: [colors.amberSoft, colors.amber],
  blue: [colors.blueSoft, colors.blue],
};

export function Badge({ text, tone = "gray" }: { text: string; tone?: Tone }) {
  const [bg, fg] = toneColors[tone];
  return <Text style={[ui.badge, { backgroundColor: bg, color: fg }]}>{text}</Text>;
}

export function Button({ title, onPress, kind = "default", disabled }: { title: string; onPress: () => void; kind?: "default" | "primary" | "danger"; disabled?: boolean }) {
  return (
    <Pressable
      accessibilityRole="button"
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [ui.button, kind === "primary" && ui.buttonPrimary, kind === "danger" && ui.buttonDanger, (pressed || disabled) && { opacity: 0.6 }]}
    >
      <Text style={[ui.buttonText, kind === "primary" && { color: "#fff" }, kind === "danger" && { color: colors.red }]}>{title}</Text>
    </Pressable>
  );
}

export function Sheet({ visible, title, onClose, children }: { visible: boolean; title: string; onClose: () => void; children: ReactNode }) {
  return (
    <Modal visible={visible} animationType="slide" transparent onRequestClose={onClose}>
      <View style={ui.sheetBackdrop}>
        <View style={ui.sheet}>
          <View style={ui.sheetHeader}>
            <Text style={ui.sheetTitle} numberOfLines={2}>{title}</Text>
            <Pressable onPress={onClose} accessibilityLabel="Đóng"><Text style={{ fontSize: 26, color: colors.muted }}>×</Text></Pressable>
          </View>
          <ScrollView keyboardShouldPersistTaps="handled">{children}</ScrollView>
        </View>
      </View>
    </Modal>
  );
}

export const ui = StyleSheet.create({
  page: { padding: 16, paddingBottom: 32, gap: 14 },
  h1: { color: colors.ink, fontSize: 26, fontWeight: "700" },
  sub: { color: colors.muted, fontSize: 14, marginTop: 4, lineHeight: 20 },
  card: { backgroundColor: "#fff", borderRadius: 12, borderWidth: 1, borderColor: colors.line, padding: 14 },
  cardHeading: { flexDirection: "row", justifyContent: "space-between", alignItems: "center", marginBottom: 6 },
  cardTitle: { color: colors.ink, fontSize: 16, fontWeight: "700" },
  row: { flexDirection: "row", alignItems: "center", gap: 12, paddingVertical: 12, borderTopWidth: 1, borderTopColor: "#F0F2F5" },
  rowMain: { flex: 1, gap: 2 },
  rowTitle: { color: colors.ink, fontSize: 15, fontWeight: "600" },
  rowSub: { color: colors.muted, fontSize: 13 },
  empty: { color: colors.muted, textAlign: "center", paddingVertical: 18 },
  error: { backgroundColor: colors.redSoft, padding: 12, borderRadius: 8 },
  info: { backgroundColor: colors.blueSoft, color: "#2F5287", padding: 12, borderRadius: 8, fontSize: 14 },
  badge: { overflow: "hidden", borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, fontSize: 12, fontWeight: "600" },
  button: { minHeight: 44, paddingHorizontal: 16, borderRadius: 10, borderWidth: 1, borderColor: colors.line, backgroundColor: "#fff", alignItems: "center", justifyContent: "center" },
  buttonPrimary: { backgroundColor: colors.green, borderColor: colors.green },
  buttonDanger: { borderColor: "#F0CFCB" },
  buttonText: { color: colors.ink2, fontWeight: "700", fontSize: 15 },
  label: { color: colors.ink2, fontSize: 14, fontWeight: "600", marginTop: 12, marginBottom: 6 },
  input: { minHeight: 46, borderWidth: 1, borderColor: "#DBE1E7", borderRadius: 10, paddingHorizontal: 12, fontSize: 15, color: colors.ink, backgroundColor: "#fff" },
  chips: { flexDirection: "row", flexWrap: "wrap", gap: 8 },
  chip: { paddingHorizontal: 12, paddingVertical: 8, borderRadius: 999, borderWidth: 1, borderColor: colors.line, backgroundColor: "#fff" },
  chipActive: { borderColor: colors.green, backgroundColor: colors.greenSoft },
  chipText: { color: colors.ink2, fontWeight: "600" },
  sheetBackdrop: { flex: 1, justifyContent: "flex-end", backgroundColor: "#14213188" },
  sheet: { maxHeight: "88%", backgroundColor: "#fff", borderTopLeftRadius: 18, borderTopRightRadius: 18, padding: 18, paddingBottom: 34 },
  sheetHeader: { flexDirection: "row", justifyContent: "space-between", alignItems: "flex-start", gap: 12, marginBottom: 10 },
  sheetTitle: { flex: 1, color: colors.ink, fontSize: 20, fontWeight: "700" },
  detail: { color: colors.ink2, fontSize: 15, lineHeight: 22, marginBottom: 6 },
  actions: { flexDirection: "row", gap: 8, marginTop: 16, flexWrap: "wrap" },
});
