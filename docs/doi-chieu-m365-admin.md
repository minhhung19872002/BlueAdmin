# Đối chiếu với Microsoft 365 admin center

Quy trình: đặc tả mục 3. Hành vi của M365 lấy từ **tài liệu chính thức** (chi tiết và URL: `docs/research/m365-admin-tai-lieu.md`,
đọc 2026-12-06). Xem trên admin center thật: **chưa** — xem mục "Xem trên admin center thật" cuối tài liệu.

Trạng thái: `Chưa làm` / `Đang làm` / `Xong` / `Khác có chủ ý` (lý do) / `Ngoài phạm vi` / `Chờ BlueID` (mã B) / `Chờ sản phẩm` (mã P).
Một dòng chỉ `Xong` khi có phép thử chấp nhận (cột Bằng chứng).

| Mã | Chức năng | Hành vi của M365 admin center | Nguồn | BlueAdmin | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|
| A-001 | Bố cục, điều hướng, chế độ rút gọn/đầy đủ | xem research A-001 | research A-001 | Xong (Phase 1) | Điều hướng tính ở máy chủ theo vai trò; ghim mục, thu gọn, chế độ đơn giản lưu theo người (`/api/me/prefs`); thêm giao diện tối | `Phase1Tests.Navigation_is_pruned_by_role_on_the_server`, `SecurityTests`, `web/src/__tests__/scan.test.ts` |
| A-002 | Trang chủ — thẻ | xem research A-002 | research A-002 | Đang làm | Phase 1: thẻ sắp xếp/ẩn được, lưu theo người; dữ liệu trong thẻ ở Phase 7 | `Phase1Tests.Writes_need_the_csrf_header` (lưu bố cục) |
| A-003 | Ô tìm kiếm quản trị | xem research A-003 | research A-003 | Chưa làm | | |
| A-010 | Người dùng đang hoạt động | xem research A-010 | research A-010 | Xong (Phase 2) | Lọc theo BlueID (`filter` hợp đồng 8.2): tất cả/thành viên/khách/tài nguyên/bị chặn; lọc "quản trị viên" `Chờ BlueID` (B-10), "có/không giấy phép" `Chờ BlueID` (B-03 — `licenses` không lọc được); thao tác hàng loạt gán/gỡ giấy phép, xoá chạy nền có kết quả từng người; chặn đăng nhập `Chờ BlueID` (B-02), đặt lại mật khẩu `Chờ BlueID` (B-03); M365 không có xuất CSV có tài liệu — BlueAdmin có (BOM UTF-8, chống chèn công thức) | `Phase2UsersTests.List_…`, `Views_…`, `Bulk_…`, `Export_…` |
| A-011 | Thêm người dùng (trình hướng dẫn) | xem research A-011 | research A-011 | Xong (Phase 2) | Cơ bản → giấy phép → hồ sơ → xem lại → xong + tình trạng khởi tạo ở từng sản phẩm (hỏi `provisioning` tới khi sẵn sàng); mật khẩu/buộc đổi/gửi thư `Chờ BlueID` (B-15); vai trò `Chờ BlueID` (B-10); ghế còn lại `Chờ BlueID` (B-11) | `Phase2UsersTests.Add_user_with_license_end_to_end_and_products_provision`, `Add_user_refuses_…` |
| A-012 | Thêm nhiều người bằng CSV | xem research A-012 | research A-012 | Xong (Phase 2) | Mẫu tải về, kiểm từng dòng (tên miền đã xác minh, trùng trong tệp, SKU), sửa tại chỗ, chạy nền, kết quả tải về; tối đa 1 000 dòng/lần | `Phase2UsersTests.Csv_import_validates_rows_then_creates_in_background` |
| A-013 | Chi tiết một người | xem research A-013 | research A-013 | Đang làm | Phase 2 + 5: hồ sơ (ETag), quản lý, nhóm, giấy phép, **thẻ từng sản phẩm** vẽ theo bộ mô tả trường (hợp đồng 5.1), sửa có ETag, trường `sensitive` bắt đăng nhập lại (≤ 5 phút); vai trò `Chờ BlueID` (B-10), đăng nhập gần đây (B-13), đặt lại mật khẩu/MFA/đăng xuất (B-03) | `Phase5ProductsTests.Product_card_…`, `Sensitive_card_field_…`, `Phase2UsersTests.Edit_…` |
| A-014 | Thẻ sản phẩm trong chi tiết người | (Exchange/OneDrive/Teams tab trong khung chi tiết) | research A-013 | Xong (Phase 5) | Mỗi sản phẩm một thẻ; sản phẩm tự quyết ai đọc/sửa (Helpdesk bị sản phẩm từ chối → hiện "không có quyền ở nguồn"); sản phẩm hỏng/chưa cài chỉ mất thẻ của nó + liên kết trang quản trị; loại trường lạ chỉ đọc | `Phase5ProductsTests.Product_card_…`, `Helpdesk_is_refused_…`, `web descriptor.test.ts` |
| A-015 | Người dùng đã xoá | xem research A-015 | research A-015 | Chờ BlueID (B-03) | Xoá mềm 30 ngày làm được (`DELETE /directory/v1/users/{id}`); danh sách/khôi phục/xoá vĩnh viễn chưa có trong hợp đồng | `Phase2UsersTests.Delete_is_soft_and_audited_and_self_delete_is_refused` |
| A-016 | Khách | xem research A-016 | research A-016 | Đang làm | Danh sách khách qua `/directory/v1` (`accountType eq "GUEST"`), gỡ = xoá người dùng; mời `Chờ BlueID` (B-02: `/admin/v1/guests/invitations` chưa nhận Bearer) | `Phase2UsersTests.Views_…` |
| A-017 | Trình hướng dẫn nghỉ việc | xem research A-017 | research A-017 | Xong (Phase 5) | Chọn bước BlueID (gỡ nhóm, gỡ giấy phép — làm được; chặn đăng nhập `Chờ BlueID` B-02; đăng xuất mọi phiên B-03) + bước sản phẩm khai (tham số theo bộ mô tả, gợi ý quản lý), xem trước bằng `dryRun`, xác nhận hai lần với bước xoá dữ liệu, chạy nền có `requestId` (không chạy lặp), kết quả từng bước | `Phase5ProductsTests.Offboarding_previews_then_runs_…` |
| A-020 | Nhóm | xem research A-020 | research A-020 | Đang làm | Phase 3: danh sách lọc theo loại tại BlueID (bảo mật, bảo mật có thư, phân phối, động), tìm, xem thành viên/chủ sở hữu, thêm/gỡ thành viên (nhóm động bị chặn); tạo/sửa/xoá/khôi phục nhóm và sửa chủ sở hữu `Chờ BlueID` (B-14) | `Phase3GroupsRolesTests.Groups_…`, `Members_…`, `Dynamic_…` |
| A-021 | Hộp thư dùng chung, phòng, thiết bị | xem research A-021 | research A-021 | Đang làm | Danh sách tài khoản tài nguyên của BlueID (hợp đồng 8.6); tạo `Chờ BlueID` (B-02: `/admin/v1/resource-accounts`); quyền vào hộp thư theo thẻ BlueMail (Phase 5) | `Phase3GroupsRolesTests.Resource_creation_waits_for_BlueID_admin_api`, `Phase2UsersTests.Views_…` |
| A-030 | Vai trò quản trị | xem research A-030 | research A-030 | Đang làm | Danh mục vai trò + quyền BlueAdmin của từng vai trò, vai trò của chính mình (claim B-05); ai đang giữ vai trò, gán/gỡ, phạm vi đơn vị tổ chức, vai trò sản phẩm khai, cảnh báo số quản trị viên toàn cục `Chờ BlueID` (B-10) | `Phase3GroupsRolesTests.Roles_page_…`, `SecurityTests` |
| A-040 | Sản phẩm của bạn | xem research A-040 | research A-040 | Đang làm | Phase 4: sản phẩm + SKU theo cấu hình, liên kết trang quản trị sản phẩm; số ghế/gia hạn/dùng thử `Chờ BlueID` (B-11); không có thanh toán trực tuyến (spec 10) | `Phase4BillingDomainsTests.Billing_…` |
| A-041 | Giấy phép | xem research A-041 | research A-041 | Đang làm | Gán/gỡ theo người ở trang người dùng (Phase 2); ghế còn lại `Chờ BlueID` (B-11); gán theo nhóm `Chờ BlueID` (B-12) | `Phase4BillingDomainsTests.Billing_…`, `Phase2UsersTests.Seat_limit_…` |
| A-042 | Yêu cầu mua thêm/gia hạn | xem research A-042 | research A-042 | Xong (Phase 4) | Thành yêu cầu hỗ trợ thương mại số `BA-000123` (sequence CSDL), hạn trả lời theo mức C, ghi nhật ký; M365 có thanh toán trực tuyến — BlueAdmin cố ý không có | `Phase4BillingDomainsTests.Purchase_request_…` |
| A-050 | Tên miền | xem research A-050 | research A-050 | Đang làm | Danh sách từ BlueID; bản ghi DNS của mọi sản phẩm gộp một bảng (hợp đồng 7), kiểm DNS ngay, tải dạng zone; một sản phẩm hỏng chỉ mất phần của nó; thêm/xác minh/chọn dịch vụ/mặc định/gỡ `Chờ BlueID` (B-03) | `Phase4BillingDomainsTests.Dns_records_…` |
| A-051 | Hướng dẫn cài đặt | xem research A-051 | research A-051 | Xong (Phase 4) | Các bước tính trực tiếp từ nguồn (tên miền, DNS, người dùng, chuyển thư qua liên kết `import` của BlueMail — hợp đồng 12), không lưu danh sách việc | `Phase4BillingDomainsTests.Setup_guide_…` |
| A-060 | Cài đặt — Dịch vụ | xem research A-060 | research A-060 | Xong (Phase 5) | Danh sách sản phẩm, mỗi cái mở cài đặt cấp tổ chức theo bộ mô tả (hợp đồng 9), ghi có ETag, liên kết trang quản trị riêng | `Phase5ProductsTests.Service_settings_…` |
| A-061 | Cài đặt — Bảo mật và quyền riêng tư | xem research A-061 | research A-061 | Đang làm | Gom trường sản phẩm gắn `security` (quản trị bảo mật chỉ sửa được các trường này); chính sách mật khẩu/MFA/tự đặt lại `Chờ BlueID` (B-03), thời hạn thẻ `Chờ BlueID` (B-02: `/admin/v1/policies/tokens` chưa nhận Bearer) | `Phase5ProductsTests.Service_settings_…` |
| A-062 | Cài đặt — Hồ sơ tổ chức | xem research A-062 | research A-062 | Đang làm | Thông tin tenant đọc từ BlueID; ô ứng dụng tuỳ chỉnh và quyền riêng tư báo cáo lưu ở BlueAdmin (có nhật ký); sửa tên/địa chỉ/liên hệ và thương hiệu `Chờ BlueID` (B-03) | `Phase5ProductsTests.Org_profile_…` |
| A-070 | Tình trạng dịch vụ | xem research A-070 | research A-070 | Chưa làm | | |
| A-071 | Trung tâm thông báo | xem research A-071 | research A-071 | Chưa làm | | |
| A-080 | Báo cáo sử dụng | xem research A-080 | research A-080 | Chưa làm | | |
| A-081 | Tìm nhật ký kiểm toán gộp | xem research A-081 | research A-081 | Chưa làm | | |
| A-090 | Hỗ trợ | xem research A-090 | research A-090 | Chưa làm | | |
| A-095 | Trung tâm quản trị chuyên sâu | xem research A-095 | research A-095 | Chưa làm | | |
| A-100 | Người điều hành — bàn hỗ trợ | (không có ở M365 cho khách; phía Microsoft) | — | Chưa làm | Khác có chủ ý: vùng của người điều hành nền tảng | |
| A-101 | Người điều hành — soạn sự cố, bài thông báo | (phía Microsoft) | — | Chưa làm | Khác có chủ ý | |
| A-102 | Người điều hành — tổng quan nền tảng | (phía Microsoft) | — | Chưa làm | Khác có chủ ý | |

## Ngoài phạm vi (đặc tả mục 10)

Intune/thiết bị, Windows Update, Copilot/AI, Viva, Microsoft Store, thanh toán trực tuyến và hoá đơn, GDAP/đối tác, PowerShell, ứng dụng
di động quản trị — `Ngoài phạm vi`, không có mã A.

## Xem trên admin center thật

- 2026-12-06 (Phase 0): trình duyệt điều khiển được trên máy phát triển (Chrome qua DevTools) mở `https://admin.microsoft.com/` thì
  bị chuyển tới trang đăng nhập `login.microsoftonline.com` — **không có phiên đã đăng nhập sẵn**. Không đăng nhập thay, không thao tác gì.
  ⇒ Mọi dòng hiện **chỉ đối chiếu theo tài liệu**. Khi chủ sản phẩm cung cấp trình duyệt đã đăng nhập (chỉ xem) hoặc tenant thử nghiệm
  riêng, bổ sung cột Khác biệt; ảnh chụp đưa vào kho phải cắt mọi tên, email, dữ liệu của công ty.
