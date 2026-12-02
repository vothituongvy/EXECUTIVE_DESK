"use client";

import { Children, cloneElement, isValidElement, ReactNode, useState } from "react";
import { useLanguage } from "@/lib/i18n";
import type { Section } from "./home";
import { Icon, IconName } from "./icons";
import type { NavItem } from "./shell";
import { PageHeader } from "./ui";

type Guide = { id: Section | "start" | "search"; icon: IconName; title: string; summary: string; steps: ReactNode[]; tips?: string[]; requires?: Section };

/** Toàn bộ hướng dẫn sử dụng, gom về một trang. Phần quản trị chỉ hiện với người có quyền. */
const guides: Guide[] = [
  {
    id: "start", icon: "sparkles", title: "Bắt đầu nhanh",
    summary: "Những việc nên làm trong 5 phút đầu tiên.",
    steps: [
      <>Mở <b>Tổng quan</b> để xem việc quá hạn, lịch họp và đề xuất đang chờ bạn.</>,
      <>Bấm <b>Tạo mới</b> trên thanh trên cùng để giao việc, đặt lịch họp hoặc gửi đề xuất.</>,
      <>Bấm vào <b>chuông</b> để xem thông báo. Thông báo đến ngay khi có người giao việc, mời họp hoặc gửi đề xuất cho bạn.</>,
      <>Bấm vào <b>ảnh đại diện</b> để xem vai trò của bạn, chuyển tổ chức hoặc đăng xuất.</>,
    ],
    tips: ["Bạn chỉ thấy những mục phù hợp với vai trò của mình. Nếu thiếu chức năng cần dùng, hãy liên hệ quản trị viên tổ chức."],
  },
  {
    id: "home", icon: "grid", title: "Tổng quan",
    summary: "Tổng hợp mọi thứ cần xử lý trong ngày trên một màn hình.",
    steps: [
      <><b>Hàng chỉ số</b>: việc đang mở, họp hôm nay, đề xuất chờ duyệt, việc đã giao. Bấm vào để mở trang tương ứng.</>,
      <><b>Ưu tiên hôm nay</b>: 3 việc gấp nhất. Bấm vòng tròn để đánh dấu hoàn thành.</>,
      <>Các thẻ bên dưới hiển thị lịch hôm nay, việc đã giao và hoạt động gần đây.</>,
    ],
    tips: ["Trợ lý / thư ký: lịch họp và việc đã giao của lãnh đạo bạn hỗ trợ được gộp vào trang này."],
  },
  {
    id: "assistant", icon: "bot", title: "Trợ lý", requires: "assistant",
    summary: "Hỏi nhanh về việc, lịch họp và đề xuất bạn được phép xem.",
    steps: [
      <>Mở trang <b>Trợ lý</b> riêng từ thanh điều hướng.</>,
      <>Chọn một câu hỏi gợi ý hoặc nhập nội dung cần hỏi. Câu trả lời được tạo từ dữ liệu công việc hiện có.</>,
    ],
  },
  {
    id: "tasks", icon: "tasks", title: "Công việc", requires: "tasks",
    summary: "Nhận việc, cập nhật tiến độ và theo dõi việc đã giao.",
    steps: [
      <>Tab <b>Việc của tôi</b>: việc được giao hoặc bạn tự tạo. Bấm vòng tròn để đánh dấu hoàn thành.</>,
      <>Bấm vào tên việc để đổi trạng thái <b>Cần làm → Đang làm → Hoàn thành</b>. Gặp khó khăn hãy chọn <b>Vướng mắc</b> để người giao việc biết.</>,
      <>Tab <b>Tôi đã giao</b>: theo dõi việc đã giao cho người khác; việc trễ hạn được đánh dấu đỏ.</>,
      <><b>Việc mới</b>: nhập tên (nên bắt đầu bằng động từ), chọn người thực hiện, hạn và mức ưu tiên. Người nhận được báo ngay.</>,
    ],
    tips: [
      "Bạn chỉ giao được việc cho người trong phạm vi quyền của mình (bản thân, phòng ban hoặc toàn tổ chức).",
      "Người thực hiện đổi được trạng thái; chỉ người giao việc hoặc quản lý mới sửa được nội dung và hạn.",
    ],
  },
  {
    id: "projects", icon: "grid", title: "Dự án", requires: "projects",
    summary: "Nhóm công việc theo dự án và theo dõi tiến độ trên Kanban.",
    steps: [
      "Bấm Tạo dự án, nhập tên, mô tả, phòng ban và hạn nếu cần.",
      "Mở dự án để xem các việc theo cột trạng thái. Kéo thẻ sang cột khác hoặc dùng danh sách trạng thái trên thẻ để cập nhật.",
      "Bấm Thêm công việc để tạo việc ngay trong dự án. Mở một việc để thêm checklist và hạn hoàn thành.",
      "Dự án hoàn tất có thể được lưu trữ; dùng bộ lọc Đã lưu trữ để xem hoặc khôi phục.",
    ],
  },
  {
    id: "documents", icon: "book", title: "Trung tâm tài liệu", requires: "documents",
    summary: "Lưu, tìm và tải tài liệu liên quan đến công việc hoặc cuộc họp.",
    steps: [
      "Chọn tệp PDF, Word, Excel, PowerPoint, TXT, PNG hoặc JPG; dung lượng tối đa 8 MB mỗi tệp.",
      "Đặt tên hiển thị và có thể gắn tài liệu với một công việc hoặc cuộc họp.",
      "Tìm theo tên tài liệu/tên tệp, rồi bấm Tải xuống để lấy tệp gốc.",
    ],
    tips: ["Tài liệu chỉ hiện với thành viên có quyền xem trong phạm vi liên quan."],
  },
  {
    id: "reports", icon: "activity", title: "Báo cáo", requires: "reports",
    summary: "Xem tiến độ công việc, việc quá hạn và khối lượng theo người thực hiện.",
    steps: [
      "Chọn khoảng ngày và phòng ban để lọc báo cáo. Khoảng thời gian tối đa là 366 ngày.",
      "Báo cáo tổng hợp trạng thái công việc, tiến độ dự án và số việc theo người thực hiện.",
      "Bấm Xuất CSV (Excel) để mở bảng tính trong Excel; bấm Lưu PDF rồi chọn lưu PDF trong cửa sổ in của trình duyệt.",
    ],
    tips: ["Báo cáo tính các việc được tạo trong khoảng thời gian đã chọn và chỉ hiển thị dữ liệu bạn có quyền xem."],
  },
  {
    id: "meetings", icon: "calendar", title: "Lịch họp", requires: "meetings",
    summary: "Xem lịch theo tuần, phản hồi lời mời, đặt lịch và ghi biên bản.",
    steps: [
      <>Dùng nút <b>‹ Tuần này ›</b> để chuyển tuần. Cuộc họp được nhóm theo ngày.</>,
      <>Nhãn <b>Cần phản hồi</b>: bấm vào cuộc họp và chọn <b>Tham dự</b> hoặc <b>Không tham dự</b>.</>,
      <><b>Đặt lịch họp</b>: chọn thời gian, địa điểm, người tham dự. Hệ thống cảnh báo nếu có người trùng lịch.</>,
      <>Người tổ chức (hoặc thư ký, trợ lý phụ trách) ghi <b>biên bản</b> ngay trong cuộc họp và có thể hủy họp; mọi người được báo tự động.</>,
    ],
    tips: ["Trợ lý / thư ký có thể đặt lịch với người chủ trì là lãnh đạo mình hỗ trợ."],
  },
  {
    id: "approvals", icon: "approval", title: "Phê duyệt", requires: "approvals",
    summary: "Gửi đề xuất và xử lý các đề xuất đang chờ bạn.",
    steps: [
      <><b>Gửi đề xuất</b>: ghi tiêu đề, nội dung, số tiền (nếu có) và chọn người duyệt – thường là trưởng phòng hoặc lãnh đạo phụ trách.</>,
      <>Người duyệt chọn <b>Duyệt</b>, <b>Từ chối</b> hoặc <b>Yêu cầu bổ sung</b>. Hai lựa chọn sau bắt buộc ghi lý do.</>,
      <>Khi được yêu cầu bổ sung: mở đề xuất ở tab <b>Đề xuất của tôi</b>, sửa nội dung rồi bấm <b>Gửi lại</b>. Có thể <b>Rút lại</b> khi chưa được duyệt.</>,
      <>Mọi bước đều được ghi vào <b>lịch sử</b> của đề xuất.</>,
    ],
    tips: ["Khi lãnh đạo vắng mặt, người được ủy quyền thấy đề xuất trong tab “Chờ tôi duyệt”; quyết định được ghi rõ là duyệt thay.", "Không ai được tự duyệt đề xuất của chính mình."],
  },
  {
    id: "delegations", icon: "delegation", title: "Ủy quyền", requires: "delegations",
    summary: "Trao quyền tạm thời cho đồng nghiệp khi bạn vắng mặt.",
    steps: [
      <>Bấm <b>Ủy quyền mới</b>, chọn người nhận và ghi lý do (ví dụ: công tác nước ngoài).</>,
      <>Chọn thời gian bắt đầu – kết thúc (tối đa 30 ngày).</>,
      <>Tích chọn những quyền muốn trao, ví dụ quyền duyệt đề xuất. Danh sách chỉ gồm quyền nghiệp vụ bạn đang có.</>,
      <>Người nhận được thông báo ngay. Khi về sớm, bấm <b>Thu hồi</b>.</>,
    ],
    tips: ["Nếu quyền của người cấp bị thu hồi, ủy quyền cũng mất hiệu lực ngay.", "Không thể ủy quyền các quyền quản trị (thành viên, vai trò)."],
  },
  {
    id: "search", icon: "search", title: "Tìm kiếm và thông báo",
    summary: "Tìm nhanh mọi thứ từ thanh trên cùng.",
    steps: [
      <>Gõ ít nhất 2 ký tự vào ô <b>tìm kiếm</b> để tìm công việc, cuộc họp, đề xuất, đồng nghiệp hoặc tên trang.</>,
      <>Bấm vào kết quả để mở chi tiết ngay, không cần chuyển trang.</>,
      <>Chấm đỏ trên <b>chuông</b> cho biết số thông báo mới; bấm vào thông báo để đến trang liên quan.</>,
    ],
  },
  {
    id: "members", icon: "users", title: "Thành viên (quản trị)", requires: "members",
    summary: "Mời người mới, cập nhật phòng ban, chức danh, vai trò.",
    steps: [
      <><b>Mời thành viên</b>: nhập email, phòng ban, chức danh, chọn vai trò → sao chép đường dẫn mời và gửi cho người đó. Đường dẫn hiệu lực 7 ngày.</>,
      <>Bấm <b>Sửa</b> trên một dòng để đổi phòng ban, chức danh, vai trò hoặc khóa tạm thời tài khoản.</>,
      <>Trợ lý / thư ký: tích chọn lãnh đạo ở mục <b>Hỗ trợ lãnh đạo</b> để họ thấy lịch và việc của lãnh đạo đó.</>,
    ],
    tips: ["Chức danh chỉ để hiển thị. Quyền truy cập đến từ vai trò.", "Vai trò bị làm mờ là vai trò có quyền vượt quá quyền của bạn."],
  },
  {
    id: "roles", icon: "shield", title: "Vai trò & quyền (quản trị)", requires: "roles",
    summary: "Hiểu và tùy chỉnh quyền của từng vai trò.",
    steps: [
      <><b>Quản trị tổ chức</b>: cấu hình thành viên, vai trò, nhật ký – không tự động xem nội dung công việc, phê duyệt.</>,
      <><b>Phòng ban</b> và <b>Nghiệp vụ</b>: quyền làm việc hằng ngày như giao việc, họp, duyệt.</>,
      <>Mỗi quyền có phạm vi: <i>Của tôi</i> → <i>Liên quan</i> → <i>Phòng ban</i> → <i>Toàn tổ chức</i>.</>,
      <>Bấm <b>Sửa quyền</b> để mở bảng quyền; mỗi ô chọn một phạm vi hoặc “—” để tắt.</>,
    ],
    tips: ["Một người có nhiều vai trò thì quyền được cộng lại theo phạm vi rộng nhất.", "Vai trò mặc định không xóa được; vai trò Chủ sở hữu không sửa được."],
  },
  {
    id: "audit", icon: "audit", title: "Nhật ký hoạt động (quản trị)", requires: "audit",
    summary: "Ai đã làm gì, với ai, lúc nào.",
    steps: [
      <>Dùng bộ lọc để xem riêng từng loại: vai trò, ủy quyền, lời mời, phê duyệt…</>,
      <>Mỗi dòng ghi người thực hiện → đối tượng và chi tiết thay đổi. Nhật ký chỉ đọc, không thể sửa hoặc xóa.</>,
    ],
  },
];

