import type { Metadata } from "next";
import { Be_Vietnam_Pro } from "next/font/google";
import "./globals.css";

// Font hỗ trợ tiếng Việt đầy đủ dấu, nét tròn dễ đọc. Next.js tự tải và lưu kèm ứng dụng.
const sans = Be_Vietnam_Pro({
  subsets: ["vietnamese", "latin"],
  weight: ["400", "500", "600", "700", "800"],
  variable: "--font-sans",
  display: "swap",
});

export const metadata: Metadata = {
  title: "Executive Desk – Điều hành",
  description: "Không gian điều hành cho ban giám đốc, trợ lý, thư ký và các phòng ban.",
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html lang="vi" className={`h-full antialiased ${sans.variable}`}>
      <body className="min-h-full" suppressHydrationWarning>{children}</body>
    </html>
  );
}
