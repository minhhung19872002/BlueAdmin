# **BlueAdmin** — TRUNG TÂM QUẢN TRỊ CHUNG CỦA BỘ BLUE (TƯƠNG ĐƯƠNG admin.microsoft.com)

> Đặc tả để Claude Code xây dựng BlueAdmin từ đầu. Đọc hết trước khi viết dòng mã đầu tiên. Làm tuần tự theo mục 12,
> không nhảy phase.
>
> **Mục tiêu chức năng: ngang Microsoft 365 admin center** (admin.microsoft.com) — một cửa vào cho quản trị viên của
> khách hàng: người dùng, nhóm, giấy phép, tên miền, gói dịch vụ, tình trạng dịch vụ, trung tâm thông báo, báo cáo, hỗ trợ,
> cài đặt tổ chức. Sau **mỗi** chức năng làm xong phải đối chiếu với admin.microsoft.com theo mục 3.

---

## 0. VAI TRÒ, BỐI CẢNH, NGUYÊN TẮC

Bạn là kỹ sư chính xây dựng **BlueAdmin**. Bộ Blue gồm các hệ thống đã có, mỗi hệ thống một kho mã riêng:

| Hệ thống | Kho | Vai trò | Tương đương Microsoft |
|---|---|---|---|
| **BlueID** | `minhhung19872002/BlueID` | Đăng nhập, danh bạ, tenant, giấy phép, gói, tên miền, vai trò quản trị, nhật ký đăng nhập | Entra ID + phần nền của M365 admin |
| **BlueMail** | `minhhung19872002/BlueMail` | Thư, lịch, danh bạ cá nhân, hộp thư dùng chung | Exchange Online |
| **BlueChat** | `minhhung19872002/BlueChat` | Chat, nhóm/kênh, cuộc gọi, họp | Teams |
| **BlueDrive** (gồm **BlueSite**) | `minhhung19872002/BlueDrive` | Ổ đĩa cá nhân, không gian chung, site, trang, danh sách | OneDrive + SharePoint |

**BlueAdmin là lớp gộp ở trên**, không thay thế ai:
- **Không giữ dữ liệu nghiệp vụ của hệ thống khác.** Người dùng, nhóm, giấy phép, tên miền nằm ở BlueID; hộp thư nằm ở BlueMail…
  BlueAdmin đọc và ghi **qua API của chủ dữ liệu**. CSDL riêng của BlueAdmin chỉ chứa thứ không ai khác giữ (mục 5).
- **Phần chuyên sâu vẫn ở trang quản trị của từng sản phẩm** (như M365 admin center mở sang Exchange admin center, Teams admin
  center, SharePoint admin center). BlueAdmin gom thao tác thường ngày vào một chỗ và **dẫn sâu** (deep link) sang trang sản phẩm.
- **Không đọc mã hay CSDL của hệ thống khác.** Chỉ dựa vào tài liệu hợp đồng: `docs/05-hop-dong-tich-hop.md` + `docs/11` +
  `docs/12` của BlueID (hợp đồng **1.21**, gói `BlueID.AspNetCore` 1.21.x), và **hợp đồng quản trị sản phẩm** do chính BlueAdmin
  viết (mục 4). Thiếu gì trong hợp đồng → ghi thành yêu cầu gửi chủ hệ thống, **không đoán**, không dịch ngược gói.

**Nguyên tắc không thương lượng:**
1. **Giống admin.microsoft.com về chức năng, không giống về nhận diện**: không chép tên thương hiệu, biểu tượng, màu, bố cục y hệt;
   không đọc mã hay lưu lượng của trang Microsoft.
2. **Máy chủ quyết quyền.** Mọi thao tác kiểm vai trò quản trị ở BlueAdmin **và** hệ thống đích vẫn tự kiểm; ẩn nút ở giao diện
   không phải là chặn.
3. **Một thao tác của quản trị viên = một dòng nhật ký** ở BlueAdmin (ai, tenant nào, làm gì trên đối tượng nào, gọi hệ thống nào,
   kết quả), ngoài nhật ký của hệ thống đích.
4. **Hệ thống đích hỏng thì BlueAdmin vẫn chạy**: thẻ của sản phẩm đó hiện "không lấy được" kèm lý do, phần còn lại vẫn dùng được;
   không bao giờ treo cả trang vì một sản phẩm chậm (thời gian chờ ngắn, gọi song song, đệm ngắn).
