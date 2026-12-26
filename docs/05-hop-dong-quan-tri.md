# 05 — Hợp đồng quản trị sản phẩm (BlueAdmin admin contract)

**Phiên bản hợp đồng: 1.0** · Ngày: 2026-12-06 · Trạng thái: **chờ chủ sản phẩm duyệt** (Phase 0)

BlueAdmin (trung tâm quản trị chung của bộ Blue) **không biết chi tiết nội bộ** của từng sản phẩm. Tài liệu này là **thứ duy nhất**
một sản phẩm (BlueMail, BlueChat, BlueDrive/BlueSite, sản phẩm Blue sau này) cần đọc để BlueAdmin hiện và điều khiển được phần quản
trị thường ngày của sản phẩm đó. BlueAdmin không đọc mã hay CSDL của sản phẩm; sản phẩm không đọc mã của BlueAdmin.

Từ khoá **PHẢI / KHÔNG ĐƯỢC / NÊN / CÓ THỂ** hiểu theo RFC 2119. Danh tính, thẻ, tenant theo **hợp đồng BlueID 1.21**
(`docs/05-hop-dong-tich-hop.md` của BlueID, gọi tắt "hợp đồng BlueID").

---

## 1. Chính sách phiên bản

Giống hợp đồng BlueID mục 1:

| Thứ | Phiên bản | Được thay đổi trong cùng bản lớn |
|---|---|---|
| Hợp đồng này | `MAJOR.MINOR` ở đầu tài liệu | MINOR: chỉ **thêm** (endpoint, trường, giá trị enum, loại trường, mã lỗi) |
| Đường dẫn | `/blueadmin/v1/…` | Thêm trường, thêm tham số tuỳ chọn, thêm giá trị enum |

1. Mọi trả lời của sản phẩm (kể cả lỗi) **PHẢI** mang tiêu đề `BlueAdmin-Contract: <MAJOR.MINOR>` — bản hợp đồng sản phẩm đã cài.
2. BlueAdmin đọc được **mọi bản cùng MAJOR** (cũ hơn hoặc mới hơn bản BlueAdmin biết): bỏ qua trường lạ, coi giá trị enum lạ là
   "khác". Khác MAJOR → BlueAdmin hiện thẻ "không tương thích (hợp đồng x.y)" và liên kết sang trang quản trị riêng của sản phẩm.
3. Hai bên **PHẢI** bỏ qua trường JSON, tiêu đề, giá trị enum mình không biết; **KHÔNG ĐƯỢC** dựa vào thứ tự trường, độ dài mã,
   độ dài con trỏ.
4. Mã người dùng là `sub` của BlueID — **chuỗi mờ**, so nguyên chuỗi (hợp đồng BlueID mục 1 quy tắc 4).
5. Thay đổi phá vỡ chỉ ở MAJOR mới, chạy song song bản cũ ≥ 12 tháng, bản cũ trả `Deprecation`/`Sunset`.

Lịch sử: mục 13.

---

## 2. Địa chỉ, xác thực, quyền

### 2.1. Địa chỉ

Mỗi sản phẩm phục vụ hợp đồng dưới **địa chỉ API công khai** của mình (thường trùng `identifier` tài nguyên ở BlueID):
`{baseUrl}/blueadmin/v1/…`. Người vận hành BlueAdmin khai cho mỗi sản phẩm: `baseUrl`, `resource` (identifier BlueID),
`adminCenterUrl` (trang quản trị riêng, dùng khi sản phẩm chưa cài hợp đồng). Dev:

| Sản phẩm | `key` | `resource` (BlueID) | `baseUrl` dev |
|---|---|---|---|
| BlueMail | `MAIL` | `https://api.mail.blue.test` | do sản phẩm báo (vd. `http://localhost:5100`) |
| BlueChat | `CHAT` | `https://api.chat.blue.test` | do sản phẩm báo |
| BlueDrive + BlueSite | `DRIVE` (thẻ Site trong cùng trả lời, mục 3.2) | `https://api.drive.blue.test` | do sản phẩm báo |

### 2.2. Xác thực

| Loại lời gọi | Thẻ | Dùng cho |
|---|---|---|
| **Thay mặt quản trị viên** (mặc định) | Access token BlueID, `idtyp = user`, `aud` = `resource` của sản phẩm, phạm vi **`<sp>.admin`** (`mail.admin`, `chat.admin`, `drive.admin`), `act` **không** có (BlueAdmin lấy thẻ bằng refresh token của chính phiên quản trị viên với `resource` khác — hợp đồng BlueID 3.2 — xem yêu cầu B-04) | Mọi endpoint |
| **Ứng dụng BlueAdmin, chỉ đọc** | Access token client credentials của ứng dụng `blueadmin`, `idtyp = app`, `aud` = `resource`, `roles` chứa **`AdminCenter.Read`**, `tid` = tenant cần đọc (tham số `tenant`, xem B-06) | Chỉ `GET /health`, `GET /summary`, `GET /reports…` (việc nền: dò tình trạng, báo cáo định kỳ) |

Sản phẩm **PHẢI** kiểm thẻ đúng hợp đồng BlueID 5.2 (gói `BlueID.AspNetCore` làm sẵn) và từ chối thẻ có phạm vi/vai trò khác:
`401` (không/sai thẻ), `403 insufficient_scope`.

### 2.3. Quyền — sản phẩm tự quyết

BlueAdmin kiểm vai trò quản trị ở phía mình, nhưng **sản phẩm PHẢI kiểm lại** (ẩn ở BlueAdmin không phải là chặn):

- Thẻ thay mặt người: người đó phải có vai trò quản trị **của sản phẩm** (`roles` chứa `Mail.Admin` / `Chat.Admin` / `Drive.Admin`
  hoặc `Site.Admin` cho phần BlueSite) **hoặc** là quản trị viên toàn cục của tenant (claim vai trò quản trị BlueID — xem B-05; khi
  BlueID chưa phát claim đó, chỉ vai trò của sản phẩm được tính). Không đủ → `403 forbidden`.
- Vai trò chỉ đọc (vd. `Mail.ComplianceReader` cho `GET /audit`) do sản phẩm quyết và ghi trong tài liệu của sản phẩm.
- Dữ liệu luôn trong tenant `tid` của thẻ. Một đối tượng của tenant khác **PHẢI** trả `404` như không tồn tại.
- Phiên hỗ trợ của người điều hành (thẻ có `act.bid_support = true`, hợp đồng BlueID 5.3): sản phẩm **CÓ THỂ** từ chối thao tác ghi
  (`403 support_session_read_only`).

### 2.4. Thời gian và giới hạn

- BlueAdmin chờ mỗi lời gọi tối đa **3 giây** (đọc) / **10 giây** (ghi); quá giờ = "không lấy được". Sản phẩm **NÊN** trả `GET` trong
  < 1 s (p95).
- Việc dài (nghỉ việc chuyển dữ liệu…) **PHẢI** trả `202 Accepted` + một **thao tác** (mục 8) thay vì giữ kết nối.
- `429 rate_limited` kèm `Retry-After`.

---

### 2.5. Chiều ngược lại: ô ứng dụng tuỳ chỉnh — sản phẩm gọi BlueAdmin (thêm 2026-12-13, tuỳ chọn)

Quản trị viên đặt tối đa 24 ô ứng dụng của tổ chức (Cài đặt › Hồ sơ tổ chức). Sản phẩm có trình chuyển ứng dụng NÊN hiện chúng cho
thành viên (P-MAIL-18, P-CHAT-15, P-DRIVE-15, P-OFFICE-14).

- Thẻ: máy chủ sản phẩm đổi thẻ của người đang đăng nhập (Token Exchange bằng ứng dụng first-party của sản phẩm) lấy thẻ cho
  `BID_RESOURCE_ADMIN` với phạm vi `launcher.read` — hợp đồng BlueID **1.38**, mục 3.5 "Ô ứng dụng tuỳ chỉnh". Khách không có thẻ này
  (`invalid_grant`): sản phẩm không hiện mục.
