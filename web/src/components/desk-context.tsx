"use client";

import { createContext, ReactNode, useCallback, useContext, useEffect, useState } from "react";
import { ApiError, Client, Me, Person } from "@/lib/api";
import { useLanguage } from "@/lib/i18n";
import { can, Scope, scopeOf } from "@/lib/permissions";

export type Toast = { id: number; tone: "success" | "error" | "info"; text: string };

type DeskValue = {
  client: Client;
  me: Me;
  people: Person[];
  /** Tăng mỗi khi có sự kiện realtime hoặc dữ liệu thay đổi – các danh sách tự tải lại. */
  tick: number;
  refresh: () => void;
  toast: (text: string, tone?: Toast["tone"]) => void;
  can: (key: string, atLeast?: Scope) => boolean;
  scope: (key: string) => Scope | "none";
  /** Chạy thao tác, hiển thị thông báo thành công/lỗi, tải lại dữ liệu. */
  run: <T>(action: () => Promise<T>, success?: string) => Promise<T | undefined>;
};

const DeskContext = createContext<DeskValue | null>(null);

export function DeskProvider({ value, children }: { value: Omit<DeskValue, "can" | "scope" | "run">; children: ReactNode }) {
  const { t } = useLanguage();
  const { me, toast, refresh } = value;
  const run = useCallback(async <T,>(action: () => Promise<T>, success?: string) => {
    try {
      const result = await action();
      if (success) toast(t(success), "success");
      refresh();
      return result;
    } catch (cause) {
      toast(t(cause instanceof Error ? cause.message : "Đã có lỗi xảy ra."), "error");
      return undefined;
    }
  }, [refresh, t, toast]);
  return (
    <DeskContext.Provider
      value={{
        ...value,
        run,
        can: (key, atLeast) => can(me.permissions, key, atLeast),
        scope: (key) => scopeOf(me.permissions, key),
      }}
    >
      {children}
    </DeskContext.Provider>
  );
}

export function useDesk() {
  const value = useContext(DeskContext);
  if (!value) throw new Error("useDesk must be used inside DeskProvider");
  return value;
}

/** Tải dữ liệu theo deps, tự tải lại khi `tick` thay đổi. */
export function useResource<T>(load: () => Promise<T>, deps: unknown[]) {
  const { tick } = useDesk();
  const [state, setState] = useState<{ data?: T; error?: string; loading: boolean }>({ loading: true });
  const [version, setVersion] = useState(0);
  useEffect(() => {
    let alive = true;
    load()
      .then((data) => alive && setState({ data, loading: false }))
      .catch((cause: unknown) =>
        alive && setState((previous) => ({ ...previous, loading: false, error: cause instanceof ApiError || cause instanceof Error ? cause.message : "Không tải được dữ liệu." })),
      );
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick, version]);
  return { ...state, reload: () => setVersion((v) => v + 1) };
}