5. **Sản phẩm chưa cài đặt phần hợp đồng quản trị** thì thẻ của nó hiện "chưa hỗ trợ" và liên kết sang trang quản trị riêng của nó —
   không giả dữ liệu.
6. **Không stub, không mock trong mã bàn giao, không TODO.** Không làm được (thiếu API ở hệ thống đích) thì **ghi yêu cầu** (`B-…`/`P-…`),
   đánh dấu chức năng `Chờ BlueID`/`Chờ sản phẩm` ở bảng đối chiếu và **làm tiếp phần khác — không dừng chờ**.
7. **Quốc tế**: tiếng Anh (gốc) + tiếng Việt, RTL, ngày giờ theo múi giờ người dùng, lỗi có `code` ổn định, WCAG 2.1 AA.

### 0.1. Định danh
| Hạng mục | Giá trị |
|---|---|
| Tên | **BlueAdmin** (Blue admin center) |
| Solution | `BlueAdmin.slnx`, namespace `BlueAdmin.*` |
| Compose project | `blueadmin`; CSDL `blueadmin`; biến môi trường tiền tố `BA_` |
| Tài nguyên BlueID của BlueAdmin | Theo hợp đồng mục 3.1 (đăng ký sản phẩm mới là thay đổi hợp đồng của BlueID — Phase 0 gửi yêu cầu) |
| Dev | Chạy cùng BlueID dev (`https://id.blue.test:54443`, docs/12 của BlueID); tenant mẫu `bluemail.test`, `acme.test` |

---

## 1. STACK

| Thành phần | Công nghệ |
|---|---|
| Máy chủ | **.NET 10**, ASP.NET Core, mô hình **BFF** (máy chủ giữ thẻ, trình duyệt chỉ có cookie `__Host-` HttpOnly SameSite=Lax), MediatR 12.5.0 |
| Đăng nhập, gọi BlueID | `BlueID.AspNetCore` 1.21.x từ GitHub Packages (docs/11 mục 6 của BlueID; token đọc gói trong biến `GITHUB_PACKAGES_TOKEN`, CI dùng secret `BLUEID_PACKAGES_TOKEN`) |
| CSDL riêng | **PostgreSQL 16** (chỉ dữ liệu ở mục 5) |
| Đệm | **Valkey** (đệm ngắn kết quả gọi hệ thống khác, khoá chống chạy trùng) |
| Việc nền | Hangfire (dò tình trạng dịch vụ, thư tóm tắt trung tâm thông báo, báo cáo định kỳ) |
| Giao diện | **React 18 + TypeScript + Vite + Ant Design 5**, TanStack Query, react-i18next |
| Kiểm thử | xUnit, FluentAssertions 7.2.0, Testcontainers, **BlueID giả đúng hợp đồng + sản phẩm giả đúng hợp đồng quản trị** (chỉ trong tests), Vitest, Playwright |
| Triển khai | Docker Compose, Caddy |

---

## 2. KIẾN TRÚC

```
 Trình duyệt quản trị viên ──cookie──► BlueAdmin.Web (React) ─► BlueAdmin.Api (BFF, .NET)
                                                                   │  giữ thẻ BlueID của phiên
                                   ┌───────────────────────────────┼────────────────────────────────┐
                                   ▼                               ▼                                ▼
                         BlueID /admin/v1, /directory/v1   Hợp đồng quản trị sản phẩm        CSDL BlueAdmin
                         (người dùng, nhóm, giấy phép,     (mục 4) của BlueMail, BlueChat,   (tình trạng dịch vụ,
                         gói, tên miền, vai trò, nhật ký)  BlueDrive/BlueSite                trung tâm thông báo,
                                                                                             hỗ trợ, nhật ký riêng)
```

- Gọi hệ thống khác **thay mặt quản trị viên** (thẻ có danh tính của người đó, hệ thống đích kiểm quyền của chính người đó) —
  không dùng một tài khoản dịch vụ toàn quyền để làm thay. Thẻ cho từng tài nguyên lấy theo hợp đồng BlueID (refresh token với
  `resource` khác, hoặc Token Exchange). Thiếu cách hợp lệ → yêu cầu gửi BlueID (Phase 0).
