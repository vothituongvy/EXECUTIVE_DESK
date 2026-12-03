/* Service worker nhận thông báo đẩy Firebase Cloud Messaging (tin nhắn dạng "data"). */
self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", (event) => event.waitUntil(self.clients.claim()));

self.addEventListener("push", (event) => {
  let payload = {};
  try {
    payload = event.data ? event.data.json() : {};
  } catch {
    payload = { data: { body: event.data ? event.data.text() : "" } };
  }
  const data = payload.data || {};
  const notification = payload.notification || {};
  const title = data.title || notification.title || "Executive Desk";
  const options = {
    body: data.body || notification.body || "",
    icon: "/executive-desk-mark.png",
    badge: "/executive-desk-mark.png",
    tag: data.tag || undefined,
    data: { link: data.link || "/" },
  };

  event.waitUntil((async () => {
    // Đang mở và nhìn vào app thì app đã tự hiện thông báo realtime, không cần hiện thêm.
    const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    if (windows.some((client) => client.focused && client.visibilityState === "visible")) return;
    await self.registration.showNotification(title, options);
  })());
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const link = new URL((event.notification.data && event.notification.data.link) || "/", self.location.origin).href;
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    const existing = windows.find((client) => new URL(client.url).origin === self.location.origin);
    if (existing) {
      await existing.focus();
      return;
    }
    await self.clients.openWindow(link);
  })());
});
