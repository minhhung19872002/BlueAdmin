# Yêu cầu của BlueAdmin gửi BlueOffice (`P-OFFICE-…`)

Ngày: 2026-12-07 · Theo **hợp đồng quản trị sản phẩm 1.0** của BlueAdmin (`docs/05-hop-dong-quan-tri.md`) · BlueOffice tự cài trước rồi
báo (nhánh `feat/blueid` của BlueOffice, commit 7ca4c2fe; tài liệu `docs/deploy/blueadmin.md` của BlueOffice). Trạng thái mỗi dòng:
`Chờ` / `Đã cài (bản x.y)` / `Xong` (BlueAdmin đã kiểm thật) / `Từ chối` (lý do).

Khai sản phẩm: khoá `OFFICE`, tài nguyên `https://api.office.blue.test` (BlueID 1.26, R-OFFICE-01), phạm vi `office.admin`, SKU
`office.standard`, `baseUrl` dev `http://localhost:5300` (từ container: `http://host.docker.internal:5300`), trang quản trị
`http://localhost:5310/` (BlueOffice không có trang quản trị riêng; BlueAdmin là nơi quản trị).

| Mã | Cần | Mục hợp đồng | Nội dung | Trạng thái |
|---|---|---|---|---|
| P-OFFICE-01 | Thẻ thay mặt quản trị viên phạm vi `office.admin`; thẻ ứng dụng `blueadmin` có `AdminCenter.Read` chỉ cho `health`, `summary`, `reports`; phiên hỗ trợ chỉ đọc; `BlueAdmin-Contract: 1.0`, khuôn lỗi mục 14 | 2, 3.1, 14 | Vai trò người gọi: `Office.Admin` hoặc `GLOBAL_ADMIN`. BlueAdmin cho vào thẻ và cài đặt OFFICE theo `GLOBAL_ADMIN` hoặc `OFFICE_ADMIN` (mã kiểu `MAIL_ADMIN`, BlueID hợp đồng 3.1 `adminRoles`); BlueOffice nhận cả vai trò ứng dụng `Office.Admin`, `GLOBAL_ADMIN` và `OFFICE_ADMIN` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-02 | `GET /blueadmin/v1/summary` | 4 | Chỉ số: người hoạt động 30 ngày, số tài liệu, dung lượng, tài liệu đang mở; việc cần làm `OFFICE_UNTRUSTED_ADDINS`, `OFFICE_DOCUMENTS_OF_LEAVERS`, `OFFICE_ANYONE_LINKS`, `OFFICE_SIGNATURES_WITHOUT_TIMESTAMP` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-03 | `GET /blueadmin/v1/health` | 13 | `api`, `database`, `storage`, `coordination` (khi có Redis), `coAuthoring` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-04 | `GET|PATCH /blueadmin/v1/users/{sub}/card` + `/provisioning` | 5 | Sửa được: `officeAccess` (false → đóng ngay tài liệu đang mở, mọi yêu cầu sau 403); chỉ đọc: `documents`, `storageUsed`, `sharingLinks`, `openSessions`, `lastActivity`, `addins`, `scheduledScripts`; người chưa vào BlueOffice → `PENDING` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-05 | `GET|POST /blueadmin/v1/users/{sub}/offboarding` | 6 | `transferDocuments` (`transferTo` bắt buộc; thư mục mới của người nhận, giữ chia sẻ), `revokeSessions`, `revokeSharingLinks` (xoá dữ liệu), `stopScheduledScripts`, `removeAddins`, `blockAccess`; `dryRun`, `requestId` 24 giờ; luôn 200 với `operation: null` | Xong (BlueOffice b225932e: người có ở BlueID mà chưa mở BlueOffice → 200 kèm các bước, bước không có việc `SKIPPED`; trước đó 404 — BlueAdmin báo 2026-12-07) |
| P-OFFICE-06 | `GET /blueadmin/v1/domains/{d}/records` | 7 | Luôn `items: []` (không cần DNS) | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-07 | `GET /blueadmin/v1/reports`, `/reports/{name}` | 10 | `activeUsers`, `documentActivity`, `coAuthoring` (DAILY), `storagePerUser` (PER_USER); D7/D30/D90/D180; CSV | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-08 | `GET|PATCH /blueadmin/v1/settings` | 9 | `addins`, `vbaMacros`, `blueScript`, `externalSharing`, `linkMaxDays` (`security`); `digitalSignatures`, `signatureTimestampUrl`; định dạng mặc định tài liệu/bảng tính/trình chiếu; không có thương hiệu | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-09 | `GET /blueadmin/v1/audit` | 11 | `document.open|edit|export|print|download|upload|share|restore|rename|delete`, `settings.update`, `user.update`, `user.offboard` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-10 | `GET /blueadmin/v1/links` | 12 | Chỉ `admin_center` | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-11 | `GET /blueadmin/v1/operations/{id}` | 8 | Ghi thao tác nghỉ việc, giữ để tra lại | Xong (BlueAdmin kiểm thật 2026-12-07, `BlueOffices_admin_contract_answers_for_real`) |
| P-OFFICE-12 | Báo cáo `adoption` cho Điểm áp dụng (admin center: Reports › Adoption Score — 2026-12-07) | 10.3 | `GET /blueadmin/v1/reports/adoption?period=D7|D30` kiểu `PER_USER`: cột `user` + `contentCollaboration` (sửa chung, bình luận tài liệu), `mobility` (app di động); giá trị = số ngày có hoạt động trong kỳ; khai trong `GET /blueadmin/v1/reports`. Chưa có thì BlueAdmin ghi "chưa cung cấp" | Chờ (mở 2026-12-07) |