- Việc chạy nền không có người (dò tình trạng, báo cáo định kỳ) dùng thẻ ứng dụng (client credentials) với phạm vi chỉ đọc.
- Một trang gọi nhiều hệ thống: gọi **song song**, mỗi lời gọi có thời gian chờ và đệm riêng; hỏng một nguồn không làm hỏng trang.

---

## 3. QUY TRÌNH ĐỐI CHIẾU VỚI admin.microsoft.com (BẮT BUỘC SAU MỖI CHỨC NĂNG)

Duy trì `docs/doi-chieu-m365-admin.md`, mỗi chức năng ở mục 6–7 một mã `A-xxx`:

| Mã | Chức năng | Hành vi của M365 admin center | Nguồn (URL + ngày đọc) | BlueAdmin | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|

Trạng thái: `Chưa làm` / `Đang làm` / `Xong` / `Khác có chủ ý` (lý do) / `Ngoài phạm vi` (mục 10) / `Chờ sản phẩm` (hệ thống đích
chưa có API, ghi mã yêu cầu).

Trước khi đánh dấu `Xong`:
1. Đọc tài liệu chính thức của Microsoft về đúng chức năng (learn.microsoft.com/microsoft-365/admin…), ghi URL và ngày đọc. Không
   dựa vào trí nhớ.
2. Liệt kê mọi bước, tuỳ chọn, vai trò được làm, giới hạn, thông báo sinh ra; so từng dòng với BlueAdmin.
3. **Xem trên admin center thật — CHỈ XEM.** Tenant Microsoft 365 của công ty là tenant **thật** đang dùng: tuyệt đối không bấm lưu,
   không tạo/sửa/xoá gì trên đó. Muốn thử thao tác ghi thì chỉ làm trên **tenant thử nghiệm riêng** nếu chủ sản phẩm cung cấp. Dùng
   trình duyệt đã đăng nhập sẵn trên máy chủ sản phẩm (điều khiển máy tính hoặc Chrome); ảnh chụp đưa vào kho phải cắt bỏ mọi tên,
   email, dữ liệu của công ty. Không xem được → "chỉ đối chiếu theo tài liệu", không đoán.
4. Viết phép thử chấp nhận cho các hành vi đã liệt kê, xanh rồi mới `Xong`.

---

## 4. HỢP ĐỒNG QUẢN TRỊ SẢN PHẨM (BlueAdmin viết, các sản phẩm cài đặt)

BlueAdmin **không được biết chi tiết nội bộ** từng sản phẩm. Thay vào đó viết `docs/05-hop-dong-quan-tri.md` (có phiên bản, không
đổi kiểu phá vỡ trong cùng bản lớn — cùng quy tắc như hợp đồng BlueID) mô tả các endpoint **mỗi sản phẩm** phải có dưới tài nguyên
của nó, xác thực bằng thẻ BlueID thay mặt quản trị viên (sản phẩm kiểm vai trò quản trị của nó):

| Endpoint | Dùng cho |
|---|---|
| `GET /blueadmin/v1/summary` | Thẻ ở trang chủ: con số chính, cảnh báo, việc cần làm (danh sách mục có mã, mức độ, liên kết sâu) |
| `GET /blueadmin/v1/health` | Tình trạng từng thành phần (bình thường / suy giảm / gián đoạn), dùng cho trang Tình trạng dịch vụ |
| `GET /blueadmin/v1/users/{sub}/card` + `PATCH` | Thẻ của sản phẩm trong chi tiết một người: **bộ mô tả trường** (khoá, kiểu, nhãn theo mã dịch, giá trị, có sửa được không, ràng buộc) — BlueAdmin vẽ theo mô tả, không viết riêng cho từng sản phẩm; kèm liên kết sâu sang trang sản phẩm |
| `POST /blueadmin/v1/users/{sub}/offboarding` | Các bước nghỉ việc do sản phẩm cung cấp (khai trước bằng mô tả: ví dụ BlueMail "chuyển hộp thư thành hộp thư dùng chung", "chuyển tiếp thư"; BlueDrive "chuyển quyền sở hữu tệp cho …") |
| `GET /blueadmin/v1/domains/{domain}/records` | Bản ghi DNS sản phẩm cần cho một tên miền + kết quả kiểm từng bản ghi |
| `GET /blueadmin/v1/reports` và `/reports/{name}?period=D7\|D30\|D90\|D180` | Danh sách báo cáo sử dụng và số liệu (khuôn chung: cột có mã dịch, dòng theo ngày hoặc theo người); xuất CSV |
| `GET /blueadmin/v1/settings` + `PATCH` | Cài đặt cấp tổ chức của sản phẩm theo cùng bộ mô tả trường |
| `GET /blueadmin/v1/audit?from&to&…` | Bản ghi nhật ký theo khuôn chung (thời điểm, người làm, thao tác, đối tượng, kết quả, IP) cho trang tìm nhật ký gộp |
| `GET /blueadmin/v1/links` | Liên kết sâu (trang quản trị sản phẩm, trang cài đặt người dùng…) |

