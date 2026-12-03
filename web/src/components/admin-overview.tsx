"use client";

import { Overview, saveBlob } from "@/lib/api";
import { useLanguage } from "@/lib/i18n";
import { useDesk, useResource } from "./desk-context";
import type { Section } from "./home";
import { AsyncButton, Card, Empty, ErrorBox, Loading, PageHeader, StatCard } from "./ui";
import { Icon } from "./icons";

// ═════════════ TỔNG QUAN TỔ CHỨC ═════════════

export function OverviewPage({ navigate }: { navigate: (section: Section) => void }) {
  const { t, language } = useLanguage();
  const { client, me, run } = useDesk();
  const overview = useResource(() => client.get<Overview>("/overview"), []);
  if (overview.loading && !overview.data) return <Loading />;
  if (overview.error || !overview.data) return <ErrorBox message={overview.error ?? "Không tải được dữ liệu."} onRetry={overview.reload} />;
  const o = overview.data;
  const issues = [
    o.membersWithoutRole ? { text: `${o.membersWithoutRole} ${t("thành viên chưa có vai trò – họ chỉ có quyền cơ bản.")}`, go: "members" as const } : null,
    o.pendingInvites ? { text: `${o.pendingInvites} ${t("lời mời chưa được chấp nhận.")}`, go: "members" as const } : null,
    o.suspendedCount ? { text: `${o.suspendedCount} ${t("tài khoản đang bị khóa.")}`, go: "members" as const } : null,
  ].filter((x) => x !== null);

  return (
    <>
      <PageHeader
        icon="grid"
        tone="gray"
        title={`${t("Tổng quan")} ${o.scope === "department" ? `${t("phòng")} ${t(me.department)}` : t(me.organizationName)}`}
        description="Tình trạng thành viên, vai trò và quyền truy cập. Nội dung công việc, phê duyệt của người dùng không hiển thị ở khu vực quản trị."
        actions={me.isOwner && (
          <AsyncButton className="btn" onClick={() => run(async () => {
            const stamp = new Date().toISOString().slice(0, 10);
            saveBlob(await client.download("/export/backup"), `executive-desk-backup-${stamp}.json`);
            return true;
          }, "Đã tải bản sao lưu. Hãy cất tệp ở nơi an toàn.")}><Icon name="download" size={16} /> {t("Tải bản sao lưu (JSON)")}</AsyncButton>
        )}
      />
      <div className="stats">
        <StatCard icon="users" tone="blue" label="Thành viên hoạt động" value={o.memberCount} hint={`${o.guestCount} ${language === "en" ? o.guestCount === 1 ? "guest" : "guests" : "khách"}`} onClick={() => navigate("members")} />
        <StatCard icon="mail" tone="violet" label="Lời mời đang chờ" value={o.pendingInvites} hint="Hết hạn sau 7 ngày" onClick={() => navigate("members")} />
        <StatCard icon="shield" tone="green" label="Vai trò" value={o.roleCount} hint="Gồm vai trò mặc định" onClick={() => navigate("roles")} />
        <StatCard icon="delegation" tone="teal" label="Ủy quyền hiệu lực" value={o.activeDelegations} hint="Tự hết hạn" onClick={() => navigate("delegations")} />
      </div>
      <div className="home-grid">
        <Card icon="alert" tone="amber" title="Cần xử lý">
          {issues.length ? <ul className="issues">{issues.map((i) => <li key={i.text}><span>{i.text}</span><button className="link" onClick={() => navigate(i.go)}>{t("Xem")} →</button></li>)}</ul>
            : <Empty icon="check" title="Mọi thứ đều ổn" description="Không có thành viên thiếu vai trò hay lời mời tồn đọng." />}
        </Card>
        <Card icon="building" tone="blue" title="Thành viên theo phòng ban">
          <div className="bars">
            {o.departments.map((d) => (
              <div key={d.name} className="bar-row">
                <span>{t(d.name)}</span>
                <div><i style={{ width: `${(d.count / Math.max(...o.departments.map((x) => x.count))) * 100}%` }} /></div>
                <strong>{d.count}</strong>
              </div>
            ))}
          </div>
        </Card>
      </div>
    </>
  );
}