- `GET {BlueAdmin}/api/launcher/tiles` với `Authorization: Bearer <thẻ>` →
  `200 { "items": [{ "id", "name", "url", "description", "iconUrl" }] }` — ô của `tid` trong thẻ, theo thứ tự quản trị viên đặt;
  `url`/`iconUrl` luôn https, `description`/`iconUrl` có thể `null`; `Cache-Control: private, max-age=3600`.
- Không có thẻ hoặc thẻ không hợp lệ → `401 unauthenticated`; thẻ cho BlueAdmin nhưng không có `launcher.read`, hoặc của khách →
  `403 forbidden`. Thẻ `launcher.read` không mở endpoint quản trị nào khác của BlueAdmin.
- BlueAdmin không trả lời → sản phẩm ẩn mục, không chặn trình chuyển ứng dụng; đệm phía sản phẩm tối đa 1 giờ.

### 2.6. Chiều ngược lại: thông điệp của tổ chức — sản phẩm gọi BlueAdmin (thêm 2026-12-24, tuỳ chọn)

Quản trị viên soạn thông điệp ngắn cho người trong tổ chức (Báo cáo › Thông điệp của tổ chức), được duyệt rồi mới hiện. Sản phẩm hiện chúng
cho người đang đăng nhập (P-MAIL-25, P-CHAT-18, P-DRIVE-16, P-OFFICE-17).

- Thẻ: **cùng thẻ với mục 2.5** (Token Exchange, phạm vi `launcher.read`, khách không có). Không cần phạm vi mới ở BlueID.
- `GET {BlueAdmin}/api/launcher/messages?product=MAIL|CHAT|DRIVE|OFFICE&locale=vi|en` →
  `200 { "items": [{ "id", "title", "body", "buttonText", "buttonUrl", "urgent", "startAt", "endAt" }] }`, tối đa 5, thông điệp gấp đứng trước;
  `Cache-Control: private, max-age=300`.
  - BlueAdmin **đã lọc** theo người trong thẻ: đúng tổ chức, đúng sản phẩm, trong thời hạn, đúng nhóm (kể cả nhóm lồng nhau), và chưa bị người
    đó đóng ở sản phẩm nào. Vì vậy đệm phải **theo từng người**, tối đa 5 phút; không đệm chung cho tổ chức.
  - `title` ≤ 60, `body` ≤ 300, `buttonText` ≤ 30 ký tự, văn bản thuần (`body` có thể xuống dòng): hiện như chữ, không dựng HTML.
    `buttonText`/`buttonUrl` cùng có hoặc cùng `null`; `buttonUrl` luôn https, mở ở thẻ mới với `rel="noopener"`.
  - Đã quá `endAt` thì thôi hiện, dù bản đệm còn. `locale` không có bản dịch → tiếng Anh, rồi tiếng có sẵn.
- `POST {BlueAdmin}/api/launcher/messages/{id}/events` `{ "product": "MAIL", "event": "SHOWN" | "CLICKED" | "DISMISSED" }` → `204`.
  - Gửi `SHOWN` khi thông điệp thật sự hiện trên màn hình, `CLICKED` khi bấm nút, `DISMISSED` khi người dùng đóng (sau đó thông điệp không trả về
    nữa ở mọi sản phẩm; thông điệp đặt "hiện lại" thì BlueAdmin trả về lại sau 1, 7 hoặc 30 ngày nếu người đó chưa bấm — sản phẩm **không tự nhớ** thông điệp đã đóng). Gửi lại không sao: BlueAdmin chỉ giữ lần đầu của mỗi người trong mỗi sản phẩm. Không gửi số gộp.
  - Quản trị viên chỉ thấy **số người** theo ngày và theo sản phẩm, không thấy là ai.
- Lỗi: `401 unauthenticated`, `403 forbidden` như 2.5; `400 product_unknown`, `event_unknown`; `404 org_message_not_found` (đã xoá): bỏ qua.
- BlueAdmin không trả lời → không hiện gì, không báo lỗi cho người dùng, không chặn trang. Sự kiện gửi hỏng thì bỏ, không cần hàng đợi.
- Lần đọc đầu tiên làm sản phẩm chuyển sang "có hiện thông điệp" ở trang soạn (7 ngày không đọc thì thôi).

## 3. Khuôn chung

### 3.1. Khuôn trả lời

Như API riêng của BlueID (hợp đồng BlueID 8.1):

```json
{ "success": true, "data": { … }, "message": null, "errors": [] }
{ "success": false, "data": null, "message": "Không tìm thấy người dùng.", "errors": [ { "code": "user_not_found", "field": null } ] }
```

- `message` đã dịch theo `Accept-Language` — chỉ để hiện; máy dựa vào `errors[].code` (ổn định, mục 12).
- Ngày giờ ISO 8601 UTC có `Z`; tên trường camelCase; số byte là số nguyên.
- Danh sách: `{ "items": [...], "nextCursor": "…" | null }`, tham số `top` (mặc định 100, tối đa 500) và `cursor` (chuỗi mờ).

### 3.2. Chuỗi hiển thị (đa ngôn ngữ)

BlueAdmin không chứa chuỗi của sản phẩm. Mọi thứ sản phẩm muốn hiện mang **cặp**:

- `labelKey` — mã dịch ổn định của sản phẩm (vd. `mail.settings.externalForwarding`), dùng để so, lưu, kiểm thử;
- `label` — chuỗi **đã dịch** theo `Accept-Language` (BlueAdmin gửi `en` hoặc `vi`, có thể kèm vùng), lấy từ tệp dịch của sản phẩm.

Tương tự `descriptionKey`/`description`, `titleKey`/`title`. Sản phẩm chưa có bản dịch ngôn ngữ đó → trả tiếng Anh. Chuỗi **không
chứa HTML** (BlueAdmin hiện dạng văn bản thuần).

### 3.3. Bộ mô tả trường (field descriptor)

Dùng ở thẻ người dùng (mục 5), cài đặt (mục 9), tham số bước nghỉ việc (mục 6). BlueAdmin **vẽ theo mô tả**, không viết giao diện riêng
cho từng sản phẩm.

```json
{
  "key": "forwardingAddress",
  "type": "email",
  "labelKey": "mail.card.forwarding", "label": "Chuyển tiếp thư tới",
  "descriptionKey": "mail.card.forwarding.help", "description": "Mọi thư đến được chuyển thêm tới địa chỉ này.",
  "value": "lan.nguyen@acme.vn",
  "editable": true,
  "required": false,
  "group": "forwarding",
  "constraints": { "maxLength": 254 },
  "deepLink": "https://mail.acme.vn/admin/users/6f1c…/forwarding"
}
```

| Trường | Bắt buộc | Nghĩa |
|---|---|---|
| `key` | ✓ | Khoá ổn định trong phạm vi tài liệu chứa nó (`[a-zA-Z][a-zA-Z0-9_.]{0,63}`) |
| `type` | ✓ | Một trong bảng dưới. Loại lạ → BlueAdmin hiện `value` dạng chữ, **không cho sửa** |
| `labelKey`, `label` | ✓ | Mục 3.2 |
| `descriptionKey`, `description` | | Mục 3.2 |
| `value` | ✓ | Giá trị hiện tại theo `type` (`null` = chưa đặt) |
| `editable` | ✓ | Người đang gọi (theo quyền của chính họ) sửa được không |
| `required` | | Không được để `null`/rỗng khi sửa |
| `group` | | Khoá nhóm; nhãn nhóm trong `groups` của tài liệu chứa |
| `constraints` | | `min`, `max` (số), `maxLength`, `minLength`, `pattern` (ECMAScript, toàn chuỗi), `options` (`[{ "value", "labelKey", "label" }]` cho `enum`/`enumMulti`), `maxItems` |
| `deepLink` | | Mở trang của sản phẩm cho đúng trường này |
| `sensitive` | | `true`: BlueAdmin bắt đăng nhập lại (`max_age`) trước khi gửi PATCH có trường này |