- **Trả lời có phiên bản hợp đồng**; BlueAdmin đọc được bản cũ hơn trong cùng bản lớn. Sản phẩm không có endpoint (404) → thẻ "chưa hỗ trợ".
- Phase 0 viết bản 1.0, có **sản phẩm giả trong tests** cài đặt đúng hợp đồng để kiểm BlueAdmin, và gửi mỗi sản phẩm một danh sách yêu
  cầu (`P-MAIL-…`, `P-CHAT-…`, `P-DRIVE-…`) để họ cài đặt. Khi sản phẩm cài xong, chạy phép thử hợp đồng với sản phẩm thật.
- Yêu cầu tới **BlueID** (mã `B-…`): đăng ký BlueAdmin là sản phẩm/ứng dụng; quản trị viên ủy quyền cho BlueAdmin gọi `/admin/v1` và
  `/directory/v1` **thay mặt mình** (phạm vi quản trị theo vai trò); BlueAdmin xin được thẻ cho tài nguyên của từng sản phẩm. Chưa có thì
  mã gọi đúng hợp đồng đã ghi vẫn được viết (khi hợp đồng đã có khuôn), phần chưa có khuôn thì ghi rõ `Chờ BlueID`, làm tiếp phase sau.

---

## 5. DỮ LIỆU RIÊNG CỦA BLUEADMIN (PostgreSQL)

Mọi bảng: `id uuid`, `tenant_id` (null = cấp nền tảng), `created_at`, `created_by`, `updated_at`, `deleted_at`.
```
health.incidents        -- service(MAIL|CHAT|DRIVE|SITE|ID|ADMIN), title, status(INVESTIGATING|SERVICE_DEGRADED|SERVICE_INTERRUPTED|
                        -- RESTORING|RESOLVED|POST_INCIDENT_REPORT), classification(INCIDENT|ADVISORY), impact, start_at, end_at,
                        -- affected_tenants(jsonb|null = mọi tenant), updates(jsonb: thời điểm, nội dung đa ngôn ngữ), auto_detected
health.probe_results    -- service, component, checked_at, status, latency_ms   (giữ ngắn hạn)
messages.posts          -- title, body (đa ngôn ngữ), category(PLAN_FOR_CHANGE|STAY_INFORMED|PREVENT_OR_FIX), services(jsonb),
                        -- tags(jsonb: MAJOR_UPDATE, ADMIN_IMPACT, USER_IMPACT, DATA_PRIVACY, FEATURE_UPDATE, RETIREMENT),
                        -- act_by, published_at, audience(jsonb|null)
messages.reads          -- post_id, user_sub, read_at, archived, favorite     UNIQUE(post_id, user_sub)
messages.digest_prefs   -- user_sub, frequency(NONE|DAILY|WEEKLY), services(jsonb), extra_emails(jsonb)
support.requests        -- tenant_id, number (duy nhất), title, description, service, severity(A|B|C), contact(jsonb),
                        -- status(NEW|IN_PROGRESS|WAITING_CUSTOMER|RESOLVED|CLOSED), assigned_to, attachments(jsonb)
support.messages        -- request_id, author_sub, author_side(CUSTOMER|OPERATOR), body, created_at
prefs.user_prefs        -- user_sub, home_layout(jsonb), pinned_nav(jsonb), simplified_view, locale, time_zone
prefs.org_prefs         -- tenant_id, launcher_tiles(jsonb), report_privacy(jsonb: ẩn tên người trong báo cáo)
audit.admin_actions     -- append-only, chuỗi băm: actor_sub, tenant_id, action, target, downstream(system, request_id, status), result
```
Không có bảng người dùng, nhóm, giấy phép, tên miền, hộp thư… (đọc từ chủ dữ liệu).

