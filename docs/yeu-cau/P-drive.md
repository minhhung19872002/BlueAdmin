# Yêu cầu của BlueAdmin gửi BlueDrive / BlueSite (`P-DRIVE-…`)

Ngày: 2026-12-06 · Theo **hợp đồng quản trị sản phẩm 1.0** của BlueAdmin (`docs/05-hop-dong-quan-tri.md`, đọc cả tài liệu) · Người gửi:
BlueAdmin (Phase 0). Trạng thái mỗi dòng: `Chờ` / `Đã cài (bản x.y)` / `Từ chối` (lý do). Khi cài xong, báo `baseUrl` dev để BlueAdmin
chạy phép thử hợp đồng (`tests/BlueAdmin.ContractTests`).

| Mã | Cần | Mục hợp đồng | Nội dung tối thiểu | Trạng thái |
|---|---|---|---|---|
| P-DRIVE-01 | Nhận thẻ thay mặt quản trị viên với phạm vi `drive.admin` (yêu cầu BlueID B-04 thêm phạm vi này vào tài nguyên của bạn) và thẻ ứng dụng `blueadmin` có vai trò `AdminCenter.Read` (B-06); kiểm vai trò `Drive.Admin` / `Site.Admin` (và quản trị viên toàn cục khi BlueID phát claim B-05); trả `BlueAdmin-Contract: 1.0` ở mọi trả lời | 2, 3.1 | | Xong (BlueDrive fba7058, docs/00 mục 60); BlueAdmin kiểm thật 2026-12-07 (`BlueDrives_admin_contract_answers_for_real`) |
| P-DRIVE-02 | `GET /blueadmin/v1/summary` | 4 | Chỉ số: dung lượng đã dùng/hạn mức (theo `skuLimits`), số site; việc cần làm: tenant gần hết dung lượng, site không có chủ, chia sẻ "bất kỳ ai" đang bật | Xong (BlueDrive fba7058, docs/00 mục 60); BlueAdmin kiểm thật 2026-12-07 (`BlueDrives_admin_contract_answers_for_real`) |
| P-DRIVE-03 | `GET /blueadmin/v1/health` | 13 | Tệp (API), lưu trữ, soạn thảo trực tuyến, BlueSite, đồng bộ máy tính | Xong (BlueDrive fba7058, docs/00 mục 60); BlueAdmin kiểm thật 2026-12-07 (`BlueDrives_admin_contract_answers_for_real`) |
| P-DRIVE-04 | `GET|PATCH /blueadmin/v1/users/{sub}/card` + `/provisioning` | 5 | Hạn mức ổ đĩa, đã dùng, liên kết tới ổ của người đó (truy cập quản trị), site đang sở hữu (`list`) | Xong (BlueDrive fba7058, docs/00 mục 60); BlueAdmin kiểm thật 2026-12-07 (`BlueDrives_admin_contract_answers_for_real`) |
| P-DRIVE-05 | `GET|POST /blueadmin/v1/users/{sub}/offboarding` | 6 | Bước: `transferFiles` (`user`, mặc định quản lý; chạy dài → thao tác mục 8), `grantDriveAccess` (cho quản lý vào ổ, giữ N ngày), `transferSiteOwnership` | Xong (BlueDrive df979b7, docs/00 mục 60): `transferFiles` (202 + thao tác), `grantDriveAccess` (1–365 ngày), `transferSiteOwnership`, `revokeSharingLinks`; `transferFiles` xung đột `grantDriveAccess`; BlueAdmin kiểm thật 2026-12-07 (`BlueDrives_admin_contract_answers_for_real`) |
| P-DRIVE-06 | `GET /blueadmin/v1/domains/{domain}/records` | 7 | Bản ghi cho tên miền riêng của site (nếu có), không thì `items: []` | Xong (BlueDrive 83aed69, docs/00 mục 60); chưa kiểm thật từ BlueAdmin |
| P-DRIVE-07 | `GET /blueadmin/v1/reports…` | 10 | `activeUsers`, `storagePerUser`, `storagePerSite` (`PER_SITE`), `fileActivity` (xem/sửa/chia sẻ theo ngày) | Xong (BlueDrive 83aed69, docs/00 mục 60); chưa kiểm thật từ BlueAdmin |
| P-DRIVE-08 | `GET|PATCH /blueadmin/v1/settings` | 9 | Chia sẻ ra ngoài (`tags: security`), loại liên kết mặc định, hạn mức mỗi người, ai tạo được site; thương hiệu (`tags: branding`) | Một phần (BlueDrive 83aed69, docs/00 mục 60): chia sẻ ra ngoài, hạn liên kết "bất kỳ ai", cho sửa qua liên kết, khách, hạn mức mỗi người, ai tạo site, tên và logo tổ chức; **không có** loại liên kết mặc định và màu nhấn (BlueDrive không có cài đặt này) |
| P-DRIVE-09 | `GET /blueadmin/v1/audit` | 11 | Chia sẻ ra ngoài, đổi quyền site, xoá hàng loạt | Xong (BlueDrive 83aed69, docs/00 mục 60); chưa kiểm thật từ BlueAdmin |
| P-DRIVE-10 | `GET /blueadmin/v1/links` | 12 | `admin_center` (BlueDrive), `site_admin` (BlueSite), `user_settings` | Xong (BlueDrive fba7058, docs/00 mục 60); chưa kiểm thật từ BlueAdmin |
| P-DRIVE-11 | `GET /blueadmin/v1/operations/{id}` | 8 | Chuyển quyền sở hữu tệp | Xong (BlueDrive df979b7, docs/00 mục 60); chưa kiểm thật từ BlueAdmin |
