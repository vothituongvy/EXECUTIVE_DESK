/**
 * Executive Desk — gửi email qua Gmail bằng Google Apps Script.
 *
 * Cách dùng:
 * 1. Vào https://script.google.com bằng tài khoản Gmail muốn dùng để gửi → New project.
 * 2. Xóa nội dung mặc định, dán toàn bộ file này, đổi SECRET thành một chuỗi ngẫu nhiên dài.
 * 3. Deploy → New deployment → Select type: Web app
 *      Execute as: Me
 *      Who has access: Anyone
 *    → Deploy → Authorize access (cho phép gửi email) → copy "Web app URL" (kết thúc bằng /exec).
 * 4. Trên Render thêm:
 *      Email__AppsScriptUrl    = Web app URL vừa copy
 *      Email__AppsScriptSecret = đúng chuỗi SECRET bên dưới
 *      Email__FromName         = Executive Desk   (tùy chọn)
 *
 * Khi sửa script: Deploy → Manage deployments → Edit (biểu tượng bút) → Version: New version → Deploy
 * (giữ nguyên URL cũ).
 */
const SECRET = 'DOI_THANH_CHUOI_NGAU_NHIEN_DAI';

function doPost(e) {
  let data;
  try {
    data = JSON.parse(e.postData.contents);
  } catch (err) {
    return reply({ ok: false, error: 'bad_json' });
  }
  if (!data || data.secret !== SECRET) return reply({ ok: false, error: 'unauthorized' });
  if (!data.to || !data.subject) return reply({ ok: false, error: 'missing_fields' });

  MailApp.sendEmail({
    to: data.to,
    subject: String(data.subject).slice(0, 250),
    body: data.text || '',
    htmlBody: data.html || '',
    name: data.fromName || 'Executive Desk',
  });
  return reply({ ok: true, remaining: MailApp.getRemainingDailyQuota() });
}

function reply(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj)).setMimeType(ContentService.MimeType.JSON);
}

/** Chạy thử trong trình soạn Apps Script (Run → testSend) để cấp quyền và kiểm tra hộp thư. */
function testSend() {
  MailApp.sendEmail(Session.getActiveUser().getEmail(), 'Executive Desk: thử gửi email', 'Gửi email qua Apps Script hoạt động.');
}