---

## 6. CHỨC NĂNG CHO QUẢN TRỊ VIÊN CỦA KHÁCH

Bố cục: thanh trên (logo tổ chức, ô tìm kiếm quản trị, chuông thông báo, trợ giúp, hồ sơ); điều hướng trái (thu gọn được, ghim mục hay
dùng, **chế độ rút gọn** cho tổ chức nhỏ và **chế độ đầy đủ**); vùng nội dung. Chạy từ 1366×768; dùng được trên 375×812.

### 6.1. Trang chủ
- Thẻ có thể sắp xếp/ẩn/thêm: Người dùng (thêm, đặt lại mật khẩu nhanh), Gói và giấy phép (dùng/còn), Tên miền (trạng thái cài đặt),
  Tình trạng dịch vụ, Trung tâm thông báo (bài mới), Việc nên làm (cảnh báo gộp từ `summary` của các sản phẩm và BlueID: chưa bật MFA
  cho quản trị viên, tên miền thiếu bản ghi, giấy phép sắp hết…), Yêu cầu hỗ trợ, Hướng dẫn cài đặt.
- Ô tìm kiếm quản trị: tìm người dùng, nhóm, thiết lập, trang (lệnh nhanh kiểu "đặt lại mật khẩu cho …").

### 6.2. Người dùng
1. **Người dùng đang hoạt động**: danh sách (tên, tên đăng nhập, giấy phép, trạng thái đăng nhập), lọc (quản trị viên, có/không giấy
   phép, bị chặn, khách, tài khoản tài nguyên…), cột tuỳ chọn, xuất CSV, phân trang bằng con trỏ, thao tác hàng loạt (gán/gỡ giấy phép,
   đặt lại mật khẩu, chặn đăng nhập, xoá).
2. **Thêm người dùng** (trình hướng dẫn): thông tin cơ bản (tên, tên đăng nhập + tên miền đã xác minh, mật khẩu tự sinh hay tự đặt, buộc
   đổi lần đầu, gửi mật khẩu qua thư) → **giấy phép sản phẩm** (chọn gói, thấy ghế còn) → vai trò quản trị, hồ sơ (chức danh, phòng ban,
   quản lý, đơn vị) → xem lại → xong (hiện thông tin đăng nhập một lần). Người dùng có giấy phép thì **mọi sản phẩm tự khởi tạo** qua sự
   kiện của BlueID; trang xong hiện tình trạng khởi tạo ở từng sản phẩm.
3. **Thêm nhiều người** bằng CSV (mẫu tải về, kiểm từng dòng, bảng lỗi sửa tại chỗ, chạy nền, kết quả tải về).
4. **Chi tiết một người** (khung bên): Tài khoản (hồ sơ, nhóm, vai trò, quản lý, trạng thái, **đặt lại mật khẩu**, **chặn/mở đăng nhập**,
   **đăng xuất mọi phiên**, đặt lại phương thức MFA, đổi tên đăng nhập, bí danh); Giấy phép và ứng dụng; **thẻ của từng sản phẩm** theo hợp
   đồng quản trị (Thư, Chat, Drive/Site); Hoạt động đăng nhập gần đây.
5. **Người dùng đã xoá**: khôi phục trong thời hạn của BlueID, xoá vĩnh viễn (xác nhận hai bước).
6. **Khách**: danh sách, mời, gỡ.
7. **Trình hướng dẫn cho người nghỉ việc**: chặn đăng nhập, đăng xuất mọi nơi, gỡ khỏi nhóm, gỡ giấy phép, và các bước sản phẩm khai
   (chuyển hộp thư thành dùng chung, chuyển tiếp thư cho quản lý, chuyển quyền tệp…), xem trước trước khi chạy, chạy nền, báo kết quả
   từng bước.

### 6.3. Nhóm và tài nguyên
- Nhóm đang hoạt động: nhóm bảo mật, nhóm thư/phân phối, nhóm bảo mật có thư, nhóm động; tạo (trình hướng dẫn), sửa, thành viên, chủ sở
  hữu, xoá/khôi phục.
- **Hộp thư dùng chung, phòng, thiết bị** (tài khoản tài nguyên của BlueID): tạo, sửa, người quản lý; phần quyền truy cập hộp thư lấy từ
  thẻ của BlueMail.