| `type` | Kiểu `value` | Ghi chú |
|---|---|---|
| `string`, `text` | chuỗi | `text` = nhiều dòng |
| `bool` | `true`/`false` | |
| `int` | số nguyên | `min`/`max` |
| `bytes` | số nguyên (byte) | BlueAdmin hiện KB/MB/GB theo ngôn ngữ |
| `percent` | số 0–100 | |
| `enum` | chuỗi (một `options[].value`) | |
| `enumMulti` | mảng chuỗi | |
| `email`, `emails` | chuỗi / mảng chuỗi | Kiểm cú pháp ở cả hai bên |
| `url` | chuỗi `https://…` | |
| `date`, `datetime` | `YYYY-MM-DD` / ISO 8601 UTC | BlueAdmin hiện theo múi giờ người xem |
| `duration` | số giây | |
| `user`, `users` | `{ "id": "<sub>", "displayName" }` / mảng | BlueAdmin cho chọn người từ danh bạ BlueID; gửi lên chỉ `id` |
| `list` | mảng đối tượng `{ "id", "label", "detail"? }` | Chỉ đọc (vd. danh sách người có quyền vào hộp thư) |
| `info` | chuỗi | Chỉ đọc, đoạn giải thích |

### 3.4. ETag và ghi

Mọi `GET` trả tài liệu sửa được (thẻ người, cài đặt) **PHẢI** có tiêu đề `ETag` và trường `etag` trong `data`. `PATCH`:

```
PATCH /blueadmin/v1/settings
If-Match: "c3a1…"
{ "values": { "externalForwarding": false, "defaultQuotaBytes": 53687091200 } }
```

- Chỉ khoá `editable = true`; khoá lạ/không sửa được → `400 validation_failed`, `errors[].field` = khoá, `code` = `field_unknown` /
  `field_read_only`; sai ràng buộc → `field_invalid`. **Nguyên tử**: lỗi một khoá thì không đổi khoá nào.
  `errors[]` chỉ gồm các lỗi theo trường (BlueMail), hoặc có thêm `{ "code": "validation_failed", "field": null }` đứng đầu (BlueOffice): cả
  hai đều đúng, BlueAdmin bỏ mục đứng đầu đó khi sau nó có lỗi theo trường.
- Thiếu `If-Match` → `412 if_match_required`; lệch → `412 etag_mismatch`.
- Thành công: `200` với **tài liệu mới đầy đủ** (như `GET`), `ETag` mới.
- Mỗi lần ghi thành công sản phẩm **PHẢI** ghi một dòng nhật ký (sẽ hiện ở `GET /audit`, mục 11) và **PHẢI** có chỗ đọc giá trị đó
  trong hoạt động của sản phẩm — không có công tắc chết.

### 3.5. "Chưa hỗ trợ"

- Sản phẩm chưa cài một endpoint → `404` **không** có `errors[].code` là mã của mục 12 (hoặc `501`). BlueAdmin hiện "chưa hỗ trợ" +
  `adminCenterUrl`.
- Đối tượng không tồn tại → `404` với mã (`user_not_found`, `report_not_found`, `domain_not_found`…).

### 3.6. Phần thêm sau bản 1.0: nhận ra bằng sự có mặt

Phần thêm (tuỳ chọn) không đổi số phiên bản và sản phẩm **không phải khai** đã có gì. BlueAdmin nhận ra bằng chính câu trả lời:

| Phần thêm là | Sản phẩm có | Sản phẩm chưa có |
|---|---|---|
| Trường của thẻ, cài đặt | Có `key` đó trong `fields` | Không có `key`; BlueAdmin ghi "chưa cung cấp", không gửi khoá đó |
| Báo cáo, cột báo cáo | Có `name` trong `GET /reports`, có `key` trong `columns` | Không có; báo cáo cũ dùng như trước |
| Endpoint | `2xx`, hoặc lỗi có mã | `404` không mã (mục 3.5) |

- Không khai một khoá mà sản phẩm không có gì để bật tắt (vd. `mobileAccess` khi chưa có ứng dụng di động): công tắc chết bị cấm (3.4).
- Khoá đã đặt tên ở tài liệu này giữ nguyên nghĩa ở mọi sản phẩm; sản phẩm thêm khoá riêng thoải mái.

---

## 4. `GET /blueadmin/v1/summary` — thẻ ở trang chủ

```json
{
  "product": "MAIL",
  "metrics": [
    { "key": "mailboxes", "labelKey": "mail.summary.mailboxes", "label": "Hộp thư", "value": 412, "unit": "count" },
    { "key": "storageUsed", "labelKey": "mail.summary.storage", "label": "Dung lượng đã dùng", "value": 98234567890, "unit": "bytes", "limit": 2199023255552 }
  ],
  "actions": [
    {
      "code": "MAIL_DOMAIN_DKIM_MISSING",
      "severity": "WARNING",
      "titleKey": "mail.action.dkim", "title": "Tên miền acme.vn chưa bật DKIM",
      "descriptionKey": "mail.action.dkim.help", "description": "Thư gửi đi dễ bị đánh dấu thư rác.",
      "count": 1,
      "deepLink": "https://mail.acme.vn/admin/domains/acme.vn",
      "target": { "type": "domain", "id": "acme.vn" }
    }
  ],
  "generatedAt": "2026-12-06T08:00:00Z"
}
```

- `unit` ∈ `count`, `bytes`, `percent`, `seconds`; `limit` tuỳ chọn.
- `severity` ∈ `INFO`, `WARNING`, `CRITICAL`. `code` ổn định (BlueAdmin dùng để gộp, ẩn "đã xem", đếm); tiền tố là `product`.
- `target.type` ∈ `user`, `group`, `domain`, `site`, `setting`, `tenant` (mở rộng được); BlueAdmin dùng để dẫn tới trang của nó
  (vd. tên miền → trang Tên miền của BlueAdmin) khi có, không thì `deepLink`.
- Thẻ ứng dụng (`AdminCenter.Read`) được gọi endpoint này (báo cáo việc cần làm theo lịch).

## 5. Thẻ của sản phẩm trong chi tiết một người

### 5.1. `GET /blueadmin/v1/users/{sub}/card`

```json
{
  "product": "MAIL",
  "etag": "\"7f…\"",
  "titleKey": "mail.card.title", "title": "Thư",
  "status": { "state": "PROVISIONED", "labelKey": "mail.card.state.provisioned", "label": "Đã có hộp thư" },
  "groups": [ { "key": "mailbox", "labelKey": "mail.card.group.mailbox", "label": "Hộp thư" },
              { "key": "forwarding", "labelKey": "mail.card.group.forwarding", "label": "Chuyển tiếp" } ],
  "fields": [ { "key": "quotaBytes", "type": "bytes", "…": "mục 3.3" } ],
  "links": [ { "key": "mailbox_admin", "labelKey": "mail.link.mailbox", "label": "Mở trong trang quản trị Thư", "url": "https://…" } ]
}
```

- `status.state` ∈ `NOT_LICENSED` (người chưa có giấy phép của sản phẩm), `PENDING` (đang khởi tạo), `PROVISIONED`, `FAILED`,
  `DISABLED` (bị khoá ở sản phẩm), `DELETED`. Mở rộng được.
- Tài khoản tài nguyên của BlueID (hộp thư dùng chung, phòng, thiết bị — hợp đồng BlueID 8.6): BlueMail trả thẻ của hộp thư/phòng, **kèm
  quyền truy cập** (ai đọc, gửi với tư cách, gửi thay, đặt phòng) dạng `users`/`list` — BlueAdmin dùng cho trang "Tài nguyên".
- Người không tồn tại ở BlueID hoặc khác tenant → `404 user_not_found`; người có ở BlueID mà sản phẩm chưa khởi tạo → `200` với
  `state = NOT_LICENSED` hoặc `PENDING` và `fields` có thể rỗng.

### 5.2. `PATCH /blueadmin/v1/users/{sub}/card`

Theo mục 3.4. Trả thẻ mới.

### 5.3. `GET /blueadmin/v1/users/{sub}/provisioning`

Rẻ, dùng sau khi gán/gỡ giấy phép để biết **đã có tác dụng** chưa (BlueAdmin hỏi lại tới khi xong hoặc quá 2 phút):

```json
{ "state": "PENDING", "since": "2026-12-06T08:00:01Z", "detailKey": "mail.prov.waitingForLicenseEvent", "detail": "Đang tạo hộp thư" }
```

