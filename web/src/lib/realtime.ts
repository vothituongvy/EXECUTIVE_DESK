// Client SignalR tối giản (giao thức JSON qua WebSocket, bỏ qua bước negotiate).
// Dùng chung cho web và mobile. Có thể thay bằng @microsoft/signalr khi cần transport dự phòng.

const RS = "\u001e";

export function connectHub(baseUrl: string, token: string, onEvent: (name: string, payload: unknown) => void): () => void {
  const url = `${baseUrl.replace(/^http/, "ws")}/hubs/organization?access_token=${encodeURIComponent(token)}`;
  let socket: WebSocket | null = null;
  let closed = false;
  let attempt = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;

  const open = () => {
    socket = new WebSocket(url);
    socket.onopen = () => {
      attempt = 0;
      socket?.send(JSON.stringify({ protocol: "json", version: 1 }) + RS);
    };
    socket.onmessage = (event) => {
      for (const frame of String(event.data).split(RS)) {
        if (!frame) continue;
        let message: { type?: number; target?: string; arguments?: unknown[] };
        try {
          message = JSON.parse(frame);
        } catch {
          continue;
        }
        if (message.type === 1 && message.target) onEvent(message.target, message.arguments?.[0]);
        else if (message.type === 6) socket?.send(JSON.stringify({ type: 6 }) + RS);
        else if (message.type === 7) socket?.close();
      }
    };
    socket.onclose = () => {
      if (closed) return;
      attempt += 1;
      timer = setTimeout(open, Math.min(30_000, 1_000 * 2 ** attempt));
    };
  };

  open();
  return () => {
    closed = true;
    if (timer) clearTimeout(timer);
    socket?.close();
  };
}