### 6.4. Vai trò
- Danh sách vai trò quản trị (của BlueID và do sản phẩm đăng ký) kèm mô tả quyền; gán/gỡ cho người hoặc nhóm; phạm vi theo đơn vị tổ chức
  (tương đương administrative units); xem "ai đang là quản trị viên toàn cục"; cảnh báo khi còn quá ít hoặc quá nhiều quản trị viên toàn cục.

### 6.5. Gói dịch vụ và giấy phép
- **Sản phẩm của bạn**: các gói đang có, ghế đã dùng/đã mua, ngày gia hạn/hết hạn, trạng thái dùng thử.
- **Giấy phép**: theo từng SKU, danh sách người được gán, gán/gỡ hàng loạt; gán theo nhóm.
- **Yêu cầu mua thêm/gia hạn**: gửi yêu cầu tới người điều hành nền tảng (thành yêu cầu hỗ trợ loại thương mại). Thanh toán trực tuyến và
  hoá đơn: **ngoài phạm vi** bản này (mục 10).

### 6.6. Thiết lập
- **Tên miền**: thêm tên miền (trình hướng dẫn) → xác minh quyền sở hữu (TXT của BlueID) → **chọn dịch vụ** dùng tên miền (theo
  `supportedServices` của BlueID) → hiện **đủ bản ghi DNS của mọi sản phẩm đã chọn** gộp một bảng (gọi `domains/{domain}/records` của
  từng sản phẩm) → nút **Kiểm tra** từng bản ghi → đặt tên miền mặc định; gỡ tên miền (cảnh báo người dùng/địa chỉ đang dùng).
- **Hướng dẫn cài đặt** theo bước cho tổ chức mới (thêm tên miền, thêm người, chuyển thư cũ sang — dẫn sang công cụ nhập của BlueMail).

### 6.7. Cài đặt
- **Dịch vụ**: danh sách sản phẩm, mỗi cái mở cài đặt cấp tổ chức theo bộ mô tả trường (hợp đồng quản trị), kèm liên kết sang trang quản
  trị riêng.
- **Bảo mật và quyền riêng tư**: chính sách mật khẩu, MFA mặc định, tự đặt lại mật khẩu, thời hạn phiên, chia sẻ ra ngoài — đọc/ghi qua
  BlueID và sản phẩm; liên kết sang chính sách truy cập có điều kiện ở cổng BlueID.
- **Hồ sơ tổ chức**: tên, địa chỉ, liên hệ kỹ thuật, ngôn ngữ và múi giờ mặc định, **thương hiệu** (logo, màu — ghi vào BlueID và sản phẩm
  nào có), **ô ứng dụng tuỳ chỉnh** trong trình chuyển ứng dụng, quyền riêng tư của báo cáo (ẩn tên người).

### 6.8. Tình trạng dịch vụ và trung tâm thông báo
- **Tình trạng dịch vụ**: mỗi sản phẩm một dòng (bình thường / có tư vấn / có sự cố), sự cố đang mở và lịch sử 30 ngày, chi tiết sự cố với
  dòng thời gian cập nhật; kết hợp **sự cố do người điều hành đăng** và **dò tự động** (`/health` và `blueadmin/v1/health` của các sản
  phẩm); đăng ký nhận thư khi có sự cố.
- **Trung tâm thông báo**: bài theo danh mục và thẻ, lọc theo dịch vụ, đánh dấu đã đọc, lưu trữ, yêu thích, chia sẻ cho người khác, thư
  tóm tắt hằng ngày/tuần, "hành động trước ngày".

### 6.9. Báo cáo
- **Báo cáo sử dụng** gộp: người dùng hoạt động theo sản phẩm, hoạt động thư, chat và họp, dung lượng theo người/site; khoảng 7/30/90/180
  ngày; bảng + biểu đồ; xuất CSV; ẩn tên người theo cài đặt quyền riêng tư; lấy từ `reports` của từng sản phẩm và báo cáo của BlueID.
- **Tìm nhật ký kiểm toán gộp** (Phase 8): một ô tìm trên nhật ký của BlueID + các sản phẩm + BlueAdmin, lọc theo thời gian/người/thao
  tác/dịch vụ, xuất CSV.

### 6.10. Hỗ trợ
- Tạo yêu cầu hỗ trợ (dịch vụ, mức độ, mô tả, tệp đính kèm, người liên hệ), xem và trả lời trong luồng, đóng; gợi ý bài hướng dẫn liên quan
  trước khi gửi.

