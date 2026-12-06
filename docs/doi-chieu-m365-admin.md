# Đối chiếu với Microsoft 365 admin center

Quy trình: đặc tả mục 3. Hành vi của M365 lấy từ **tài liệu chính thức** (chi tiết và URL: `docs/research/m365-admin-tai-lieu.md`,
đọc 2026-12-06). Xem trên admin center thật: **chưa** — xem mục "Xem trên admin center thật" cuối tài liệu.

Trạng thái: `Chưa làm` / `Đang làm` / `Xong` / `Khác có chủ ý` (lý do) / `Ngoài phạm vi` / `Chờ BlueID` (mã B) / `Chờ sản phẩm` (mã P).
Một dòng chỉ `Xong` khi có phép thử chấp nhận (cột Bằng chứng).

| Mã | Chức năng | Hành vi của M365 admin center | Nguồn | BlueAdmin | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|
| A-001 | Bố cục, điều hướng, chế độ rút gọn/đầy đủ | xem research A-001 | research A-001 | Xong (Phase 1) | Điều hướng tính ở máy chủ theo vai trò; ghim mục, thu gọn, chế độ đơn giản lưu theo người (`/api/me/prefs`); thêm giao diện tối | `Phase1Tests.Navigation_is_pruned_by_role_on_the_server`, `SecurityTests`, `web/src/__tests__/scan.test.ts` |
| A-002 | Trang chủ — thẻ | xem research A-002 | research A-002 | Xong (Phase 7) | Thẻ sắp xếp/ẩn, lưu theo người; mỗi thẻ tự lấy nguồn của nó (một nguồn hỏng chỉ ảnh hưởng thẻ đó): người dùng, giấy phép, tên miền, tình trạng, thông báo chưa đọc, việc nên làm (gộp `summary` sản phẩm, dẫn về trang của BlueAdmin khi có), hỗ trợ, cài đặt, chỉ số sản phẩm; việc nên làm của BlueID `Chờ BlueID` (B-03) | `Phase7ReportsHomeSearchTests.Home_merges_…` |
| A-003 | Ô tìm kiếm quản trị | xem research A-003 | research A-003 | Xong (Phase 7) | Trang/cài đặt khớp trong điều hướng của chính người đó (không lộ trang không có quyền), người dùng và nhóm từ BlueID chỉ khi có quyền đọc, lệnh nhanh "đặt lại mật khẩu cho …" (EN/VI, không dấu) mở trang người đó — thao tác đặt lại `Chờ BlueID` (B-03) | `Phase7ReportsHomeSearchTests.Search_finds_…` |
| A-004 | Việc nên làm (gợi ý) | Trang "Recommendations"/thẻ gợi ý trên trang chủ | research A-002 | Xong (Phase 8) | Gộp `actions` từ `summary` của mọi sản phẩm (hợp đồng 4), sắp theo mức độ, dẫn về trang của BlueAdmin khi đối tượng có trang (người, nhóm, tên miền), ẩn/hiện lại theo từng người; gợi ý của BlueID `Chờ BlueID` (B-03) | `Phase7ReportsHomeSearchTests.Home_merges_…` |
| A-010 | Người dùng đang hoạt động | xem research A-010 | research A-010 | Xong (Phase 2) | Lọc theo BlueID (`filter` hợp đồng 8.2): tất cả/thành viên/khách/tài nguyên/bị chặn; lọc "quản trị viên" `Chờ BlueID` (B-10), "có/không giấy phép" `Chờ BlueID` (B-03 — `licenses` không lọc được); thao tác hàng loạt gán/gỡ giấy phép, xoá chạy nền có kết quả từng người; chặn đăng nhập `Chờ BlueID` (B-02), đặt lại mật khẩu `Chờ BlueID` (B-03); M365 không có xuất CSV có tài liệu — BlueAdmin có (BOM UTF-8, chống chèn công thức) | `Phase2UsersTests.List_…`, `Views_…`, `Bulk_…`, `Export_…` |
| A-011 | Thêm người dùng (trình hướng dẫn) | xem research A-011 | research A-011 | Xong (Phase 2) | Cơ bản → giấy phép → hồ sơ → xem lại → xong + tình trạng khởi tạo ở từng sản phẩm (hỏi `provisioning` tới khi sẵn sàng); mật khẩu/buộc đổi/gửi thư `Chờ BlueID` (B-15); vai trò `Chờ BlueID` (B-10); ghế còn lại `Chờ BlueID` (B-11) | `Phase2UsersTests.Add_user_with_license_end_to_end_and_products_provision`, `Add_user_refuses_…` |
| A-012 | Thêm nhiều người bằng CSV | xem research A-012 | research A-012 | Xong (Phase 2) | Mẫu tải về, kiểm từng dòng (tên miền đã xác minh, trùng trong tệp, SKU), sửa tại chỗ, chạy nền, kết quả tải về; tối đa 1 000 dòng/lần | `Phase2UsersTests.Csv_import_validates_rows_then_creates_in_background` |
| A-013 | Chi tiết một người | xem research A-013 | research A-013 | Chờ BlueID (B-03, B-13) — phần BlueAdmin xong | Phase 2 + 5: hồ sơ (ETag), quản lý, nhóm, giấy phép, **thẻ từng sản phẩm** vẽ theo bộ mô tả trường (hợp đồng 5.1), sửa có ETag, trường `sensitive` bắt đăng nhập lại (≤ 5 phút); vai trò `Chờ BlueID` (B-10), đăng nhập gần đây (B-13), đặt lại mật khẩu/MFA/đăng xuất (B-03) | `Phase5ProductsTests.Product_card_…`, `Sensitive_card_field_…`, `Phase2UsersTests.Edit_…` |
| A-014 | Thẻ sản phẩm trong chi tiết người | (Exchange/OneDrive/Teams tab trong khung chi tiết) | research A-013 | Xong (Phase 5) | Mỗi sản phẩm một thẻ; sản phẩm tự quyết ai đọc/sửa (Helpdesk bị sản phẩm từ chối → hiện "không có quyền ở nguồn"); sản phẩm hỏng/chưa cài chỉ mất thẻ của nó + liên kết trang quản trị; loại trường lạ chỉ đọc | `Phase5ProductsTests.Product_card_…`, `Helpdesk_is_refused_…`, `web descriptor.test.ts` |
| A-015 | Người dùng đã xoá | xem research A-015 | research A-015 | Chờ BlueID (B-03) | Xoá mềm 30 ngày làm được (`DELETE /directory/v1/users/{id}`); danh sách/khôi phục/xoá vĩnh viễn chưa có trong hợp đồng | `Phase2UsersTests.Delete_is_soft_and_audited_and_self_delete_is_refused` |
| A-016 | Khách | xem research A-016 | research A-016 | Chờ BlueID (B-02) — phần BlueAdmin xong | Danh sách khách qua `/directory/v1` (`accountType eq "GUEST"`), gỡ = xoá người dùng; mời `Chờ BlueID` (B-02: `/admin/v1/guests/invitations` chưa nhận Bearer) | `Phase2UsersTests.Views_…` |
| A-017 | Trình hướng dẫn nghỉ việc | xem research A-017 | research A-017 | Xong (Phase 5) | Chọn bước BlueID (gỡ nhóm, gỡ giấy phép — làm được; chặn đăng nhập `Chờ BlueID` B-02; đăng xuất mọi phiên B-03) + bước sản phẩm khai (tham số theo bộ mô tả, gợi ý quản lý), xem trước bằng `dryRun`, xác nhận hai lần với bước xoá dữ liệu, chạy nền có `requestId` (không chạy lặp), kết quả từng bước | `Phase5ProductsTests.Offboarding_previews_then_runs_…` |
| A-020 | Nhóm | xem research A-020 | research A-020 | Chờ BlueID (B-14) — phần BlueAdmin xong | Phase 3: danh sách lọc theo loại tại BlueID (bảo mật, bảo mật có thư, phân phối, động), tìm, xem thành viên/chủ sở hữu, thêm/gỡ thành viên (nhóm động bị chặn); tạo/sửa/xoá/khôi phục nhóm và sửa chủ sở hữu `Chờ BlueID` (B-14) | `Phase3GroupsRolesTests.Groups_…`, `Members_…`, `Dynamic_…` |
| A-021 | Hộp thư dùng chung, phòng, thiết bị | xem research A-021 | research A-021 | Chờ BlueID (B-02) — phần BlueAdmin xong | Danh sách tài khoản tài nguyên của BlueID (hợp đồng 8.6); tạo `Chờ BlueID` (B-02: `/admin/v1/resource-accounts`); quyền vào hộp thư theo thẻ BlueMail (Phase 5) | `Phase3GroupsRolesTests.Resource_creation_waits_for_BlueID_admin_api`, `Phase2UsersTests.Views_…` |
| A-030 | Vai trò quản trị | xem research A-030 | research A-030 | Chờ BlueID (B-10) — phần BlueAdmin xong | Danh mục vai trò + quyền BlueAdmin của từng vai trò, vai trò của chính mình (claim B-05); ai đang giữ vai trò, gán/gỡ, phạm vi đơn vị tổ chức, vai trò sản phẩm khai, cảnh báo số quản trị viên toàn cục `Chờ BlueID` (B-10) | `Phase3GroupsRolesTests.Roles_page_…`, `SecurityTests` |
| A-040 | Sản phẩm của bạn | xem research A-040 | research A-040 | Chờ BlueID (B-11) — phần BlueAdmin xong | Phase 4: sản phẩm + SKU theo cấu hình, liên kết trang quản trị sản phẩm; số ghế/gia hạn/dùng thử `Chờ BlueID` (B-11); không có thanh toán trực tuyến (spec 10) | `Phase4BillingDomainsTests.Billing_…` |
| A-041 | Giấy phép | xem research A-041 | research A-041 | Chờ BlueID (B-11, B-12) — phần BlueAdmin xong | Gán/gỡ theo người ở trang người dùng (Phase 2); ghế còn lại `Chờ BlueID` (B-11); gán theo nhóm `Chờ BlueID` (B-12) | `Phase4BillingDomainsTests.Billing_…`, `Phase2UsersTests.Seat_limit_…` |
| A-042 | Yêu cầu mua thêm/gia hạn | xem research A-042 | research A-042 | Xong (Phase 4) | Thành yêu cầu hỗ trợ thương mại số `BA-000123` (sequence CSDL), hạn trả lời theo mức C, ghi nhật ký; M365 có thanh toán trực tuyến — BlueAdmin cố ý không có | `Phase4BillingDomainsTests.Purchase_request_…` |
| A-050 | Tên miền | xem research A-050 | research A-050 | Chờ BlueID (B-03) — phần BlueAdmin xong | Danh sách từ BlueID; bản ghi DNS của mọi sản phẩm gộp một bảng (hợp đồng 7), kiểm DNS ngay, tải dạng zone; một sản phẩm hỏng chỉ mất phần của nó; thêm/xác minh/chọn dịch vụ/mặc định/gỡ `Chờ BlueID` (B-03) | `Phase4BillingDomainsTests.Dns_records_…` |
| A-051 | Hướng dẫn cài đặt | xem research A-051 | research A-051 | Xong (Phase 4) | Các bước tính trực tiếp từ nguồn (tên miền, DNS, người dùng, chuyển thư qua liên kết `import` của BlueMail — hợp đồng 12), không lưu danh sách việc | `Phase4BillingDomainsTests.Setup_guide_…` |
| A-060 | Cài đặt — Dịch vụ | xem research A-060 | research A-060 | Xong (Phase 5) | Danh sách sản phẩm, mỗi cái mở cài đặt cấp tổ chức theo bộ mô tả (hợp đồng 9), ghi có ETag, liên kết trang quản trị riêng | `Phase5ProductsTests.Service_settings_…` |
| A-061 | Cài đặt — Bảo mật và quyền riêng tư | xem research A-061 | research A-061 | Chờ BlueID (B-02, B-03) — phần BlueAdmin xong | Gom trường sản phẩm gắn `security` (quản trị bảo mật chỉ sửa được các trường này); chính sách mật khẩu/MFA/tự đặt lại `Chờ BlueID` (B-03), thời hạn thẻ `Chờ BlueID` (B-02: `/admin/v1/policies/tokens` chưa nhận Bearer) | `Phase5ProductsTests.Service_settings_…` |
| A-062 | Cài đặt — Hồ sơ tổ chức | xem research A-062 | research A-062 | Chờ BlueID (B-03) — phần BlueAdmin xong | Thông tin tenant đọc từ BlueID; ô ứng dụng tuỳ chỉnh và quyền riêng tư báo cáo lưu ở BlueAdmin (có nhật ký); sửa tên/địa chỉ/liên hệ và thương hiệu `Chờ BlueID` (B-03) | `Phase5ProductsTests.Org_profile_…` |
| A-070 | Tình trạng dịch vụ | xem research A-070 | research A-070 | Xong (Phase 6) | Một dòng mỗi dịch vụ (BlueID, từng sản phẩm, BlueAdmin), thành phần từ `blueadmin/v1/health` (hợp đồng 13) dò mỗi phút; sự cố tự mở sau N lần dò hỏng liên tiếp và tự đóng khi lành, gửi thư người đăng ký; sự cố chỉ hiện cho tổ chức bị ảnh hưởng; lịch sử 30 ngày. Dò sản phẩm cần thẻ ứng dụng `Chờ BlueID` (B-06) — trước đó trang vẫn chạy, chỉ thiếu thành phần; BlueID `Chờ BlueID` (B-09) | `Phase6HealthMessagesSupportTests.Probes_…`, `…Operator_incident_reaches_only_affected_tenants_…` |
| A-071 | Trung tâm thông báo | xem research A-071 | research A-071 | Xong (Phase 6) | Hộp đến/chưa đọc/yêu thích/lưu trữ theo từng quản trị viên; lọc dịch vụ, loại, nhãn, tìm; chia sẻ qua thư; thư tóm tắt hằng ngày/tuần theo dịch vụ, chỉ gửi bài mới; bài hẹn giờ và giới hạn đối tượng; song ngữ EN/VI | `Phase6HealthMessagesSupportTests.Message_center_…`, `…Digest_job_…` |
| A-080 | Báo cáo sử dụng | xem research A-080 | research A-080 | Xong (Phase 7) | Người dùng hoạt động của mọi sản phẩm trên một biểu đồ (có bảng số thay thế), báo cáo riêng từng sản phẩm theo bộ mô tả cột (hợp đồng 10), 7/30/90/180 ngày, xuất CSV do BlueAdmin dựng để ẩn tên áp cả vào tệp; ẩn tên bằng mã giả ổn định theo tổ chức; hoạt động đăng nhập BlueID `Chờ BlueID` (B-13) | `Phase7ReportsHomeSearchTests.Report_catalog_…`, `…Per_user_reports_conceal_names_…` |
| A-081 | Tìm nhật ký kiểm toán gộp | xem research A-081 | research A-081 | Xong (Phase 8) | Một danh sách mới trước từ nhật ký BlueAdmin + mọi sản phẩm (hợp đồng 11); lọc thời gian (≤90 ngày), người làm, thao tác, dịch vụ, chữ; con trỏ gộp theo thời điểm không sót/không trùng; xuất CSV (chống chèn công thức); nguồn hỏng chỉ mất phần của nó; nhật ký BlueID `Chờ BlueID` (B-13). M365 tạo "tìm kiếm" chạy nền — BlueAdmin trả ngay vì nguồn đã phân trang | `Phase8AuditCentersTests.Unified_audit_…`, `…Own_actions_are_in_the_search_…` |
| A-090 | Hỗ trợ | xem research A-090 | research A-090 | Xong (Phase 6) | Yêu cầu số `BA-…`, mức A/B/C quyết định hạn phản hồi (1 giờ/4 giờ/1 ngày), gợi ý bài trước khi gửi, đính kèm ≤10 MB (loại cho phép, tên tệp làm sạch, luôn tải xuống), trao đổi hai chiều, thư báo khi có trả lời; M365 có gọi lại điện thoại — BlueAdmin cố ý không | `Phase6HealthMessagesSupportTests.Support_request_flows_…` |
| A-095 | Trung tâm quản trị chuyên sâu | xem research A-095 | research A-095 | Xong (Phase 8) | Liên kết từ `links` của từng sản phẩm (hợp đồng 12), sản phẩm từ chối người gọi thì không hiện; cổng BlueID là cấu hình `BlueId:AdminUrl` | `Phase8AuditCentersTests.Admin_centers_…` |
| A-100 | Người điều hành — bàn hỗ trợ | (không có ở M365 cho khách; phía Microsoft) | — | Xong (Phase 6) | Khác có chủ ý: vùng của người điều hành nền tảng; lọc trạng thái/mức/người xử lý/quá hạn/loại; nhận việc, đổi trạng thái/mức; phiên hỗ trợ qua BlueID `Chờ BlueID` (B-07, trả 501) | `Phase6HealthMessagesSupportTests.Support_request_flows_…` |
| A-101 | Người điều hành — soạn sự cố, bài thông báo | (phía Microsoft) | — | Xong (Phase 6) | Khác có chủ ý; song ngữ (bắt buộc tiếng Anh), hẹn giờ, chọn tổ chức; cập nhật sự cố gửi thư người đăng ký | `Phase6HealthMessagesSupportTests.Operator_incident_…`, `…Message_center_…` |
| A-102 | Người điều hành — tổng quan nền tảng | (phía Microsoft) | — | Chờ BlueID (B-07) — phần BlueAdmin xong | Khác có chủ ý; số sự cố, yêu cầu mở/quá hạn, yêu cầu mua, tình trạng dịch vụ; danh sách tổ chức `Chờ BlueID` (B-07) với liên kết trang quản trị nền tảng | `Phase6HealthMessagesSupportTests.Support_request_flows_…` (overview) |

