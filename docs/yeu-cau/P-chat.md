# Yêu cầu của BlueAdmin gửi BlueChat (`P-CHAT-…`)

Ngày: 2026-12-06 · Theo **hợp đồng quản trị sản phẩm 1.0** của BlueAdmin (`docs/05-hop-dong-quan-tri.md`, đọc cả tài liệu) · Người gửi:
BlueAdmin (Phase 0). Trạng thái mỗi dòng: `Chờ` / `Đã cài (bản x.y)` / `Từ chối` (lý do). Khi cài xong, báo `baseUrl` dev để BlueAdmin
chạy phép thử hợp đồng (`tests/BlueAdmin.ContractTests`).

| Mã | Cần | Mục hợp đồng | Nội dung tối thiểu | Trạng thái |
|---|---|---|---|---|
| P-CHAT-01 | Nhận thẻ thay mặt quản trị viên với phạm vi `chat.admin` (yêu cầu BlueID B-04 thêm phạm vi này vào tài nguyên của bạn) và thẻ ứng dụng `blueadmin` có vai trò `AdminCenter.Read` (B-06); kiểm vai trò `Chat.Admin` (và quản trị viên toàn cục khi BlueID phát claim B-05); trả `BlueAdmin-Contract: 1.0` ở mọi trả lời | 2, 3.1 | | Xong (BlueChat cf307ae); BlueAdmin kiểm thật 2026-12-07 (`BlueChats_admin_contract_answers_for_real`) |
| P-CHAT-02 | `GET /blueadmin/v1/summary` | 4 | Chỉ số: người hoạt động 7 ngày, số nhóm/kênh, cuộc họp hôm nay; việc cần làm: nhóm không có chủ sở hữu, máy chủ media quá tải | Xong (BlueChat cf307ae); BlueAdmin kiểm thật 2026-12-07 (`BlueChats_admin_contract_answers_for_real`) |
| P-CHAT-03 | `GET /blueadmin/v1/health` | 13 | Nhắn tin (gateway), cuộc gọi/họp (media, TURN), ghi hình | Xong (BlueChat cf307ae; health không có TURN); BlueAdmin kiểm thật 2026-12-07 (`BlueChats_admin_contract_answers_for_real`) |
| P-CHAT-04 | `GET|PATCH /blueadmin/v1/users/{sub}/card` + `/provisioning` | 5 | Chính sách nhắn tin, chính sách họp (ghi hình, chia sẻ màn hình), nhóm đang là chủ sở hữu (chỉ đọc, `list`) | Xong (BlueChat cf307ae; sub lạ trả `PENDING` thay vì 404); BlueAdmin kiểm thật 2026-12-07 (`BlueChats_admin_contract_answers_for_real`) |
| P-CHAT-05 | `GET|POST /blueadmin/v1/users/{sub}/offboarding` | 6 | Bước: `transferTeamOwnership` (`users`, mặc định quản lý), `removeFromTeams` | Xong (BlueChat cf307ae; `requestId` nhớ 24 giờ; luôn 200); BlueAdmin kiểm thật 2026-12-07 (`BlueChats_admin_contract_answers_for_real` — chạy thật `removeFromTeams` với người thử của BlueChat: SKIPPED (chưa ở nhóm nào), câu lý do của BlueChat hiện ở thao tác; với người ở một nhóm (Ana Wang, nhóm thử của BlueChat): SUCCEEDED "Đã đưa ra khỏi 1 nhóm.") |
| P-CHAT-06 | `GET /blueadmin/v1/domains/{domain}/records` | 7 | Bản ghi cần cho liên kết ngoài (nếu có), không thì `items: []` | Xong (BlueChat cf307ae; luôn `items: []`, không trả `domain_not_found`); chưa kiểm thật từ BlueAdmin |
| P-CHAT-07 | `GET /blueadmin/v1/reports…` | 10 | `activeUsers`, `chatActivity` (tin nhắn theo ngày), `meetingActivity` (số cuộc họp, phút họp theo ngày); theo người | Xong (BlueChat cf307ae); chưa kiểm thật từ BlueAdmin |
| P-CHAT-08 | `GET|PATCH /blueadmin/v1/settings` | 9 | Truy cập bên ngoài, khách (`tags: security`), ghi hình mặc định, thời gian giữ tin nhắn | Xong (BlueChat cf307ae; `externalAccess` (BLOCKED) và `messageRetentionDays` chỉ đọc); chưa kiểm thật từ BlueAdmin |
| P-CHAT-09 | `GET /blueadmin/v1/audit` | 11 | Tạo/xoá nhóm, đổi chủ sở hữu, đổi chính sách | Xong (BlueChat cf307ae); chưa kiểm thật từ BlueAdmin |
| P-CHAT-10 | `GET /blueadmin/v1/links` | 12 | `admin_center`, `user_settings` | Xong (BlueChat cf307ae; không có `user_settings` (BlueChat không có trang quản trị theo người)); chưa kiểm thật từ BlueAdmin |
| P-CHAT-11 | `GET /blueadmin/v1/operations/{id}` | 8 | | Xong (BlueChat cf307ae; luôn `404 operation_not_found` — mọi bước chạy xong trong yêu cầu (`operation: null`)); chưa kiểm thật từ BlueAdmin |
| P-CHAT-12 | Báo cáo `adoption` cho Điểm áp dụng (admin center: Reports › Adoption Score — 2026-12-07) | 10.3 | `GET /blueadmin/v1/reports/adoption?period=D7|D30` kiểu `PER_USER`: cột `user` + `communication` (gửi tin nhắn), `meetings` (tham gia/tổ chức họp), `teamwork` (đăng trong kênh nhóm), `mobility` (app di động); giá trị = số ngày có hoạt động trong kỳ; khai trong `GET /blueadmin/v1/reports`. Chưa có thì BlueAdmin ghi "chưa cung cấp" | Chờ (mở 2026-12-07) |