### 6.11. Trung tâm quản trị chuyên sâu
- Danh sách liên kết sang cổng quản trị BlueID, BlueMail, BlueChat, BlueSite/BlueDrive (lấy từ `links` của sản phẩm); chỉ hiện cái mà
  người đăng nhập có vai trò.

---

## 7. CHỨC NĂNG CHO NGƯỜI ĐIỀU HÀNH NỀN TẢNG
(Cùng ứng dụng, vùng riêng, chỉ người có vai trò điều hành nền tảng của BlueID.)
- **Bàn hỗ trợ**: hàng đợi yêu cầu của mọi tenant, gán người xử lý, trả lời, mức ưu tiên, thời hạn phản hồi theo mức độ; mở **phiên hỗ trợ**
  của BlueID (có lý do, có thời hạn — đã có trong hợp đồng BlueID) từ một yêu cầu.
- **Soạn sự cố và bài thông báo** (đa ngôn ngữ, chọn tenant bị ảnh hưởng hoặc tất cả, lịch đăng).
- **Tổng quan nền tảng**: sức khoẻ các dịch vụ, số tenant, yêu cầu mua thêm — quản lý tenant và gói vẫn ở trang nền tảng của BlueID (liên
  kết sang), không làm lại.

---

## 8. YÊU CẦU PHI CHỨC NĂNG
- Trang chủ hiện khung trong < 1 s; mỗi thẻ tự tải, nguồn chậm không chặn thẻ khác (thời gian chờ mặc định 3 s mỗi lời gọi).
- Danh sách người dùng p95 < 500 ms với tenant 100.000 người (phân trang ở BlueID, BlueAdmin không tải hết).
- Bảo mật: BFF, cookie `__Host-`, chống CSRF mọi yêu cầu ghi, CSP chặt, thao tác nguy hiểm (xoá vĩnh viễn, gỡ quản trị viên toàn cục cuối)
  xác nhận hai bước; phiên quản trị có thời hạn ngắn và bắt đăng nhập lại khi làm thao tác nhạy cảm (`max_age`/`acr` theo hợp đồng BlueID).
- Mọi thao tác ghi đi qua **một** dịch vụ gọi hệ thống đích (`IDownstream`), tự ghi `audit.admin_actions` kể cả khi hỏng.
- Phép thử quét: mọi endpoint có quyền khai rõ; không chuỗi hiển thị nào ngoài tệp dịch; không màu viết thẳng.

## 9. KIỂM THỬ
- Phép thử đỏ trước, xanh sau cho mọi lỗi.
- **BlueID giả** đúng hợp đồng 1.21 (thẻ, `/admin/v1`, `/directory/v1`, sự kiện) và **sản phẩm giả** đúng hợp đồng quản trị, chạy trong
  integration tests: thêm người → gán giấy phép → các sản phẩm giả nhận khởi tạo; sản phẩm giả trả 500/chậm/404 → trang vẫn chạy và hiện
  đúng thông báo.
- **Phép thử hợp đồng** với sản phẩm thật khi họ cài xong (chạy với BlueID dev và sản phẩm dev).
- Quyền: quản trị viên người dùng không gán được vai trò toàn cục; người không có vai trò bị từ chối ở BlueAdmin **và** ở hệ thống đích; quản
  trị viên tenant A không thấy gì của tenant B.
- E2E Playwright với BlueID dev thật: đăng nhập, thêm người có giấy phép, đặt lại mật khẩu, chặn đăng nhập, thêm tên miền, trình hướng dẫn nghỉ
  việc; 1366×768 và 375×812; tiếng Anh/tiếng Việt.
- Phép thử chấp nhận theo bảng đối chiếu (mỗi dòng `Xong` trỏ tới phép thử).

## 10. NGOÀI PHẠM VI BẢN NÀY
Quản lý thiết bị (Intune), cập nhật Windows, Copilot/AI, Viva, Microsoft Store, thanh toán trực tuyến và hoá đơn (để một sản phẩm bán hàng
riêng sau này), quản trị uỷ quyền cho đối tác/đại lý (GDAP), dòng lệnh kiểu PowerShell, ứng dụng di động quản trị. Không viết interface hay
bảng chờ sẵn cho những thứ này.