## Rà lần cuối (Phase 9, 2026-12-06)

- Chờ BlueID: 12 dòng
- Xong: 20 dòng

- Mọi dòng `Xong` trỏ tới phép thử chấp nhận chạy trong `dotnet test` (BlueID giả + sản phẩm giả đúng hợp đồng).
- Mọi dòng `Chờ BlueID` có phần của BlueAdmin chạy được; giao diện hiện nút bị khoá kèm mã yêu cầu (vd. `B-03`) thay vì ẩn, và liên kết
  sang trang quản trị của hệ thống đích khi có. Khi BlueID cài yêu cầu, chỉ cần bật `Capability` tương ứng và nối lời gọi trong
  `Integrations/BlueId` (hợp đồng đã ghi ở `docs/yeu-cau/B-blueid.md`).
- Chưa xem được admin center thật (mục dưới) — cột Khác biệt dựa trên tài liệu chính thức.
- Nghiệm thu Phase 9 (`docker compose up -d` với BlueID dev): stack chạy, TLS tới BlueID dev qua CA riêng, BlueID trả `invalid_client`
  vì client `blueadmin` chưa đăng ký (B-01) → trang lỗi đăng nhập có mã `blueid_invalid_client`. Đăng nhập thật làm được ngay khi B-01 xong.
  B-01 không tự làm được ở phía BlueAdmin: BlueID dev chỉ nhận ứng dụng gắn với một tài nguyên đã có trong `OAuthSeeder.Products`
  (BlueID docs/12 mục 4.1), thêm tài nguyên mới là thay đổi hợp đồng của BlueID.
