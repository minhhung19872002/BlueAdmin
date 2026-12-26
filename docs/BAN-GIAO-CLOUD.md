# Bàn giao phiên cloud

Cập nhật 2026-12-26. Số lỗi (BUG-…) xem `docs/08-so-loi.md`.

## Đã xong

**Trên `main`: chỉ giao diện web và phép thử, không đổi máy chủ, không migration** (BUG-020…045, 054, 055, 065…083; trừ các lỗi máy chủ ghi ở nhánh wip).
Tải lỗi thì báo và cho thử lại; giữ chữ đã gõ khi đóng khung hoặc phải đăng nhập lại; hỏi lại trước thao tác ảnh hưởng rộng;
xem hết thành viên nhóm và đơn vị; tải tệp bị từ chối thì báo trên trang; người điều hành thấy tên tổ chức.

**Trên nhánh `wip/cloud-export-role`: phần máy chủ, chưa gộp** (BUG-019, 029…033, 046…053, 056…064). Nhánh đã chứa `main`. Có hai migration:

| Migration | Thay đổi |
|---|---|
| `20261226032220_IncidentEmailRetries` | cột jsonb ở `messages.digest_prefs`, mặc định `[]` |
| `20261226033312_IncidentNoticePending` | cột `notice_pending` ở `health.incidents`; chỉ đánh dấu sự cố còn hẹn giờ |

## Đã kiểm thế nào

Máy cloud không có khóa tải gói `BlueID.AspNetCore`, nên mọi phép thử .NET ở đây chạy với **một gói thay thế tạm** (ngoài repo) và BlueID giả
trong `tests/`. Kết quả nhánh wip: unit 29, hợp đồng 11, tích hợp 228, web 337, E2E 187/187.
`main`: web 332/332, E2E 187/187.

## Chưa kiểm

- Build và phép thử với gói `BlueID.AspNetCore` thật; nhận sự kiện BlueID ở `/blueid/events` (gói tạm không có phần này).
- `RealBlueIdE2ETests` với BlueID dev (chỉ chạy trên máy của Hung).
- BlueMail, BlueChat, BlueDrive, BlueOffice thật; máy gửi thư SMTP thật; quét 5.000 nhóm trên BlueID thật.
- Xoá `sloUrl` của ứng dụng SAML: so lại với hợp đồng BlueID 4.5.
- Mã lỗi `partner_not_found`, `partner_is_self`, `entity_id_taken`, `already_assigned`, `consent_request_decided`: chỉ thấy trong bản giả, so lại với hợp đồng BlueID.
- Tên trường của báo cáo đồng bộ danh bạ (BUG-040): chỉ `created`, `updated`, `errors` thấy trong dữ liệu thử.

## Phải làm trước khi triển khai

1. Đặt `GITHUB_PACKAGES_TOKEN` (`read:packages`) ở máy build; trên cloud đặt ở môi trường `Default`. Không ghi vào repo hay chat.
2. `dotnet build BlueAdmin.slnx -c Release` và `dotnet test BlueAdmin.slnx` với gói thật; `cd web && npm ci && npm run build && npx vitest run`.
3. Chạy `RealBlueIdE2ETests` với BlueID dev.
4. Nếu gộp nhánh wip: `git merge origin/wip/cloud-export-role` vào `main` sau khi Hung đồng ý; chạy lại bước 2.
5. `deploy/upgrade.sh check`, rồi `upgrade` (tự sao lưu và in migration sẽ áp) — `docs/06-van-hanh.md`.
   Quay lui sau khi áp migration phải khôi phục bản sao lưu.

## Gộp với khoảng 32 tệp chưa đẩy trên máy của Hung

Đẩy chúng lên nhánh riêng trước, **không** `git pull` đè lên khi còn thay đổi:

```bash
git switch -c wip/cloud-handoff
git add -A && git status        # xem lại: không có .env, khóa, tệp tạm
git commit -m "wip: máy của Hung"
git push -u origin wip/cloud-handoff
```

Sau đó gộp `main` vào nhánh này: `git fetch origin && git merge origin/main`. Chỗ dễ trùng, theo tên tệp và cách xử lý:

- `web/src/i18n/en.json`, `vi.json`: giữ khóa của **cả hai** bên; hai tệp phải có cùng bộ khóa (có phép thử kiểm).
- `UsersPage.tsx`, `GroupsPage.tsx`, `BillsPage.tsx` và các tệp khác đã sửa trên cloud: giữ `<Loaded>`, `ExportButton`,
  `useDiscardGuard`, `useWhen` của `main`, rồi đưa phần mới của máy Hung vào.
- Billing: trên cloud chỉ sửa cách báo lỗi và giờ ở `BillsPage`, `MarketplacePage`, `BillingNotificationsPage`, `AutoClaimCard`,
  `OwnRequestProcess`; không đụng `BillingPage`, `LicenseIssues`, `LicenseRequest`. Phần giấy phép và yêu cầu giấy phép: lấy bản máy Hung.
- `docs/08-so-loi.md`: số BUG trùng thì đánh số lại phần mới của máy Hung sau số lớn nhất.
- Có migration mới trên máy Hung thì gộp nhánh wip **sau**, và tạo lại `BlueAdminDbContextModelSnapshot` bằng `dotnet ef`.

## Việc Billing để lại, làm sau khi gộp 32 tệp

Hai sửa lỗi máy chủ đã viết và có phép thử, nhưng rút khỏi nhánh wip vì thuộc vùng Billing. Lấy lại từ commit `9b76edf`
(có trong lịch sử nhánh wip): nhắc thanh toán gửi hai lần hoặc trả người nhận về cũ (`BillingNotifications.cs`); xuất hoá đơn dừng
ở 1.000 dòng mà không báo (`Invoices.cs`; nút ở `BillsPage.tsx` phải đổi sang `ExportButton` để hiện lỗi).

## Đang chờ bên khác (không làm giả)

| Chờ ai | Chờ gì |
|---|---|
| BlueMail | P-MAIL-19 quyền hộp thư của người · 20 ẩn khỏi sổ địa chỉ, web/di động · 21 cài đặt hộp dùng chung · 22 người ngoài gửi tới nhóm, liên hệ làm thành viên · 23 chia sẻ lịch · 24 báo cáo ứng dụng thư · 25 thông điệp tổ chức. Có đủ ở nhánh chính `8312462` (đọc mã 2026-12-26; 20 không có di động): **còn phải chạy cùng BlueAdmin** |
| BlueOffice | P-OFFICE-14 ô ứng dụng tuỳ chỉnh · 15 triển khai add-in · 16 báo cáo theo nền tảng · 17 thông điệp tổ chức. Ở nhánh chính `d37d063`: 14 có, chưa chạy cùng; 15 một phần; 16, 17 chưa. Hợp đồng ở docs/05 mục 5.6, 10.6, 2.6 |
| Nhà cung cấp thanh toán (D17) | hoá đơn thật, thư hoá đơn kèm tệp |
| Hung | khóa tải gói; 32 tệp trên máy; đồng ý gộp nhánh wip |