`state` như 5.1. `FAILED` **PHẢI** có `detail`.

### 5.4. Khoá thẻ của hộp thư (MAIL; thêm 2026-12-26, tuỳ chọn)

Tên khoá theo BlueMail (`8312462`, `UserCard.cs`). Thẻ của người và của hộp thư dùng chung (tài khoản tài nguyên) dùng chung khoá khi cùng nghĩa.

| Khoá | Kiểu | Người | Hộp dùng chung | Nghĩa | Yêu cầu |
|---|---|---|---|---|---|
| `fullAccess` | `users` | ✓ (`sensitive`) | ✓ | Mở, đọc và làm việc trong hộp thư | P-MAIL-19, P-MAIL-04 |
| `sendAs` | `users` | ✓ (`sensitive`) | ✓ | Gửi với tư cách hộp thư, người nhận không thấy người gửi thật | P-MAIL-19 |
| `sendOnBehalf` | `users` | ✓ (`sensitive`) | ✓ | Gửi thay, thư ghi cả người gửi thật | P-MAIL-19 |
| `webAccess` | `bool` | ✓ | | Dùng thư trong trình duyệt | P-MAIL-20 |
| `mailPrograms` | `bool` | ✓ | ✓ | Người: IMAP và SMTP. Hộp dùng chung: thành viên gửi bằng địa chỉ này từ phần mềm thư | P-MAIL-20, 21 |
| `mobileAccess` | `bool` | | | Chỉ khai khi có ứng dụng di động. BlueMail chưa có nên không khai | P-MAIL-20 |
| `showInAddressList` | `bool` | ✓ | | Hiện trong sổ địa chỉ và gợi ý; thư gửi tới vẫn đến | P-MAIL-20 |
| `forwardingAddress`, `forwardingKeepCopy` | `email` (`sensitive`), `bool` | ✓ | ✓ | Chuyển tiếp, giữ bản sao | P-MAIL-21 |
| `autoReplyEnabled`, `autoReplyMessage` | `bool`, `text` | ✓ | ✓ | Trả lời tự động | P-MAIL-21 |
| `saveSentAs`, `saveSentOnBehalf` | `bool` | | ✓ | Lưu bản sao vào Đã gửi của hộp dùng chung | P-MAIL-21 |

```json
{ "key": "fullAccess", "type": "users", "group": "access", "labelKey": "mail.card.fullAccess", "label": "Toàn quyền",
  "value": [ { "id": "6f1c…", "displayName": "Lan Nguyễn" } ], "editable": true, "sensitive": true, "constraints": { "maxItems": 500 } }
```

- `PATCH` gửi **cả danh sách** mới (mảng `id`), thay danh sách cũ. Người không có ở sản phẩm, quá `maxItems`, hoặc chính chủ hộp thư →
  `400`, `field_invalid` ở khoá đó; không ai bị đổi quyền.
- Bật trả lời tự động mà chưa có nội dung → `field_required` ở `autoReplyMessage`. Địa chỉ chuyển tiếp ra ngoài tổ chức khi chính sách cấm →
  `field_invalid` ở `forwardingAddress`.
- Một lần ghi = một dòng nhật ký (`card.update`) với giá trị cũ và mới. Quyền đã gỡ có hiệu lực ngay ở phiên đang mở.

### 5.5. `GET|PATCH /blueadmin/v1/groups/{id}` — phần thư của một nhóm (thêm 2026-12-26, tuỳ chọn, chỉ MAIL)

Những gì nhóm có ở BlueMail mà BlueID không giữ (P-MAIL-22; BlueMail `8312462`, `AdminCenter/Groups.cs`). `{id}` là mã nhóm BlueID có địa
chỉ thư. Thành viên là người vẫn ở BlueID.

```json
{ "id": "g-1…", "name": "Phòng kinh doanh", "email": "kinhdoanh@acme.vn",
  "allowExternalSenders": false, "whoCanPost": "DOMAIN", "moderated": false,
  "contacts": [ { "id": "0b6f…", "displayName": "Đại lý Hà Nội", "email": "hanoi@daily.example" } ],
  "otherExternalMembers": [ "cu@doitac.example" ], "etag": "\"9c1…\"" }
```

- `allowExternalSenders` (mặc định `false`): người ngoài tổ chức gửi được thư tới nhóm. `whoCanPost` (chỉ đọc) ∈ `ANYONE`, `DOMAIN`, `MEMBERS`,
  `MANAGERS`; `MEMBERS`/`MANAGERS` vẫn từ chối người ngoài dù `allowExternalSenders` bật.
- `contacts`: liên hệ thư của tổ chức (`/contacts`, P-MAIL-12) là thành viên, tối đa 500, không phân trang. `otherExternalMembers`: địa chỉ ngoài gõ tay
  ở trang quản trị sản phẩm, chỉ đọc.
- `PATCH` có `If-Match`, thân **phẳng** như `/contacts` (không bọc `values`), hai trường đều tuỳ chọn: `{ "allowExternalSenders": true, "contacts": ["0b6f…"] }`.
  `contacts` thay cả danh sách liên hệ, không đụng `otherExternalMembers`. Trả tài liệu mới như `GET`. Sai một trường thì không đổi gì.
- Lỗi: `404 group_not_found` (nhóm không có, không có địa chỉ thư, hoặc sự kiện BlueID chưa tới), `400` với `field_invalid` / `field_read_only` / `field_unknown`,
  `412` như 3.4. Quyền như ghi thẻ. Một dòng nhật ký khi có đổi (`group.save`).
- Liên hệ đổi địa chỉ thì nhóm gửi tới địa chỉ mới; xoá liên hệ thì liên hệ rời mọi nhóm.

### 5.6. `/blueadmin/v1/addins` — add-in của tổ chức (thêm 2026-12-26, tuỳ chọn, chỉ OFFICE)

Như Integrated apps › Add-ins của M365 (P-OFFICE-15). Dựa trên danh mục BlueOffice đã có (`PUT|DELETE /api/admin/addins/{id}`, manifest JSON của
`packages/addin-sdk`, `trusted`, `enabled`, 200 add-in, 65 536 ký tự); phần mới là đường `/blueadmin/v1`, thêm từ URL, và **giao cho người, nhóm**.
Quyền như ghi cài đặt (`office.admin` và vai trò quản trị BlueOffice); thẻ ứng dụng không đọc được.

```json
{ "id": "vn.acme.hopdong", "name": "Tra cứu hợp đồng", "description": "Chèn số hợp đồng", "publisher": "Phòng CNTT", "version": "1.2.0",
  "apps": [ { "value": "doc", "label": "BlueDoc" } ],
  "permissions": [ { "value": "write-document", "label": "Sửa tài liệu" }, { "value": "network:https://api.acme.vn", "label": "Kết nối tới https://api.acme.vn" } ],
  "origins": [ "https://addins.acme.vn" ],
  "source": "URL", "manifestUrl": "https://addins.acme.vn/hopdong/manifest.json",
  "trusted": false, "enabled": true,
  "assignment": { "mode": "DEPLOYED", "scope": "SPECIFIC",
                  "users": [ { "id": "6f1c…", "displayName": "Lan Nguyễn" } ], "groups": [ { "id": "g-1…", "displayName": "Kinh doanh" } ] },
  "installs": 12, "createdAt": "2026-12-26T08:00:00Z", "updatedAt": "2026-12-26T08:00:00Z", "etag": "\"a7…\"" }
```

- `name`, `description`, nhãn của `apps` và `permissions` theo `Accept-Language` (3.2). `source` ∈ `FILE`, `URL`; `manifestUrl` là `null` khi `FILE`.
- `assignment.mode`: `AVAILABLE` (người được giao thấy trong danh mục và tự cài, như BlueOffice hôm nay) hoặc `DEPLOYED` (tự có, người dùng không phải cài và
  không gỡ được; quản trị viên đã đồng ý quyền thay họ). `scope`: `EVERYONE` hoặc `SPECIFIC` (`users` và `groups`, tổng ≤ 500; nhóm tính cả nhóm lồng
  nhau). Người không được giao thì không thấy add-in. Add-in đã có trước khi cài phần này: `AVAILABLE` + `EVERYONE`.
