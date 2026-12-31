# Hợp đồng cổng thanh toán (`/billing/v1`) — phiên bản 1.1

Theo D17 (docs/00), một **nhà cung cấp thanh toán bên ngoài** (kiểu Stripe/Paddle, chưa chọn) là chủ dữ liệu hoá đơn, thẻ và thuế.
BlueID giữ gói và số ghế. BlueAdmin **hiển thị** tài khoản thanh toán, hoá đơn, phương thức thanh toán, và từ 1.1 (Hung quyết 2026-12-31: làm giống Microsoft)
cho quản trị viên trả hoá đơn, đặt mặc định hoặc gỡ phương thức thanh toán, bật/tắt gia hạn tự động và đổi kỳ thanh toán. Việc nhập thẻ, trả tiền, sửa
địa chỉ và mã số thuế làm ở **trang của nhà cung cấp**; BlueAdmin chỉ mở trang đó, không lưu và không nhận dữ liệu thẻ.

Giữa BlueAdmin và nhà cung cấp có một **cổng thanh toán** (dịch vụ chuyển đổi nhỏ) nói hợp đồng này. Đổi nhà cung cấp thì chỉ thay
cổng, BlueAdmin giữ nguyên. Trong BlueAdmin, cổng là port `IBillingProvider`, mọi lời gọi qua `IDownstream`, hệ thống `BILLING`.
Bản giả chỉ có trong `tests/`.

## 1. Kết nối và xác thực

- Cấu hình: `BA_BILLING__BASEURL`, `BA_BILLING__RESOURCE`, `BA_BILLING__SCOPE` (mặc định `billing.admin`),
  `BA_BILLING__PORTALNAME` (tên hiện cho nhà cung cấp). Không cấu hình thì các trang hoá đơn hiện "Chưa cấu hình", không lỗi.
- Cổng là tài nguyên đăng ký ở BlueID như một sản phẩm: BlueAdmin gọi bằng thẻ uỷ quyền của người quản trị (refresh token của phiên,
  hợp đồng BlueID 3.5), `aud` = resource của cổng, scope `billing.admin`. Cổng tự kiểm `bid_admin_roles`: chỉ `GLOBAL_ADMIN` và
  `BILLING_ADMIN` đọc được, và `tid` là tenant mà cổng ánh xạ sang khách hàng ở nhà cung cấp.
- Khuôn trả lời giống hợp đồng sản phẩm (docs/05 mục 2): `{ "success", "data", "message", "errors": [ { "code", "field" } ] }`,
  `X-Request-Id`, `Accept-Language`, danh sách có `items` và `nextCursor`. Các ví dụ dưới đây chỉ ghi phần `data`.

## 2. Tài khoản thanh toán — `GET /billing/v1/account`

```json
{
  "name": "…", "email": "…", "address": { "line1": "…", "line2": null, "city": "…", "postalCode": "…", "country": "VN" },
  "taxId": "…", "currency": "VND",
  "paymentMethod": { "type": "card", "brand": "visa", "last4": "4242", "expMonth": 12, "expYear": 2028 },
  "balance": 0, "nextInvoiceAt": "2027-01-01T00:00:00Z"
}
```

`paymentMethod` chỉ là tóm tắt nhà cung cấp cho phép hiện (hãng, 4 số cuối, hạn), có thể `null`. `balance` theo đơn vị nhỏ nhất của tiền tệ.
Không có tài khoản: 404 `billing_account_not_found`.

## 3. Hoá đơn — `GET /billing/v1/invoices`

Tham số: `from`, `to` (ISO 8601, theo ngày lập), `status` (`DRAFT|OPEN|PAID|VOID|UNCOLLECTIBLE`), `cursor`, `top` (1–100, mặc định 50).

```json
{ "items": [ {
  "id": "in_…", "number": "BA-2026-0012", "issuedAt": "2026-12-01T00:00:00Z", "dueAt": "2026-12-15T00:00:00Z",
  "periodStart": "2026-11-01", "periodEnd": "2026-11-30", "status": "PAID",
  "currency": "VND", "subtotal": 1000000, "tax": 100000, "total": 1100000, "amountDue": 0,
  "lines": [ { "description": "mail.standard × 20", "sku": "mail.standard", "quantity": 20, "amount": 1000000 } ]
} ], "nextCursor": null }
```

Số tiền theo đơn vị nhỏ nhất của tiền tệ (VND không có phần lẻ).

## 4. Tài liệu hoá đơn — `GET /billing/v1/invoices/{id}/document`

`{ "url": "https://…", "expiresAt": "…" }`: một liên kết ngắn hạn tới bản PDF ở nhà cung cấp. BlueAdmin chuyển người
quản trị tới đó, không tải và không lưu tệp. Không có: 404 `invoice_not_found`.

