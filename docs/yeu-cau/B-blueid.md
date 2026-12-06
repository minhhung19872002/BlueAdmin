# Yêu cầu của BlueAdmin gửi BlueID (`B-…`)

Ngày: 2026-12-06 · Theo hợp đồng BlueID **1.21** · Người gửi: BlueAdmin (Phase 0)

BlueAdmin là trung tâm quản trị chung (tương đương admin.microsoft.com) **gọi BlueID thay mặt quản trị viên** — thẻ mang danh tính
người đó, BlueID kiểm quyền của chính người đó. Hợp đồng 1.21 có `/directory/v1` (uỷ quyền `directory.read`/`directory.readwrite`) nhưng
**chưa** cho một sản phẩm gọi `/admin/v1` bằng thẻ, chưa đăng ký BlueAdmin, và chưa cho một ứng dụng xin thẻ của tài nguyên sản phẩm
khác. Mỗi dòng dưới: điều cần, vì sao, đề xuất (BlueID quyết cách làm), BlueAdmin làm gì khi chưa có.

Trạng thái: `Chờ` (chưa trả lời) / `Đã có (1.xx)` / `Từ chối` (lý do).

| Mã | Cần | Vì sao (chức năng BlueAdmin) | Đề xuất | Khi chưa có | Trạng thái |
|---|---|---|---|---|---|
| **B-01** | Đăng ký BlueAdmin là sản phẩm first-party: tài nguyên + ứng dụng bí mật `blueadmin` (`private_key_jwt`, BFF: code + PKCE + refresh) | Đăng nhập quản trị viên (Phase 1) | Biến `BID_RESOURCE_ADMIN` (dev `https://api.admin.blue.test`), không SKU, không sự kiện; mục `blueadmin` trong `BID_PRODUCT_CLIENTS_FILE` với `redirectUris` `https://admin.blue.test:55443/signin-oidc` (dev) | BlueAdmin không đăng nhập được với BlueID thật; chạy với BlueID giả trong tests | Đã có (1.22) |
| **B-02** | Phạm vi uỷ quyền cho `/admin/v1`: `admin.read`, `admin.readwrite` trên `{issuer}/directory` (hoặc tài nguyên mới `{issuer}/admin`), kiểm theo **vai trò quản trị của chính người dùng** như cổng BlueID; chỉ ứng dụng first-party được xin | Mọi thao tác quản trị không có trong `/directory/v1`: đặt lại mật khẩu, chặn đăng nhập, đăng xuất mọi phiên, MFA, người đã xoá, vai trò, gói, tên miền, nhật ký, chính sách, hồ sơ tổ chức, khách, tài khoản tài nguyên | Thẻ uỷ quyền `aud = {issuer}/directory`, `scp` chứa `admin.readwrite`; `/admin/v1` nhận Bearer song song cookie cổng | Các chức năng đó ở trạng thái `Chờ BlueID` trong bảng đối chiếu; thẻ của chúng hiện "chưa hỗ trợ" + liên kết sang cổng quản trị BlueID |
| **B-03** | **Đưa `/admin/v1` vào hợp đồng** (khuôn yêu cầu/trả lời, mã lỗi, phân trang, ETag) cho các nhóm ở bảng B-03 dưới | Không đoán hợp đồng (đặc tả BlueAdmin mục 0) | OpenAPI công bố cùng hợp đồng, phép thử hợp đồng như `/directory/v1` | Không viết mã cho endpoint chưa có khuôn | Chờ |
| **B-04** | Ứng dụng `blueadmin` xin được **thẻ uỷ quyền cho tài nguyên của từng sản phẩm** (refresh token của phiên với `resource` khác — hợp đồng 3.2), phạm vi mới `mail.admin`, `chat.admin`, `drive.admin` trên tài nguyên tương ứng | Gọi hợp đồng quản trị sản phẩm thay mặt quản trị viên (`docs/05-hop-dong-quan-tri.md` mục 2.2) | Thêm phạm vi `*.admin` vào khai báo tài nguyên sản phẩm (first-party, không hỏi đồng ý); cho `blueadmin` dùng `resource` ∈ {tài nguyên sản phẩm Blue} | Thẻ sản phẩm trong BlueAdmin hiện "không lấy được thẻ (B-04)"; sản phẩm giả trong tests nhận thẻ do BlueID giả cấp |
| **B-05** | Claim vai trò quản trị BlueID của người dùng trong access token **mọi** tài nguyên (vd. `bid_admin_roles: ["GLOBAL_ADMIN","USER_ADMIN"]`, chỉ mã, mảng) | Sản phẩm chấp nhận quản trị viên toàn cục (như Global Admin của M365 có quyền mọi admin center) mà không phải gán `Mail.Admin` riêng | Claim mới (thêm, không phá) + danh sách mã vai trò ổn định trong hợp đồng | Đã có (1.22) |
| **B-06** | Thẻ ứng dụng (client credentials) của `blueadmin`: (a) `resource = {issuer}/directory`, `directory.read.all` với `tenant=<tid>` cho **mọi tenant đang hoạt động** (BlueAdmin không có SKU nên luật mục 3.4 không áp được); (b) `resource` = tài nguyên sản phẩm với vai trò ứng dụng mới `AdminCenter.Read`; (c) danh sách tenant: `GET /internal/v1/tenants` cho BlueAdmin (mọi tenant) | Việc nền không có người: dò tình trạng, thư tóm tắt, báo cáo định kỳ, đối tượng của sự cố | Như mục 3.4 nhưng điều kiện "tenant đang hoạt động/dùng thử" | Dò tình trạng chỉ dùng `/health` công khai (B-09) và `blueadmin/v1/health` khi có thẻ; báo cáo định kỳ chỉ chạy khi có |
| **B-07** | Biết người đăng nhập là **người điều hành nền tảng**, và gọi `/admin/v1/platform/*` (đã có trong hợp đồng mục 9: tenants, support-sessions…) bằng thẻ của họ | Vùng "người điều hành nền tảng" của BlueAdmin (đặc tả mục 7): bàn hỗ trợ mở phiên hỗ trợ, tổng quan tenant | Claim `bid_admin_roles` (B-05) có `PLATFORM_ADMIN` (1.22: vai trò nền tảng có trong claim), hoặc `GET /admin/v1/me/permissions`; `/admin/v1/platform/*` nhận thẻ B-02 | Vùng điều hành chỉ mở cho người có claim; mở phiên hỗ trợ hiện "Chờ BlueID (B-07)" + liên kết sang trang nền tảng của BlueID |
| **B-08** | Ghi rõ `max_age` (OIDC Core 3.1.2.1) và `prompt=login` ở `/connect/authorize` được tôn trọng, `auth_time` đúng | Thao tác nhạy cảm bắt đăng nhập lại (đặc tả mục 8) | Ghi vào hợp đồng mục 4/5.3.1 (có phép thử) | BlueAdmin vẫn gửi `max_age=0`/`prompt=login` (chuẩn OIDC) và **tự kiểm `auth_time`** trong ID token trả về; không đạt thì từ chối thao tác |
| **B-09** | `GET {issuer}/health` (hoặc đường dẫn khác) công khai, khuôn ổn định `{ status, components[] }` | Trang Tình trạng dịch vụ có dòng BlueID; dò tự động | Thêm vào hợp đồng mục 2 | Dòng BlueID chỉ dựa vào discovery `/.well-known/openid-configuration` trả 200 trong 3 s (đã có trong hợp đồng) và sự cố do người điều hành đăng — đã làm: `HealthProbe` dò discovery mỗi phút, sự cố tự động như sản phẩm |
| **B-10** | Danh sách vai trò quản trị: BlueID **và** `adminRoles` sản phẩm khai (hợp đồng 3.1 đã có trường), kèm mô tả quyền, có thể gán cho **nhóm**, phạm vi **đơn vị tổ chức** | Trang Vai trò (đặc tả 6.4) | Trong B-03 nhóm "Vai trò" | Trang Vai trò `Chờ BlueID` |
| **B-11** | Trạng thái gói của tenant cho quản trị viên tenant: SKU, ghế đã mua, **ghế đã dùng** (BlueID đếm), `validFrom/validTo`, dùng thử | Trang "Sản phẩm của bạn", "Giấy phép" (bài học 5: bộ đếm từ cùng nguồn) | Trong B-03 nhóm "Gói" | `Chờ BlueID` |
| **B-12** | Gán giấy phép **theo nhóm** (`assignedVia` đã có ở `License`, hợp đồng 8.3) — API gán/gỡ | Giấy phép theo nhóm (6.5) | Trong B-03 nhóm "Giấy phép" | `Chờ BlueID` |
| **B-13** | Nhật ký đăng nhập của một người và nhật ký kiểm toán của tenant, tìm theo thời gian/người/thao tác, có con trỏ | "Hoạt động đăng nhập gần đây" (6.2.4), tìm nhật ký gộp (6.9) | Trong B-03 nhóm "Nhật ký" | Phần BlueID của tìm nhật ký gộp hiện "không lấy được (B-13)" |
| **B-14** | Nhóm động và nhóm có thư: tạo/sửa/xoá/khôi phục nhóm, chủ sở hữu, luật động (`/directory/v1` chỉ có thêm/gỡ thành viên) | Trang Nhóm (6.3) | Ghi vào `/directory/v1` (POST/PATCH/DELETE `/groups`) hoặc `/admin/v1` | Danh sách, xem, thêm/gỡ thành viên làm được bằng `/directory/v1`; tạo/sửa/xoá `Chờ BlueID` |
| **B-15** | Khuôn thân `POST /directory/v1/users` và `PATCH /directory/v1/users/{id}` (danh sách trường ghi được; mật khẩu ban đầu, buộc đổi lần đầu, gửi mật khẩu qua thư) | Trình hướng dẫn thêm người (6.2.2), thêm nhiều người (6.2.3) | Ghi vào hợp đồng mục 8.4 (hiện chỉ ghi ví dụ cho tài khoản tài nguyên, mục 8.6/13) | Tạo người với các trường hợp đồng đã ghi (`userPrincipalName`, `displayName`, `accountType`); mật khẩu và buộc đổi `Chờ BlueID` |
| **B-16** | Sự kiện hoặc API cho BlueAdmin biết **khởi tạo ở sản phẩm** đã xong sau khi gán giấy phép — hoặc xác nhận rằng đó là việc của sản phẩm (BlueAdmin hỏi `blueadmin/v1/users/{sub}/provisioning` của từng sản phẩm) | Bài học 4: "đã gửi lệnh" ≠ "đã có tác dụng" | BlueID xác nhận không cần thay đổi (BlueAdmin hỏi sản phẩm) | BlueAdmin hỏi sản phẩm |
| **B-17** | Phát hành gói `BlueID.AspNetCore` **1.22.0** lên feed GitHub Packages (hợp đồng 1.22 ghi "Gói 1.22.0", feed hiện chỉ tới 1.21.0 — kiểm ngày 2026-12-06 với `--no-http-cache`) | Giữ phiên bản gói khớp hợp đồng đang dùng | Đẩy gói theo quy trình phát hành như các bản trước | BlueAdmin dùng 1.21.0 (1.22 không đổi API — hợp đồng mục 14); khi có chỉ đổi số ở `Directory.Packages.props` | Chờ |