- Đổi giao, tắt, gỡ có hiệu lực ở lần mở trình soạn kế tiếp, chậm nhất 1 giờ. Người thôi được giao thì mất cả bản tự cài.
- Cài đặt `addins` (mục 9: `ALL`/`TRUSTED_ONLY`/`NONE`) vẫn đứng trên: `NONE` thì không ai chạy add-in nào dù đã giao.

| Gọi | Thân | Trả |
|---|---|---|
| `GET /addins?search=&top=&cursor=` | | `{ "items": [ … ], "nextCursor" }`, theo tên; `top` như 3.1 |
| `GET /addins/{id}` | | Một add-in, có `ETag` |
| `POST /addins` | `{ "manifest": { … } }` **hoặc** `{ "manifestUrl": "https://…" }`; tuỳ chọn `trusted` (`false`), `assignment` (`AVAILABLE`, `EVERYONE`), `dryRun` | `201` add-in mới. `dryRun: true`: kiểm như thật, trả `200` với tài liệu sẽ có (`etag`, `createdAt` là `null`), **không lưu, không ghi nhật ký** |
| `PATCH /addins/{id}` + `If-Match` | Phẳng, mọi trường tuỳ chọn: `enabled`, `trusted`, `assignment` (thay cả khối, `users`/`groups` là mảng mã), `manifest` hoặc `manifestUrl` (bản mới của cùng add-in), `dryRun` | `200` tài liệu mới. `dryRun: true`: kiểm và trả tài liệu sẽ có, không lưu, không ghi nhật ký; BlueAdmin dùng để cho xem quyền mới trước khi cập nhật |
| `DELETE /addins/{id}` | | `204`; gỡ cả bản người dùng tự cài |

- Máy chủ sản phẩm tải `manifestUrl`: chỉ `https`, không theo chuyển hướng sang nơi khác, không tới địa chỉ nội bộ, ≤ 10 giây, ≤ 65 536 ký tự. Chỉ đọc lúc gọi;
  sản phẩm không tự cập nhật. Bản mới có `permissions` nhiều hơn thì người tự cài phải đồng ý lại.
- Mỗi lần ghi thật một dòng nhật ký: `addin.deploy`, `addin.update`, `addin.remove`, đích là mã add-in.

| Mã | HTTP | Khi nào |
|---|---|---|
| `addins_disabled` | 409 | Tính năng add-in tắt ở máy chủ (`Addins:Enabled`). Mọi đường, cả `GET`: BlueAdmin nói cho quản trị viên biết thay vì "chưa hỗ trợ" |
| `manifest_invalid` | 400 | Một mục mỗi lỗi, `field` = đường dẫn trong manifest (`ribbon.commands[0].id`), ≤ 20 mục |
| `manifest_too_large` | 413 | Quá 65 536 ký tự |
| `manifest_url_invalid` / `manifest_unreachable` | 400 / 422 | Địa chỉ không được phép / không tải được hoặc không phải JSON; `field: manifestUrl` |
| `origin_not_approved` | 422 | Nguồn không có trong `Addins:ApprovedOrigins`; `field` = nguồn đó |
| `addin_exists` / `addin_limit` | 409 | Đã có `id` này / đủ số add-in tối đa |
| `addin_id_mismatch` | 422 | `PATCH` với manifest của add-in khác |
| `addin_not_found` | 404 | |
| `field_invalid` | 400 | `field: assignment.users` hoặc `assignment.groups`: mã không có, hoặc `SPECIFIC` mà cả hai rỗng |

## 6. Nghỉ việc

### 6.1. `GET /blueadmin/v1/users/{sub}/offboarding` — khai các bước

```json
{
  "steps": [
    {
      "id": "convertToShared",
      "titleKey": "mail.off.convert", "title": "Chuyển hộp thư thành hộp thư dùng chung",
      "descriptionKey": "mail.off.convert.help", "description": "Giữ thư; người được chọn đọc được hộp thư.",
      "defaultSelected": true,
      "destructive": false,
      "requires": [],
      "conflicts": ["deleteMailbox"],
      "parameters": [ { "key": "grantAccessTo", "type": "users", "labelKey": "…", "label": "Cho phép truy cập", "value": [], "editable": true } ]
    },
    { "id": "forwardTo", "…": "…", "parameters": [ { "key": "address", "type": "user", "required": true, "…": "…" } ] }
  ]
}
```

- `id` ổn định trong sản phẩm. `parameters` là bộ mô tả trường (mục 3.3); `value` là giá trị đề xuất (vd. quản lý của người đó).
- `requires`/`conflicts`: mã bước khác cùng sản phẩm.
- `destructive = true` (mất dữ liệu không lấy lại được) → BlueAdmin xác nhận hai bước.

### 6.2. `POST /blueadmin/v1/users/{sub}/offboarding`

```json
{ "steps": [ { "id": "convertToShared", "parameters": { "grantAccessTo": ["9a…"] } } ], "dryRun": true, "requestId": "1d2e…" }
```

