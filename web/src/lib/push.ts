"use client";

/**
 * Thông báo đẩy trên trình duyệt qua Firebase Cloud Messaging.
 * Firebase SDK được tải từ CDN chính thức của Google (gstatic) khi người dùng bật thông báo,
 * nên không cần cài thêm gói npm. Cấu hình Firebase lấy từ API (/api/push/config).
 */

type PushConfig = {
  enabled: boolean;
  apiKey: string | null;
  appId: string | null;
  messagingSenderId: string | null;
  projectId: string | null;
  vapidKey: string | null;
};

type PushClient = {
  get: <T>(path: string) => Promise<T>;
  post: <T>(path: string, body?: unknown) => Promise<T>;
};

type CompatMessaging = {
  getToken(options: { vapidKey: string; serviceWorkerRegistration: ServiceWorkerRegistration }): Promise<string>;
  deleteToken(): Promise<boolean>;
};
type CompatApp = { messaging(): CompatMessaging };
type CompatFirebase = {
  apps: { name: string }[];
  app(name: string): CompatApp;
  initializeApp(options: Record<string, string>, name: string): CompatApp;
};

declare global {
  interface Window {
    firebase?: CompatFirebase;
  }
}

const SDK_VERSION = "12.18.0";
const APP_NAME = "executive-desk-push";
const TOKEN_KEY = "executive-desk-push-token";
const WORKER_URL = "/push-sw.js";
const scripts = new Map<string, Promise<void>>();

export type PushState = "unsupported" | "blocked" | "on" | "off";

export function pushSupported() {
  return typeof window !== "undefined" && "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;
}

function storedToken() {
  try {
    return window.localStorage.getItem(TOKEN_KEY);
  } catch {
    return null;
  }
}

export function currentPushState(): PushState {
  if (!pushSupported()) return "unsupported";
  if (Notification.permission === "denied") return "blocked";
  return Notification.permission === "granted" && storedToken() ? "on" : "off";
}

function loadScript(src: string) {
  let pending = scripts.get(src);
  if (!pending) {
    pending = new Promise<void>((resolve, reject) => {
      const script = document.createElement("script");
      script.src = src;
      script.async = false;
      script.onload = () => resolve();
      script.onerror = () => {
        scripts.delete(src);
        script.remove();
        reject(new Error("Không tải được Firebase SDK. Kiểm tra kết nối mạng hoặc trình chặn quảng cáo."));
      };
      document.head.appendChild(script);
    });
    scripts.set(src, pending);
  }
  return pending;
}

async function getMessaging(config: PushConfig) {
  await loadScript(`https://www.gstatic.com/firebasejs/${SDK_VERSION}/firebase-app-compat.js`);
  await loadScript(`https://www.gstatic.com/firebasejs/${SDK_VERSION}/firebase-messaging-compat.js`);
  const firebase = window.firebase;
  if (!firebase) throw new Error("Không khởi tạo được Firebase.");
  const app = firebase.apps.some((item) => item.name === APP_NAME)
    ? firebase.app(APP_NAME)
    : firebase.initializeApp({
      apiKey: config.apiKey ?? "",
      appId: config.appId ?? "",
      messagingSenderId: config.messagingSenderId ?? "",
      projectId: config.projectId ?? "",
    }, APP_NAME);
  return app.messaging();
}

async function loadConfig(client: PushClient) {
  const config = await client.get<PushConfig>("/api/push/config");
  if (!config.enabled || !config.vapidKey) throw new Error("Máy chủ chưa cấu hình Firebase cho thông báo đẩy.");
  return config;
}

/** Xin quyền, lấy mã thiết bị và gửi về API. Trả về trạng thái mới. */
export async function enablePush(client: PushClient, categories: string[]): Promise<PushState> {
  if (!pushSupported()) throw new Error("Trình duyệt này không hỗ trợ thông báo đẩy.");
  const config = await loadConfig(client);
  const permission = await Notification.requestPermission();
  if (permission !== "granted") {
    throw new Error("Bạn chưa cho phép thông báo. Hãy bật quyền thông báo cho trang này trong cài đặt trình duyệt.");
  }
  await navigator.serviceWorker.register(WORKER_URL);
  const registration = await navigator.serviceWorker.ready;
  const messaging = await getMessaging(config);
  const token = await messaging.getToken({ vapidKey: config.vapidKey!, serviceWorkerRegistration: registration });
  if (!token) throw new Error("Không lấy được mã thiết bị từ Firebase.");
  await client.post("/api/me/push-tokens", { token, categories });
  window.localStorage.setItem(TOKEN_KEY, token);
  return "on";
}

/** Cập nhật loại thông báo muốn nhận (theo Cài đặt thông báo) cho thiết bị hiện tại. */
export async function syncPushCategories(client: PushClient, categories: string[]) {
  const token = storedToken();
  if (!token || !pushSupported() || Notification.permission !== "granted") return;
  await client.post("/api/me/push-tokens", { token, categories });
}

/** Tắt thông báo đẩy trên thiết bị này (cũng gọi khi đăng xuất). */
export async function disablePush(client: PushClient): Promise<PushState> {
  const token = storedToken();
  try {
    window.localStorage.removeItem(TOKEN_KEY);
  } catch {
    // ignore
  }
  if (token) {
    await client.post("/api/me/push-tokens/remove", { token }).catch(() => undefined);
    try {
      const config = await loadConfig(client);
      await (await getMessaging(config)).deleteToken();
    } catch {
      // Mã đã bị xóa ở máy chủ; bỏ qua lỗi phía Firebase.
    }
  }
  return currentPushState();
}