## 5. Trang của nhà cung cấp — `POST /billing/v1/portal-sessions`

Thân `{ "flow": "PAYMENT_METHODS" | "ACCOUNT", "returnUrl": "https://…/billing/bills" }`, trả `{ "url": "…" }`.
Đây là thao tác ghi, nên BlueAdmin ghi một dòng nhật ký `billing.portal.open`. `returnUrl` phải bắt đầu bằng `PublicUrl` của BlueAdmin.

## 6. Trả tiền, phương thức thanh toán, gia hạn tự động (1.1)

Các lệnh ghi chỉ cho `GLOBAL_ADMIN` và `BILLING_ADMIN`. Mỗi lệnh ghi là một dòng nhật ký ở BlueAdmin.

- `POST /billing/v1/invoices/{id}/payment-sessions`, thân `{ "amount": 500000 | null, "returnUrl": "https://…/billing/bills" }` → `{ "url": "…" }`:
  trang của nhà cung cấp để trả hoá đơn đó. `amount` theo đơn vị nhỏ nhất của tiền tệ, `null` = toàn bộ `amountDue`; lớn hơn `amountDue` →
  400 `validation_failed` (`amount`). Hoá đơn không ở trạng thái `OPEN` → 409 `invoice_not_payable`. Hoá đơn chỉ đổi trạng thái khi nhà cung cấp xác nhận đã nhận tiền.
- `GET /billing/v1/payment-methods` → `{ "items": [ { "id", "type", "brand", "last4", "expMonth", "expYear", "isDefault" } ], "nextCursor": null }`.
  Tối đa một phương thức có `isDefault = true`. Không bao giờ có số thẻ đầy đủ. Trả hết trong một trang.
- `POST /billing/v1/payment-methods/{id}/default` → 204. `DELETE /billing/v1/payment-methods/{id}` → 204; đang là mặc định → 409 `payment_method_in_use`.
  Thêm phương thức mới: trang của nhà cung cấp (mục 5, `flow = PAYMENT_METHODS`).
- `GET /billing/v1/subscriptions` → `{ "items": [ { "sku", "autoRenew", "billingFrequency": "MONTHLY|ANNUAL", "frequencies": [ … ], "nextChargeAt", "nextAmount", "currency" } ], "nextCursor": null }`:
  chỉ cách tính tiền; số ghế và ngày hết hạn vẫn đọc ở BlueID. `frequencies` là các kỳ đổi sang được. Trả hết trong một trang.
- `PATCH /billing/v1/subscriptions/{sku}`, thân có `autoRenew` và/hoặc `billingFrequency` → gói sau khi đổi. Tắt gia hạn: gói còn tới hết kỳ đã trả.
  Kỳ mới áp dụng từ kỳ kế tiếp.
- `GET /billing/v1/prices` → `{ "items": [ { "sku", "billingFrequency", "unitAmount", "currency" } ], "nextCursor": null }`: giá một ghế mỗi kỳ, chưa thuế; chỉ các
  SKU mua trực tuyến được. SKU không có giá thì BlueAdmin chỉ cho gửi yêu cầu mua (A-042).
- `POST /billing/v1/checkout-sessions`, thân `{ "sku", "seats", "billingFrequency", "returnUrl" }` → `{ "url": "…" }`: trang trả tiền mua **thêm** `seats` ghế. Không có giá → 404 `price_not_found`.
  Tiền chỉ tính là đã nhận khi nhà cung cấp báo cho cổng (không dựa vào việc trình duyệt quay lại). Khi đó **cổng** tăng số ghế ở BlueID, đúng một lần cho mỗi lần mua;
  không tăng được thì cổng thử lại và báo người điều hành. Cách cổng ghi gói ở BlueID chốt với BlueID khi chọn xong nhà cung cấp.
- `GET|PUT /billing/v1/invoice-delivery`, `{ "enabled", "recipients": [ … ], "attachPdf" }`: nhà cung cấp gửi mỗi hoá đơn mới tới tối đa 10 địa chỉ, kèm PDF khi `attachPdf`.

## 7. Mã lỗi

`invoice_not_payable`, `payment_method_not_found`, `payment_method_in_use`, `billing_subscription_not_found`, `price_not_found` (1.1),
`billing_account_not_found`, `invoice_not_found`, `validation_failed` (kèm `field`), `forbidden`, `provider_unavailable`
(nhà cung cấp lỗi: BlueAdmin hiện trạng thái nguồn "Không khả dụng").

## 8. Lịch sử

- 1.1 (2026-12-31): trả hoá đơn, danh sách phương thức thanh toán, gia hạn tự động và kỳ thanh toán, giá và mua trực tuyến, gửi hoá đơn qua thư (mục 6).
- 1.0 (2026-12-07): bản đầu (kiểm kê A-044, A-045, A-046).