- `dryRun = true`: chỉ kiểm, **không đổi gì**; trả mỗi bước `WOULD_SUCCEED` hoặc `WOULD_FAIL` + lý do (BlueAdmin hiện ở bước "xem
  trước").
- `dryRun = false`: chạy. Bước nhanh → `200`; có bước dài → `202` + `operation` (mục 8).
- `requestId` (UUID do BlueAdmin sinh): **idempotent** — gửi lại cùng `requestId` trong 24 giờ trả lại kết quả/thao tác cũ, không chạy
  lại.
- Kết quả:

```json
{ "results": [ { "id": "convertToShared", "status": "SUCCEEDED", "messageKey": "…", "message": "…" } ], "operation": null }
```

`status` ∈ `SUCCEEDED`, `FAILED`, `SKIPPED` (đã ở trạng thái đích), `RUNNING`, `WOULD_SUCCEED`, `WOULD_FAIL`. Bước lỗi không làm
dừng bước khác trừ khi bước sau `requires` nó (khi đó `SKIPPED` với lý do).

## 7. `GET /blueadmin/v1/domains/{domain}/records`

`{domain}` dạng A-label chữ thường. Bản ghi DNS sản phẩm cần để dùng tên miền đó (chỉ khi tên miền mang dịch vụ của sản phẩm —
`supportedServices` của BlueID; sản phẩm không cần bản ghi nào → `items: []`).

```
GET /blueadmin/v1/domains/acme.vn/records?check=true
```

```json
{
  "items": [
    {
      "id": "mx",
      "type": "MX", "name": "acme.vn", "value": "mx.mail.blue.vn", "priority": 10, "ttl": 3600,
      "required": true,
      "purposeKey": "mail.dns.mx", "purpose": "Nhận thư",
      "check": { "status": "OK", "found": ["10 mx.mail.blue.vn"], "checkedAt": "2026-12-06T08:00:00Z" }
    },
    { "id": "spf", "type": "TXT", "name": "acme.vn", "value": "v=spf1 include:spf.mail.blue.vn -all", "required": true, "match": "SPF_INCLUDE", "…": "…" },
    { "id": "autodiscover", "type": "SRV", "name": "_autodiscover._tcp.acme.vn", "value": "autodiscover.mail.blue.vn", "priority": 0, "weight": 0, "port": 443, "required": false }
  ]
}
```

- `type` ∈ `MX`, `TXT`, `CNAME`, `SRV`, `A`, `AAAA`, `CAA`. `name` là tên đầy đủ (FQDN, không dấu chấm cuối).
- `match` (tuỳ chọn): cách so — `EXACT` (mặc định), `SPF_INCLUDE` (bản ghi SPF có `include:` này, không đòi trùng nguyên văn),
  `CONTAINS`.
- `check` chỉ có khi `check=true`: sản phẩm tự tra DNS **lúc đó** (không đệm quá 60 giây). `status` ∈ `OK`, `MISSING`, `MISMATCH`,
  `UNKNOWN` (tra lỗi/quá giờ). `found`: giá trị đang có ở DNS.
- Tên miền không thuộc tenant → `404 domain_not_found`.

## 8. Thao tác dài — `GET /blueadmin/v1/operations/{id}`

```json
{ "id": "op_…", "kind": "offboarding", "status": "RUNNING", "createdAt": "…", "updatedAt": "…", "progress": 40,
  "results": [ { "id": "transferFiles", "status": "RUNNING", "message": "…" } ] }
```

`status` ∈ `RUNNING`, `SUCCEEDED`, `FAILED`, `PARTIAL`. Giữ ít nhất 7 ngày. Chỉ người cùng tenant có vai trò quản trị sản phẩm đọc được.

## 9. Cài đặt cấp tổ chức — `GET|PATCH /blueadmin/v1/settings`

```json
{
  "product": "DRIVE",
  "etag": "\"a1…\"",
  "sections": [ { "key": "sharing", "labelKey": "drive.set.sharing", "label": "Chia sẻ" }, { "key": "site", "labelKey": "…", "label": "BlueSite" } ],
  "fields": [
    { "key": "externalSharing", "type": "enum", "group": "sharing", "value": "EXISTING_GUESTS",
      "constraints": { "options": [ { "value": "ANYONE", "label": "Bất kỳ ai" }, { "value": "NEW_AND_EXISTING_GUESTS", "label": "…" },
                                    { "value": "EXISTING_GUESTS", "label": "…" }, { "value": "ONLY_ORG", "label": "Chỉ trong tổ chức" } ] },
      "editable": true, "labelKey": "drive.set.externalSharing", "label": "Chia sẻ ra ngoài" }
  ],
  "links": [ { "key": "admin_center", "label": "Mở trang quản trị BlueDrive", "url": "https://…" } ]
}
```

`group` của trường trỏ `sections[].key`. Ghi theo mục 3.4. Cài đặt **bảo mật** mà BlueAdmin gom vào trang "Bảo mật và quyền riêng tư"
mang `"tags": ["security"]` (vd. chia sẻ ra ngoài, chuyển tiếp thư ra ngoài); thương hiệu sản phẩm nhận được mang `"tags": ["branding"]`
(vd. `logoUrl`, `accentColor`) — BlueAdmin ghi cả vào đây khi quản trị viên đổi thương hiệu tổ chức.

### 9.1. `POST /blueadmin/v1/notifications/mail` — thư thông báo từ tên miền của tổ chức (thêm 2026-12-07, tuỳ chọn, chỉ MAIL)

Cho mục "Gửi thư thông báo từ tên miền của bạn" của Hồ sơ tổ chức (A-068): thư BlueAdmin gửi **cho người của tổ chức** (tóm tắt trung tâm
thông báo, nhắc gia hạn giấy phép, bài được chia sẻ) đi từ địa chỉ tổ chức chọn thay cho địa chỉ chung của nền tảng. Gọi bằng **thẻ ứng
dụng** của BlueAdmin cho tenant (mục 2; việc nền không có người đăng nhập).

```json
{ "from": { "address": "thongbao@contoso.vn", "name": "Contoso IT" },
  "to": ["a@contoso.vn", "b@ngoai.example"],
  "subject": "…", "text": "…" }
```

- `from.address`: tên miền của nó **đã xác minh** ở BlueID cho tenant này, không phải bí danh, **và** đã qua kiểm DKIM của BlueMail; không cần là hộp thư
  có thật (thư trả lời không tới đâu thì BlueMail ghi `Auto-Submitted: auto-generated`). Khác → `422 sender_domain_not_allowed`
  (`field: from.address`). `from.name` ≤ 64 ký tự, tuỳ chọn.
- `to`: 1–100 địa chỉ (BlueAdmin gửi Bcc từng lô); `subject` ≤ 200 ký tự, không xuống dòng; `text` thuần, ≤ 100 000 ký tự. Sai →
  `400 validation_failed` với `errors[].field` (`from.name`, `to`, `to[i]`, `subject`, `text`; BlueMail c5bb6c7).
- Trả `202 { "id": "…" }` khi đã nhận vào hàng đợi gửi; BlueMail tự thử lại việc giao. Giới hạn gửi của tenant → `429 rate_limited`.
- BlueMail ghi nhật ký của nó (mục 11) với người gửi là ứng dụng BlueAdmin.
- Chưa có → `404`: BlueAdmin gửi bằng địa chỉ chung của nền tảng như trước và trang ghi "BlueMail chưa nhận gửi thay".

### 9.2. Khoá cài đặt có tên chung (thêm 2026-12-26, tuỳ chọn)

| Khoá | Sản phẩm | Kiểu | Giá trị | Yêu cầu |
|---|---|---|---|---|
| `calendarExternalSharing` | MAIL | `enum`, `tags: ["security"]` | `OFF` không chia sẻ lịch ra ngoài · `FREE_BUSY` (mặc định của BlueMail) chỉ rảnh/bận · `FULL` đầy đủ chi tiết | P-MAIL-23 |

Đọc ở **mỗi lần mở** liên kết lịch, nên chuyển sang `OFF` thì liên kết đã gửi đi cũng ngừng. Đơn vị có chính sách riêng ở sản phẩm vẫn theo chính sách
riêng đó. (BlueMail `8312462`, `AdminCenter/Settings.cs`.)

## 10. Báo cáo sử dụng

### 10.1. `GET /blueadmin/v1/reports`

```json
{
  "items": [
    {
      "name": "mailActivity",
      "titleKey": "mail.rep.activity", "title": "Hoạt động thư",
      "descriptionKey": "…", "description": "…",
      "kind": "DAILY",
      "periods": ["D7", "D30", "D90", "D180"],
      "columns": [
        { "key": "date", "type": "date", "labelKey": "…", "label": "Ngày" },
        { "key": "sent", "type": "int", "labelKey": "…", "label": "Đã gửi", "chart": true },
        { "key": "received", "type": "int", "label": "Đã nhận", "labelKey": "…", "chart": true }
      ]
    },
    { "name": "mailboxUsage", "kind": "PER_USER", "columns": [ { "key": "user", "type": "user", "…": "…" }, { "key": "storageUsed", "type": "bytes", "…": "…" } ], "…": "…" }
  ]
}
```

- `kind` ∈ `DAILY` (một dòng mỗi ngày, cột đầu `date`), `PER_USER` (một dòng mỗi người, có cột `type = user`), `PER_SITE` (cột
  `type = site`: `{ "id", "displayName", "url" }`).
- `chart: true` — cột số BlueAdmin vẽ biểu đồ.
- Tên báo cáo chung BlueAdmin gộp (mục 6.9 của đặc tả): **PHẢI** có `activeUsers` (`DAILY`, cột `date`, `activeUsers`) ở mọi sản phẩm;
  BlueMail `mailActivity`, `mailboxUsage`; BlueChat `chatActivity`, `meetingActivity`; BlueDrive `storagePerUser`, `storagePerSite`,
  `fileActivity`. Thêm báo cáo khác được.

### 10.2. `GET /blueadmin/v1/reports/{name}?period=D7|D30|D90|D180&top=&cursor=`

```json
{ "name": "mailActivity", "period": "D30", "from": "2026-11-06", "to": "2026-12-05", "generatedAt": "…",
  "columns": [ "…như 10.1…" ], "rows": [ { "date": "2026-12-05", "sent": 1234, "received": 5678 } ], "nextCursor": null }
```

- Ngày theo **UTC**, `to` = hôm qua (ngày đã đủ số liệu). Số liệu có độ trễ thì ghi `dataLatencyHours`.
- Cột `user`: `{ "id": "<sub>", "displayName", "userPrincipalName" }`. **Ẩn tên** (quyền riêng tư báo cáo) do BlueAdmin làm: nó thay cột
  `user`/`site` bằng mã giả ổn định theo tenant. Sản phẩm không phải làm, nhưng **KHÔNG ĐƯỢC** đặt tên người vào cột không phải `user`.
- `Accept: text/csv` → CSV UTF-8 có BOM, dòng đầu là `label` của cột, cột `user` thành `userPrincipalName`. Không phân trang (toàn bộ
  kỳ), tối đa 1 000 000 dòng.
- Kỳ không hỗ trợ → `400 period_unsupported`; tên lạ → `404 report_not_found`.
- Ô số không đo được (vd. ngày trước khi sản phẩm bắt đầu đếm) là `null`, **không** phải 0; BlueAdmin để trống ô và ngắt đường biểu đồ.

### 10.3. Báo cáo `adoption` — điểm áp dụng (thêm 2026-12-07, tuỳ chọn)

Cho trang Điểm áp dụng (A-082). Báo cáo `PER_USER` tên `adoption`, kỳ `D7` và `D30`, như 10.2 (phân trang, `400 period_unsupported`):
cột `user` rồi **chỉ** các cột hạng mục sản phẩm đo được, kiểu `int` = **số ngày trong kỳ** người đó có hoạt động thuộc hạng mục:

| Cột | Hoạt động | Ai nên đo |
|---|---|---|
| `communication` | Gửi thư, gửi tin nhắn | BlueMail, BlueChat |
| `meetings` | Tham gia hoặc tổ chức cuộc họp | BlueChat |
| `contentCollaboration` | Chia sẻ, sửa, bình luận tệp | BlueDrive, BlueOffice |
| `teamwork` | Đăng trong kênh nhóm, làm việc trong site nhóm | BlueChat, BlueDrive |
| `mobility` | Dùng ứng dụng di động của sản phẩm | mọi sản phẩm có app di động |

- Chỉ cần dòng cho người có ít nhất một hạng mục > 0. Không có cột tên khác ngoài `user` (10.2).
- **`lastActivityDate`** (thêm 2026-12-25, tuỳ chọn): cột kiểu `date` (`yyyy-MM-dd`, UTC) = ngày cuối cùng trong kỳ người đó có hoạt động thuộc bất kỳ hạng mục nào.
  BlueAdmin hiện ở báo cáo người dùng hoạt động theo từng người (Reports › Usage); thiếu thì chỉ hiện số ngày hoạt động.
- BlueAdmin gộp: một người tính **một lần** mỗi hạng mục dù nhiều sản phẩm thấy; tỉ lệ = số người / số thành viên đang bật (BlueID);
  điểm = trung bình tỉ lệ các hạng mục có sản phẩm đo. Sản phẩm chưa có báo cáo → `404 report_not_found`: trang ghi "chưa cung cấp".

### 10.4. Báo cáo `experience` — chất lượng kết nối (thêm 2026-12-08, tuỳ chọn)

Cho phần "Trải nghiệm công nghệ" của Điểm áp dụng (A-082, như Adoption Score › Technology experiences › Network connectivity).
Báo cáo `DAILY` tên `experience`, kỳ `D7` và `D30`, như 10.2: cột `date`, `sessions` (`int`, số phiên thời gian thực sản phẩm đo được
chất lượng — cuộc gọi, người tham gia một cuộc họp, phiên cùng soạn) và `poorSessions` (`int`, số phiên trong đó có chất lượng **kém**
theo ngưỡng của sản phẩm, vd. mất gói > 5 %, độ trễ khứ hồi > 500 ms, rớt kết nối). `poorSessions` ≤ `sessions`.

- Sản phẩm không có phiên thời gian thực thì không làm (`404 report_not_found`); BlueAdmin chỉ ghi sản phẩm nào đo.
- BlueAdmin cộng tất cả sản phẩm: tỉ lệ tốt = 1 − Σ`poorSessions` / Σ`sessions`; không tính vào điểm áp dụng của mục 10.3.
- Không có tên người hay địa chỉ IP trong báo cáo này.
- **`&groupBy=network`** (thêm 2026-12-24, tuỳ chọn): thêm cột `network` (`string`, dải `/24` IPv4 hoặc `/48` IPv6 của địa chỉ ra Internet), mỗi ngày
  có thể nhiều dòng. `network` = `null` khi không biết dải **hoặc dải chỉ có một người dùng trong kỳ** (tránh nhận ra mạng nhà). Sản phẩm không chia được thì trả
  `400 group_by_unsupported`. BlueAdmin ghép dải với địa chỉ ra Internet của văn phòng (Health › Network connectivity).

### 10.5. Báo cáo `emailApps` — dùng thư bằng gì (thêm 2026-12-26, tuỳ chọn, chỉ MAIL)

Như Reports › Usage › Email apps usage của M365 (P-MAIL-24). `DAILY`, kỳ như 10.1, cột `date`, `web`, `imap`, `smtp` (`int`, `chart: true`) = **số người** trong ngày
dùng cách đó. Một người có thể ở nhiều cột, nên không cộng các cột. Sản phẩm có ứng dụng di động thì thêm `mobile`; BlueMail chưa có nên không có cột.

```json
{ "rows": [ { "date": "2026-12-25", "web": 210, "imap": 64, "smtp": 41 }, { "date": "2026-12-24", "web": null, "imap": null, "smtp": null } ] }
```

### 10.6. `activeUsers` theo nền tảng (thêm 2026-12-26, tuỳ chọn)

Như Microsoft 365 Apps usage › Platforms (P-OFFICE-16). Ba cột **tuỳ chọn** thêm vào báo cáo `activeUsers` có sẵn, kiểu `int`, `chart: true`:
`activeUsersWeb`, `activeUsersDesktop`, `activeUsersMobile` = số người trong ngày dùng sản phẩm trên trình duyệt, ứng dụng máy tính, ứng dụng di động.

```json
{ "rows": [ { "date": "2026-12-25", "activeUsers": 120, "activeUsersWeb": 95, "activeUsersDesktop": 48 } ] }
```

- Chỉ khai cột của nền tảng sản phẩm có (BlueOffice: `Web`, `Desktop`). Một người dùng hai nền tảng tính ở cả hai cột, một lần ở `activeUsers`.
- Nền tảng xác định ở máy chủ theo ứng dụng BlueID đã cấp thẻ hoặc phiên (phiên web, ứng dụng máy tính), không theo `User-Agent`.
- `activeUsers` giữ nguyên nghĩa. Ngày trước khi bắt đầu đếm: ba cột `null`.

## 11. `GET /blueadmin/v1/audit` — nhật ký cho trang tìm nhật ký gộp

```
GET /blueadmin/v1/audit?from=2026-12-01T00:00:00Z&to=2026-12-06T00:00:00Z&actor=<sub>&action=mailbox.permission.add&target=<id>&q=lan&top=100&cursor=…
```

```json
{
  "items": [
    {
      "id": "a_…",
      "occurredAt": "2026-12-05T09:12:44Z",
      "actor": { "type": "user", "id": "<sub>", "displayName": "Nguyễn Thị Lan" },
      "action": "mailbox.permission.add",
      "actionLabel": "Thêm quyền vào hộp thư",
      "target": { "type": "user", "id": "<sub>", "displayName": "Hộp thư Kế toán" },
      "result": "SUCCESS",
      "ip": "203.0.113.5",
      "details": { "permission": "FullAccess" }
    }
  ],
  "nextCursor": null
}
```

- `from`, `to` bắt buộc, tối đa 90 ngày một lần hỏi (`400 range_too_large`). Sắp **mới trước**. `q` tìm chữ trong tên người làm, tên đối
  tượng, `action`.
- `actor.type` ∈ `user`, `app`, `system`; `result` ∈ `SUCCESS`, `FAILURE`; `details` là đối tượng phẳng chuỗi→chuỗi (không chứa bí
  mật, nội dung thư/tệp).
- Quyền: vai trò quản trị của sản phẩm hoặc vai trò đọc tuân thủ (`*.ComplianceReader`).

### 11.1. `GET /blueadmin/v1/feedback` — góp ý về sản phẩm (thêm 2026-12-08, tuỳ chọn)

Cho trang Tình trạng › **Góp ý về sản phẩm** (A-103, như Health › Product feedback): góp ý người dùng gửi từ trong ứng dụng.

```
GET /blueadmin/v1/feedback?from=2026-12-01T00:00:00Z&to=2026-12-08T00:00:00Z&kind=PROBLEM&top=100&cursor=…
```

```json
{
  "items": [
    {
      "id": "f_…", "submittedAt": "2026-12-05T09:12:44Z",
      "kind": "PROBLEM", "rating": 2, "text": "Không mở được tệp đính kèm lớn",
      "area": "attachments", "areaLabel": "Tệp đính kèm", "platform": "web", "appVersion": "2026.12.1",
      "contactAllowed": true,
      "user": { "id": "<sub>", "displayName": "Nguyễn Thị Lan", "userPrincipalName": "lan@acme.vn" }
    }
  ],
  "nextCursor": null
}
```

- `kind` ∈ `PRAISE`, `PROBLEM`, `SUGGESTION`; `rating` 1–5 hoặc `null`; `text` ≤ 4000 ký tự; `platform` ∈ `web`, `desktop`, `android`, `ios`.
- `user` **chỉ** có khi người gửi đồng ý cho quản trị viên liên hệ (`contactAllowed: true`); không thì `null` — sản phẩm không gửi danh tính.
- Mới nhất trước; `from`/`to` bắt buộc, tối đa 90 ngày (`400 range_too_large`); `top` 1–200; lọc `kind` tuỳ chọn.
- Không có tệp đính kèm, ảnh chụp màn hình hay nhật ký máy trong API này. Sản phẩm chưa có → `404 not_found`: trang ghi "chưa cung cấp".

## 12. `GET /blueadmin/v1/links` — liên kết sâu

```json
{
  "items": [
    { "key": "admin_center", "labelKey": "…", "label": "Trang quản trị BlueMail", "url": "https://mail.acme.vn/admin" },
    { "key": "user_settings", "label": "Cài đặt hộp thư của người dùng", "urlTemplate": "https://mail.acme.vn/admin/users/{sub}" },
    { "key": "import", "label": "Công cụ nhập thư", "url": "https://mail.acme.vn/admin/import" }
  ]
}
```

- `url` hoặc `urlTemplate` (biến: `{sub}`, `{domain}`, `{groupId}`, `{siteId}`). Chỉ `https://` (dev: `http://localhost`).
- Khoá chuẩn: `admin_center` (bắt buộc), `user_settings`, `import` (BlueMail, dùng ở "Hướng dẫn cài đặt"), `security`, `reports`.
- Chỉ trả liên kết người gọi có quyền mở (BlueAdmin chỉ hiện cái được trả).
- Tổ chức có địa chỉ riêng (BlueSite, BlueID mục 13.53) thì `url` là địa chỉ đó **của tổ chức người gọi**, cả ở đây lẫn ở `url` của từng site;
  chưa bật thì trả địa chỉ chung. BlueAdmin không tự ghép địa chỉ và giữ câu trả lời tối đa 10 phút: địa chỉ cũ nên dẫn sang địa chỉ mới.

## 13. `GET /blueadmin/v1/health` — tình trạng thành phần

```json
{
  "status": "DEGRADED",
  "components": [
    { "key": "smtpInbound", "labelKey": "…", "label": "Nhận thư", "status": "OPERATIONAL", "checkedAt": "…" },
    { "key": "imap", "label": "IMAP", "labelKey": "…", "status": "DEGRADED", "messageKey": "…", "message": "Chậm hơn bình thường", "checkedAt": "…" }
  ],
  "checkedAt": "2026-12-06T08:00:00Z"
}
```

- `status` ∈ `OPERATIONAL`, `DEGRADED`, `INTERRUPTED` (mở rộng được; lạ → BlueAdmin coi `DEGRADED`). `status` chung = xấu nhất.
- Thẻ thay mặt người **hoặc** thẻ ứng dụng `AdminCenter.Read`. **Không** theo tenant (tình trạng của dịch vụ), nhưng sản phẩm **CÓ THỂ**
  thêm thành phần riêng của tenant gọi (vd. "tên miền acme.vn mất MX").
- Không lộ chi tiết hạ tầng (tên máy, IP nội bộ).

## 14. Mã lỗi ổn định

| Mã | HTTP | Nghĩa |
|---|---|---|
| `unauthorized` | 401 | Thiếu/sai thẻ |
| `insufficient_scope` | 403 | Thiếu `<sp>.admin` / `AdminCenter.Read` |
| `forbidden` | 403 | Người gọi không có vai trò quản trị sản phẩm |
| `support_session_read_only` | 403 | Phiên hỗ trợ không được ghi |
| `validation_failed` | 400 | `errors[]` có `field_unknown`, `field_read_only`, `field_invalid`, `field_required` |
| `period_unsupported`, `range_too_large`, `cursor_invalid` | 400 | |
| `user_not_found`, `domain_not_found`, `report_not_found`, `operation_not_found`, `step_not_found` | 404 | |
| `if_match_required`, `etag_mismatch` | 412 | |
| `contact_not_found`, `group_not_found`, `addin_not_found` | 404 | P-MAIL-12, mục 5.5, mục 5.6 (các mã khác của add-in: bảng ở 5.6) |
| `step_conflict` | 409 | Hai bước `conflicts` cùng được chọn |
| `rate_limited` | 429 | Có `Retry-After` |

## 15. Phép thử hợp đồng

- BlueAdmin có **sản phẩm giả** đúng hợp đồng này trong `tests/BlueAdmin.IntegrationTests` (`FakeProduct`) — kể cả chế độ 500, chậm,
  404 — để kiểm BlueAdmin.
- Khi một sản phẩm cài xong, chạy `tests/BlueAdmin.ContractTests` với `BA_CONTRACT_<KEY>_BASEURL` + thẻ của một quản trị viên dev: mỗi
  endpoint đúng khuôn, có `BlueAdmin-Contract`, ETag/412, `dryRun` không đổi gì, `404` có/không mã.

## 16. Lịch sử

| Phiên bản | Ngày | Thay đổi |
|---|---|---|
| 1.0 | 2026-12-06 | Bản đầu (Phase 0). Chờ chủ sản phẩm duyệt; yêu cầu tới từng sản phẩm: `docs/yeu-cau/` |
| 1.0 (mở rộng) | 2026-12-07 | Thêm 10.3 báo cáo `adoption` (tuỳ chọn, thiếu → `404 report_not_found`). Không đổi nghĩa gì sẵn có |
| 1.0 (mở rộng) | 2026-12-07 | Thêm 9.1 `POST /notifications/mail` (tuỳ chọn, chỉ MAIL, thiếu → `404`): thư thông báo từ tên miền của tổ chức. Không đổi nghĩa gì sẵn có |
| 1.0 (mở rộng) | 2026-12-13 | Thêm 2.5: sản phẩm đọc ô ứng dụng tuỳ chỉnh qua `GET /api/launcher/tiles` (thẻ `launcher.read`, BlueID 1.38, B-31). Tuỳ chọn; không đổi nghĩa gì sẵn có |
| 1.0 (mở rộng) | 2026-12-24 | Thêm 2.6: sản phẩm đọc thông điệp của tổ chức qua `GET /api/launcher/messages` và báo lượt hiện, bấm, đóng (cùng thẻ `launcher.read`). Tuỳ chọn; không đổi nghĩa gì sẵn có |
| 1.0 (mở rộng) | 2026-12-24 | 10.4: `groupBy=network` cho báo cáo `experience` (P-CHAT-17) |
| 1.0 (mở rộng) | 2026-12-25 | 12: ghi rõ liên kết BlueSite là địa chỉ của tổ chức người gọi; hình dạng không đổi |
| 1.0 (mở rộng) | 2026-12-25 | 2.6: thông điệp đã đóng có thể trả về lại (tần suất do quản trị viên đặt); hình dạng không đổi |
| 1.0 (mở rộng) | 2026-12-25 | 10.3: cột tuỳ chọn `lastActivityDate` trong báo cáo `adoption` |
| 1.0 (mở rộng) | 2026-12-26 | 3.6: phần thêm nhận ra bằng sự có mặt. 5.4 khoá thẻ hộp thư, 5.5 `GET\|PATCH /groups/{id}`, 9.2 `calendarExternalSharing`, 10.5 `emailApps`: chép đúng cái BlueMail `8312462` đã cài (P-MAIL-19 đến 24). 5.6 `/addins` (P-OFFICE-15) và 10.6 `activeUsers` theo nền tảng (P-OFFICE-16): chờ BlueOffice. Ghi rõ ở 3.4 hai cách xếp `errors[]`, ở 10.2 ô không đo được là `null`. Tất cả tuỳ chọn; không đổi nghĩa gì sẵn có |