## 11. QUY ƯỚC CODE
- `Application/Features/<Tên>/`; không logic nghiệp vụ trong Controller; lời gọi hệ thống khác chỉ qua `Integrations/<HệThống>` dùng gói
  BlueID và máy khách hợp đồng quản trị.
- Frontend `web/src/modules/{home,users,groups,roles,billing,setup,settings,health,messages,reports,support,operator}`.
- Commit `phase-N: …`, push `main` khi mọi phép thử xanh; cập nhật `README.md`, `CLAUDE.md`, `docs/`, bảng đối chiếu.

## 12. THỨ TỰ THỰC HIỆN

| Phase | Nội dung | Nghiệm thu |
|---|---|---|
| **0** | Đọc hợp đồng BlueID 1.21 + docs/11, docs/12; viết `docs/05-hop-dong-quan-tri.md` 1.0; danh sách yêu cầu `B-…` cho BlueID và `P-…` cho từng sản phẩm; khung bảng đối chiếu `A-xxx`; kiểm xem được admin.microsoft.com (chỉ xem) | Hợp đồng quản trị và các yêu cầu đã viết, commit, đẩy lên kho; chủ sản phẩm duyệt **song song** (không chặn Phase 1) — góp ý sau đó sửa bằng bản MINOR |
| **1** | Nền móng: BFF đăng nhập BlueID, điều hướng theo vai trò, bố cục, đa ngôn ngữ, nhật ký thao tác, lớp gọi hệ thống khác có thời gian chờ/đệm, BlueID giả và sản phẩm giả trong tests | Đăng nhập, thấy đúng mục theo vai trò |
| **2** | Người dùng (6.2 bước 1–6) | Thêm người có giấy phép từ đầu tới cuối với BlueID dev |
| **3** | Nhóm và tài nguyên, vai trò (6.3, 6.4) | |
| **4** | Gói và giấy phép, tên miền gộp DNS, hướng dẫn cài đặt (6.5, 6.6) | |
| **5** | Thẻ sản phẩm trong chi tiết người, trình hướng dẫn nghỉ việc, cài đặt dịch vụ (6.2 bước 4, 7; 6.7) — với sản phẩm đã cài hợp đồng quản trị | |
| **6** | Tình trạng dịch vụ, trung tâm thông báo, hỗ trợ (6.8, 6.10, mục 7) | |
| **7** | Báo cáo sử dụng, trang chủ đầy đủ, tìm kiếm quản trị (6.1, 6.9) | |
| **8** | Tìm nhật ký kiểm toán gộp, việc nên làm, liên kết trung tâm chuyên sâu (6.9, 6.11) | |
| **9** | Hoàn thiện: hiệu năng, truy cập, rà bảo mật, Docker production, tài liệu, rà bảng đối chiếu lần cuối | `docker compose up -d` chạy với BlueID |

## 13. BÀI HỌC — ĐỪNG LẶP LẠI
1. Ẩn ở giao diện không phải là chặn — quyền kiểm ở máy chủ, và hệ thống đích kiểm lại.
2. Không đoán hợp đồng, không dịch ngược gói — thiếu thì gửi yêu cầu.
3. Một nguồn hỏng không được làm hỏng cả trang.
4. "Đã gửi lệnh" chưa phải "đã có tác dụng": sau khi gán giấy phép, kiểm tình trạng khởi tạo ở từng sản phẩm rồi mới báo xong.
5. Bộ đếm và danh sách phải từ cùng một nguồn (số ghế đã dùng lấy từ BlueID, không tự đếm).
6. Công tắc lưu mà không ai đọc là công tắc chết — mọi cài đặt có chỗ đọc ở hệ thống đích.
7. Giờ hiện cho người dùng là giờ của người dùng.
8. Không thao tác ghi trên tenant Microsoft 365 thật của công ty khi đối chiếu.

## 14. LƯU Ý CUỐI
1. **Không stub.** Không làm được thì ghi yêu cầu, đánh dấu ở bảng đối chiếu và làm tiếp — **làm liên tục tới hết Phase 9, không dừng chờ duyệt**.
2. **BlueAdmin là lớp gộp, không phải chủ dữ liệu.**
3. **Giống admin.microsoft.com ở chức năng, khác ở nhận diện.**
4. Mỗi phase xong: đối chiếu với tài liệu này và `docs/doi-chieu-m365-admin.md`.