export function GuidePage({ pages, navigate }: { pages: NavItem[]; navigate: (section: Section) => void }) {
  const { t } = useLanguage();
  const allowed = new Set(pages.map((p) => p.id));
  const list = guides.filter((g) => !g.requires || allowed.has(g.requires));
  const [active, setActive] = useState(list[0].id);

  const jump = (id: Guide["id"]) => {
    setActive(id);
    document.getElementById(`guide-${id}`)?.scrollIntoView({ behavior: "smooth", block: "start" });
  };

  return (
    <>
      <PageHeader icon="book" tone="blue" title="Hướng dẫn sử dụng" description="Toàn bộ hướng dẫn ở một nơi. Chọn chủ đề bên trái để đến nhanh phần cần xem." />
      <div className="guide-layout">
        <nav className="guide-toc" aria-label={t("Chủ đề hướng dẫn")}>
          {list.map((g) => (
            <button key={g.id} className={active === g.id ? "active" : ""} onClick={() => jump(g.id)}>
              <Icon name={g.icon} size={16} />{t(g.title)}
            </button>
          ))}
        </nav>
        <div className="guide-content">
          {list.map((g) => (
            <section key={g.id} id={`guide-${g.id}`} className="guide-section">
              <div className="guide-section-head">
                <span className="guide-icon"><Icon name={g.icon} size={18} /></span>
                <div>
                  <h2>{t(g.title)}</h2>
                  <p>{t(g.summary)}</p>
                </div>
                {g.id !== "start" && g.id !== "search" && allowed.has(g.id as Section) && (
                  <button className="btn small" onClick={() => navigate(g.id as Section)}>{t("Mở trang")} <Icon name="arrowRight" size={14} /></button>
                )}
              </div>
              <ol className="guide-steps">{g.steps.map((step, i) => <li key={i}>{translateGuideNode(step, t)}</li>)}</ol>
              {g.tips && <ul className="guide-tips">{g.tips.map((tip, i) => <li key={i}><Icon name="info" size={14} />{t(tip)}</li>)}</ul>}
            </section>
          ))}
        </div>
      </div>
    </>
  );
}

function translateGuideNode(node: ReactNode, t: (text: string) => string): ReactNode {
  if (typeof node === "string") return t(node);
  if (Array.isArray(node)) return Children.map(node, (child) => translateGuideNode(child, t));
  if (isValidElement<{ children?: ReactNode }>(node)) {
    return cloneElement(node, {}, translateGuideNode(node.props.children, t));
  }
  return node;
}