- Hợp đồng BlueID 1.22 (2026-12-06): B-01 (ứng dụng `blueadmin`) và B-05 (claim `bid_admin_roles`) đã có; vai trò người điều hành
  nền tảng là `PLATFORM_ADMIN`; BlueID công bố PAR (RFC 9126) nên BlueAdmin xác thực client ở `/connect/par` bằng `private_key_jwt`;
  `GET /directory/v1/domains` trả `data` là mảng trần (đã kiểm trên đường truyền) — BlueAdmin nhận cả hai khuôn.
  E2E với BlueID dev thật (`--filter Category=E2E-BlueID`, `BA_E2E_BLUEID_URL`): đăng nhập trên trang của BlueID bằng tài khoản
  mẫu, giao diện theo ngôn ngữ người dùng (VI/EN, 1366×768 và 375×812), danh sách người dùng; thêm người có giấy phép
  `mail.standard` → BlueID tạo người và gán giấy phép; đặt lại mật khẩu / chặn đăng nhập khoá chờ B-03/B-02; nghỉ việc (gỡ giấy
  phép) xem trước rồi chạy; xoá người; tên miền đọc từ BlueID, thêm tên miền khoá chờ B-03. Kết quả: 2/2 đạt.
- E2E trình duyệt thật (đặc tả mục 9; `tests/BlueAdmin.IntegrationTests/E2E`, Playwright + Chrome, `--filter Category=E2E`):
  BlueAdmin chạy trên cổng HTTP thật với giao diện đã build, đăng nhập qua BlueID giả bằng chuyển hướng OIDC như production.
  Kịch bản: đăng nhập + trang chủ + báo cáo (EN/VI, sáng/tối, 1366×768 và 375×812); thêm người có giấy phép → sản phẩm cấp tài
  khoản; đặt lại mật khẩu / thêm tên miền hiện khoá chờ B-03; nghỉ việc có xem trước, hai lần xác nhận bước xoá dữ liệu, kết quả.
  Mỗi màn hình qua axe-core (WCAG 2.0/2.1 A + AA, lỗi serious/critical = trượt). Lần chạy đầu tìm ra và đã sửa: tương phản nhãn
  trạng thái và chữ phụ, mục menu đang chọn ở chế độ tối, nút xác nhận không theo theme (`Modal.confirm` tĩnh → `App.useApp().modal`),
  ô chọn dòng và thanh tiến độ không có tên, `aria-required` trên Select, nút tài khoản có tên không chứa chữ hiển thị, tên miền
  mặc định không được điền khi danh sách tên miền về sau biểu mẫu.

## Ngoài phạm vi (đặc tả mục 10)

Intune/thiết bị, Windows Update, Copilot/AI, Viva, Microsoft Store, thanh toán trực tuyến và hoá đơn, GDAP/đối tác, PowerShell, ứng dụng
di động quản trị — `Ngoài phạm vi`, không có mã A.

## Xem trên admin center thật

- 2026-12-06 (Phase 0): trình duyệt điều khiển được trên máy phát triển (Chrome qua DevTools) mở `https://admin.microsoft.com/` thì
  bị chuyển tới trang đăng nhập `login.microsoftonline.com` — **không có phiên đã đăng nhập sẵn**. Không đăng nhập thay, không thao tác gì.
  ⇒ Mọi dòng hiện **chỉ đối chiếu theo tài liệu**. Khi chủ sản phẩm cung cấp trình duyệt đã đăng nhập (chỉ xem) hoặc tenant thử nghiệm
  riêng, bổ sung cột Khác biệt; ảnh chụp đưa vào kho phải cắt mọi tên, email, dữ liệu của công ty.