## B-03 — nhóm endpoint `/admin/v1` cần vào hợp đồng

Mỗi nhóm: các thao tác BlueAdmin cần, theo chức năng ở đặc tả. Các đường dẫn hợp đồng 1.21 **đã nhắc** (nhưng chưa có khuôn đủ hoặc chưa
cho Bearer) ghi kèm.

| Nhóm | Thao tác cần | Đã nhắc trong hợp đồng 1.21 |
|---|---|---|
| Người dùng | Danh sách có giấy phép + trạng thái đăng nhập + lọc "quản trị viên / có-không giấy phép / bị chặn / khách / tài nguyên" (phân trang con trỏ, p95 < 500 ms ở 100 000 người); đặt lại mật khẩu (tự sinh/tự đặt, buộc đổi, gửi thư); chặn/mở đăng nhập; đăng xuất mọi phiên; đặt lại phương thức MFA; đổi tên đăng nhập; bí danh thêm/gỡ; quản lý | `GET /admin/v1/users`, `POST …/users/{id}/disable`, `POST …/users/{id}/aliases`, `PUT …/users/{sub}/manager`, `DELETE …/users/{id}` |
| Người đã xoá | Danh sách (có `restoreUntil`), khôi phục, xoá vĩnh viễn | `user.deleted`/`restoreUntil` (sự kiện) |
| Khách | Danh sách, mời, rà soát, gỡ | `POST /admin/v1/guests/invitations`, `GET /admin/v1/guests`, `POST …/guests/{id}/review` (có khuôn) |
| Tài khoản tài nguyên | Tạo, sửa, chủ sở hữu | `POST /admin/v1/resource-accounts` (có khuôn) |
| Vai trò | B-10 | — |
| Gói và giấy phép | B-11, B-12 | `PUT /admin/v1/platform/tenants/{id}/subscriptions/{sku}` (chỉ nền tảng) |
| Tên miền | Thêm (trả bản ghi TXT xác minh), xác minh, `supportedServices`, đặt mặc định, gỡ (kèm số người/địa chỉ đang dùng) | `POST /admin/v1/domains` (nhận `supportedServices`), `PATCH /admin/v1/domains/{id}` |
| Chính sách | Mật khẩu (hết hạn), MFA mặc định, tự đặt lại mật khẩu, thời hạn phiên/thẻ | `GET|PUT /admin/v1/policies/tokens` (có khuôn) |
| Hồ sơ tổ chức | Tên, địa chỉ, liên hệ kỹ thuật, ngôn ngữ và múi giờ mặc định | `PATCH /admin/v1/tenant { usersMayConsent }` |
| Thương hiệu | Logo, màu, nền | `PUT /admin/v1/branding` (`termsUrl`, `privacyUrl`), `PUT|DELETE /admin/v1/branding/background` |
| Nhật ký | B-13 | — |
| Nền tảng | B-07 | `/admin/v1/platform/tenants`, `…/support-sessions` (có khuôn) |
