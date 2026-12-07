# Hợp đồng cổng thanh toán (`/billing/v1`) — phiên bản 1.0

Theo D17 (docs/00), một **nhà cung cấp thanh toán bên ngoài** (kiểu Stripe/Paddle, chưa chọn) là chủ dữ liệu hoá đơn, thẻ và thuế.
BlueID giữ gói và số ghế. BlueAdmin chỉ **hiển thị**: tài khoản thanh toán, danh sách hoá đơn, tài liệu hoá đơn. Mọi thay đổi
(thẻ, địa chỉ, mã số thuế) làm ở **trang của nhà cung cấp**, và BlueAdmin chỉ mở trang đó. BlueAdmin không lưu và không nhận dữ liệu thẻ.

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

## 6. Mã lỗi

`billing_account_not_found`, `invoice_not_found`, `validation_failed` (kèm `field`), `forbidden`, `provider_unavailable`
(nhà cung cấp lỗi: BlueAdmin hiện trạng thái nguồn "Không khả dụng").

## 7. Lịch sử

- 1.0 (2026-12-07): bản đầu (kiểm kê A-044, A-045, A-046).
