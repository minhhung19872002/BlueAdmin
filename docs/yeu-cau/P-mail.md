# Yêu cầu của BlueAdmin gửi BlueMail (`P-MAIL-…`)

Ngày: 2026-12-06 · Theo **hợp đồng quản trị sản phẩm 1.0** của BlueAdmin (`docs/05-hop-dong-quan-tri.md`, đọc cả tài liệu) · Người gửi:
BlueAdmin (Phase 0). Trạng thái mỗi dòng: `Chờ` / `Đã cài (bản x.y)` / `Từ chối` (lý do). Khi cài xong, báo `baseUrl` dev để BlueAdmin
chạy phép thử hợp đồng (`tests/BlueAdmin.ContractTests`).

| Mã | Cần | Mục hợp đồng | Nội dung tối thiểu | Trạng thái |
|---|---|---|---|---|
| P-MAIL-01 | Nhận thẻ thay mặt quản trị viên với phạm vi `mail.admin` (yêu cầu BlueID B-04 thêm phạm vi này vào tài nguyên của bạn) và thẻ ứng dụng `blueadmin` có vai trò `AdminCenter.Read` (B-06); kiểm vai trò `Mail.Admin` (và quản trị viên toàn cục khi BlueID phát claim B-05); trả `BlueAdmin-Contract: 1.0` ở mọi trả lời | 2, 3.1 | | Chờ |
| P-MAIL-02 | `GET /blueadmin/v1/summary` | 4 | Chỉ số: số hộp thư (người / dùng chung / phòng), dung lượng đã dùng; việc cần làm: tên miền mang thư thiếu MX/SPF/DKIM/DMARC, hộp thư gần đầy (> 90 %), hàng đợi thư ra bị kẹt, chuyển tiếp ra ngoài đang bật | Chờ |
| P-MAIL-03 | `GET /blueadmin/v1/health` | 13 | Thành phần: nhận thư (MX), gửi thư (submission/outbound), IMAP, web, lịch/danh bạ (CalDAV/CardDAV) | Chờ |
| P-MAIL-04 | `GET|PATCH /blueadmin/v1/users/{sub}/card` + `/provisioning` | 5 | Người: hạn mức và đã dùng, bí danh (chỉ đọc — bí danh ở BlueID), chuyển tiếp (địa chỉ, giữ bản sao), trả lời tự động, IMAP/SMTP bật/tắt, giữ pháp lý (chỉ đọc). Tài khoản tài nguyên (hộp thư dùng chung/phòng): **quyền truy cập** (đọc toàn quyền, gửi với tư cách, gửi thay, đặt phòng) sửa được — BlueAdmin dùng cho trang Tài nguyên (đặc tả 6.3) | Chờ |
| P-MAIL-05 | `GET|POST /blueadmin/v1/users/{sub}/offboarding` | 6 | Bước: `convertToShared` (+ `grantAccessTo`), `forwardTo` (mặc định: quản lý của người đó), `autoReply` (nội dung), `removeFromSharedAccess` | Một phần (BlueMail f9fe14b, 2026-12-07): `signOutEverywhere`, `removeFromSharedAccess`, `forwardTo` (`address` kiểu `user`, `keepCopy`; `value` gợi ý quản lý ở BlueID nếu người đó có hộp thư đang hoạt động — BlueMail 443bd4c), `autoReply` (`message`), `exportMailbox`. `convertToShared`: BlueID 1.24 (7c47ab3) đã có `convert-to-shared-mailbox`, BlueAdmin chạy nó thành bước BlueID sau các bước BlueMail (chủ hộp thư = `managerId`); quyền đọc hộp thư sau khi đổi vẫn là việc của BlueMail. BlueAdmin chạy bước sản phẩm **trước** khi gỡ giấy phép và chặn đăng nhập (phép thử `Offboarding_…` khoá thứ tự) |
| P-MAIL-06 | `GET /blueadmin/v1/domains/{domain}/records?check=` | 7 | MX, SPF (`match: SPF_INCLUDE`), DKIM (CNAME/TXT), DMARC, autodiscover/autoconfig (SRV/CNAME), MTA-STS nếu có. Chỉ khi tên miền có `supportedServices` chứa `email` | Chờ |
| P-MAIL-07 | `GET /blueadmin/v1/reports`, `/reports/{name}` | 10 | `activeUsers`, `mailActivity` (gửi/nhận/đọc theo ngày), `mailboxUsage` (theo người: dung lượng, số thư, lần hoạt động cuối); CSV | Chờ |
| P-MAIL-08 | `GET|PATCH /blueadmin/v1/settings` | 9 | Chuyển tiếp ra ngoài cho phép (`tags: security`), hạn mức mặc định, kích thước thư tối đa, IMAP/SMTP mặc định cho người mới, thương hiệu web thư (`tags: branding`) | Chờ |
| P-MAIL-09 | `GET /blueadmin/v1/audit` | 11 | Thao tác quản trị và thao tác nhạy cảm của người dùng (đổi quyền hộp thư, quy tắc chuyển tiếp, xuất hộp thư) | Chờ |
| P-MAIL-10 | `GET /blueadmin/v1/links` | 12 | `admin_center`, `user_settings`, **`import`** (công cụ nhập thư cũ — dùng ở "Hướng dẫn cài đặt") | Chờ |
| P-MAIL-11 | `GET /blueadmin/v1/operations/{id}` | 8 | Khi bước nghỉ việc chạy lâu | Chờ |
