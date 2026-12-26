# Bàn giao phiên cloud

Cập nhật 2026-12-26. Phiên cloud dừng ở đây; làm tiếp trên máy của Hung. Số lỗi (BUG-…) xem `docs/08-so-loi.md`.

## Nhánh

| Nhánh | Nội dung |
|---|---|
| `main` | Giao diện web, phép thử, script `deploy/`. Không đổi mã máy chủ, không migration |
| `wip/cloud-export-role` | `main` + mọi phần máy chủ. **Bốn migration.** Chưa gộp vào `main`: chờ Hung |
| `wip/cloud-handoff` | Của phiên trên máy. Phiên cloud không đụng tới |

## Phép thử

Chạy trên máy cloud với gói `BlueID.AspNetCore` 1.38.0 thật (tự đóng gói từ nhãn `v1.38.0`, ngoài repo) và BlueID, sản phẩm giả trong `tests/`.

| | `main` | `wip/cloud-export-role` |
|---|---|---|
| Build | 0 lỗi, 0 cảnh báo | 0 lỗi, 0 cảnh báo |
| Unit, hợp đồng | 29/29, 11/11 | 29/29, 11/11 |
| Tích hợp | 193/193 | 295/295 |
| Web | 357/357 | 374/374 |
| E2E | 195/195: lượt đầu 182, 13 ca đỏ đã sửa và chạy lại xanh | 196/197 |
| `RealBlueIdE2ETests` với BlueID thật (`949ef2e`) | chưa chạy | 13 đạt, 0 đỏ, 8 bỏ qua (cần sản phẩm thật, và ca chạy lâu) |

- Ca E2E đỏ của nhánh wip: `Reads_invoices_and_goes_to_the_providers_page…` (1366 px) hết giờ chờ mạng yên dù không còn yêu cầu nào mở. Chạy lại riêng 5 lượt đều xanh; **chưa rõ nguyên nhân**, chưa sửa.
- Lượt BlueID thật chạy trên `e81a9bf`, trước khi gộp bản sửa sao đánh giá.

**Dựng lại BlueID thật trên máy tạm:** SDK 10.0.405, hoặc nới `global.json` trong một bản sao và build với `-p:TreatWarningsAsErrors=false`;
`127.0.0.1 id.blue.test` trong `hosts`; client `blueadmin` (khoá EC P-256, `https://localhost:55443/signin-oidc`) và client công khai `blueadmin-cli`
(device code); chứng chỉ gốc của Caddy vào `deploy/ca/`; biến `BA_E2E_BLUEID_URL`, `BA_E2E_BLUEID_PASSWORD`, `BA_E2E_OPERATOR_USER`,
`BA_E2E_OPERATOR_PASSWORD`, `BA_E2E_MAIL_API`, `BA_E2E_CHANNEL`; ca lâu cần `BA_E2E_LONG=1`.

## Có gì mới

**Trên `main`**

- Bố cục và thứ tự thao tác theo tài liệu công khai của trung tâm quản trị Microsoft 365: menu trái, nút bánh răng, trang chủ, thanh lệnh khi chọn người, khung người dùng, trình hướng dẫn, tên miền, sức khoẻ dịch vụ, Message center.
- Ngôn ngữ và múi giờ: không trang nào lẫn hai thứ tiếng (có phép thử mở mọi trang bằng cả hai).
- Lỗi và lý do đăng nhập thất bại của BlueID hiện bằng chữ, không còn mã thô.
- `deploy/upgrade.sh`: bước nào hỏng thì bản cũ vẫn chạy được; quay lui khôi phục sang bản bên cạnh trước (cần thêm đĩa); tệp sao lưu chỉ chủ tài khoản đọc được. **Bản sao lưu cũ phải tự `chmod 600`.**

**Chỉ trên `wip/cloud-export-role`**

- Đúng theo BlueID thật: tạo và nhập người dùng không còn mất văn phòng, di động, quản lý, đơn vị; xoá trắng một ô thì có tác dụng; vai trò chỉ đọc `SECURITY_READER`, `AUDIT_READER` vào được; kết thúc một phiên không kết thúc mọi phiên. `USER_ADMIN` không còn tạo, sửa, xoá đơn vị (BlueID từ chối), chỉ thêm bớt người.
- Đúng theo BlueChat, BlueDrive thật: hạn mức chưa đặt lưu được, lỗi hiện đúng ô, khách không bị báo "đã xoá".
- Nhiều người sửa cùng lúc: `If-Match`, `Idempotency-Key`, không còn mất dữ liệu hay chạy hai lần.
- Tổ chức lớn: các danh sách chỉ đọc phần hiện ra.
- Trang site đã xoá (`/groups/sites?tab=deleted`), khôi phục được.
- Bảng quyền của mọi endpoint (`Phase11AccessTableTests`), cách ly tổ chức, CSV, bí mật trong nhật ký. **Thêm endpoint mà không khai vào bảng thì phép thử đỏ.** Ba vai trò (tuân thủ, quản vai trò đặc quyền, đọc báo cáo) thôi mở được Message center, như Microsoft.

| Migration (theo thứ tự) | Thay đổi |
|---|---|
| `20261226032220_IncidentEmailRetries` | cột jsonb ở `messages.digest_prefs`, mặc định `[]` |
| `20261226033312_IncidentNoticePending` | cột `notice_pending` ở `health.incidents`; chỉ đánh dấu sự cố còn hẹn giờ |
| `20261226065940_OperationLease` | ba cột có thể null và một chỉ mục ở `ops.operations` |
| `20261226084230_ProbeResultsByTime` | một chỉ mục ở bảng kết quả dò |

Hai migration đầu đã diễn tập nâng cấp, quay lui, `Down()` với dữ liệu thử (`docs/06-van-hanh.md`); hai migration sau chỉ chạy trong phép thử.

## Gộp với `wip/cloud-handoff`

Tính với `7509871`. Gộp theo thứ tự: `main` vào handoff, kiểm, rồi mới `wip/cloud-export-role`.

| Gộp | Tệp xung đột | Cách xử lý |
|---|---|---|
| `main` | `en.json`, `vi.json` | giữ khoá của cả hai bên; hai tệp phải cùng bộ khoá (có phép thử) |
| `main` | `MessagesPage.tsx`, `UsersPage.tsx` | giữ bố cục mới của `main`, đưa bộ lọc, góp ý và phần mới của handoff vào |
| `main` | `docs/08-so-loi.md` | giữ cả hai; số BUG trùng thì đánh số lại phần của handoff sau BUG-091 |
| wip | `RealBlueIdE2ETests.cs` | hai bên cùng sửa hai kiểm tra cũ (tiếng Anh mặc định, trả lời khi duyệt giấy phép): chọn một, giữ phần bỏ qua ca lâu của wip |
| wip | `Health.cs`, `Messages.cs`, `Operator.cs` | giữ cách lọc trong SQL (`PostRules.Visible`, `WithoutBody`, `GetIncidentForOperator`), thêm trường mới của handoff |
| wip | `OperatorPages.tsx`, `FakeProduct.cs` | giữ cả hai: khung sự cố tải riêng nội dung; bản giả trả lời theo hình dạng thật |

Sau khi gộp:

1. Khai endpoint của handoff (`/api/addins`, `/api/groups/{id}/mail`, góp ý bài đăng, chia sẻ yêu cầu giấy phép) vào `Phase11AccessTableTests` và `Phase11TenantIsolationTests`.
2. Tạo migration còn thiếu của handoff (góp ý bài đăng, loại email sức khoẻ) **sau** bốn migration trên, bằng `dotnet ef`, để snapshot đúng.
3. `docs/05`: handoff đặt add-in ở mục 9.2; không để hai mục cùng số.

**Bản add-in và thư nhóm của handoff còn thiếu** so với bản agent đã viết (bản đó không dùng, xem lại bằng `git show 43fc09c`, `git show e79a00a`; có trong lịch sử nhánh wip):

- Add-in: thêm bằng địa chỉ manifest (`manifestUrl`); tự triển khai (`DEPLOYED`) khác với cho tự cài (`AVAILABLE`); xem trước quyền trước khi lưu (`dryRun`); tìm và phân trang; đọc tên trước khi gỡ để nhật ký ghi tên.
- Thư nhóm: hiện `whoCanPost` và `otherExternalMembers` mà BlueMail trả về; nhật ký ghi số liên hệ thêm và bớt.
- Thẻ, cài đặt, báo cáo: nói rõ sản phẩm bản cũ còn thiếu phần nào.

## Chưa kiểm

- BlueMail, BlueChat, BlueDrive, BlueOffice **thật**: mới đọc mã, chưa chạy cùng nhau. Bảy ca `RealBlueIdE2ETests` cần chúng.
- Máy gửi thư thật, chứng chỉ ACME, `deploy/docker-compose.vm.yml`, build ảnh Docker bằng script bản cuối.
- Hai bản api thật chạy song song (đã thử bằng hai hàng đợi trong một tiến trình).
- Số đo tổ chức lớn lấy với bản giả trong bộ nhớ; BlueID thật có thêm thời gian mạng.

## Phải làm trước khi triển khai

1. `GITHUB_PACKAGES_TOKEN` (`read:packages`) ở máy build. Không ghi vào repo hay chat. Không có khoá vẫn thử được: `dotnet pack src/BlueID.AspNetCore` từ nhãn `v1.38.0` của BlueID ra một thư mục, restore bằng tệp cấu hình riêng **ngoài repo**.
2. Build Release, toàn bộ phép thử, `RealBlueIdE2ETests` với BlueID dev.
3. `deploy/upgrade.sh check`, rồi `upgrade`. Quay lui sau migration phải khôi phục bản sao lưu.

## Hung cần quyết

- Gộp `wip/cloud-export-role` vào `main`.
- `tenant.deleted`: hợp đồng BlueID bắt xoá dữ liệu của tổ chức; nhật ký BlueAdmin chỉ ghi thêm nên chưa xoá.
- Quyền còn hẹp hơn Microsoft: nhiều vai trò chưa gửi được yêu cầu hỗ trợ; quản trị ứng dụng không xem sức khoẻ dịch vụ; quản trị ứng dụng và người đọc báo cáo không xem nhật ký.
- Quyền còn rộng hơn: bốn vai trò (tên miền, vai trò đặc quyền, đọc báo cáo, đọc Message center) xem được sức khoẻ dịch vụ; bài về quyền riêng tư ai đọc Message center cũng thấy.
- `CLAUDE.md` còn cấm đọc mã của BlueID và bốn sản phẩm; hôm nay Hung đã cho đọc.

## Biết mà chưa sửa

- Billing: nhắc thanh toán gửi hai lần hoặc trả người nhận về cũ, xuất hoá đơn dừng ở 1.000 dòng mà không báo (bản sửa ở commit `9b76edf`, có trong lịch sử nhánh wip); yêu cầu mua gửi được hai lần.
- Tổ chức lớn: "Nhóm không có chủ" gọi BlueID khoảng 505 lần; "Người chưa có giấy phép thư" đọc hết danh sách; báo cáo mức sử dụng dừng ở khoảng 50.000 người mà không báo; thao tác hàng loạt lưu cả danh sách sau mỗi mục.
- Nhãn từ sản phẩm có thể còn tiếng cũ tới khi hết hạn đệm sau khi đổi ngôn ngữ: khoá đệm ở `Downstream.cs` không có ngôn ngữ; thêm `admin.Locale` vào khoá ở cả chỗ đọc và chỗ ghi.
- Chi tiết nhật ký còn hiện mã thô (`kind`, `MAIL`); biểu mẫu yêu cầu hỗ trợ ghi "EN", "VI" thay tên ngôn ngữ. Chưa kiểm ngôn ngữ ở hộp thoại mở từ hộp thoại khác, các bước sau của trình hướng dẫn, email.
- Email tóm tắt không kiểm lại vai trò: người đã mất quyền Message center vẫn nhận.
- Vai trò bị gỡ ở BlueID vẫn dùng được tối đa 12 giờ (B-56).
- Ô ứng dụng đang gõ mất nếu trang tải lại sau khi người khác sửa; tệp đính kèm gửi lại sau khi mất trả lời thì có hai bản.
- Khoá PEM đúng dạng nhưng chưa đăng ký ở BlueID vẫn qua `upgrade.sh check`; ảnh và bản sao lưu cũ không tự dọn.
- Còn khác Microsoft: kỳ báo cáo là dãy nút; thêm tên miền là hộp thoại rồi mới tới trang các bước.

## Chờ bên khác (không làm giả)

Chi tiết, ví dụ JSON và mã lỗi ở `docs/yeu-cau/` trên nhánh wip.

| Chờ ai | Chờ gì |
|---|---|
| BlueID | B-53 đến B-56; lọc nhóm không có chủ và người thiếu giấy phép |
| BlueMail | P-MAIL-19 đến 25 **đã có trong `main` của họ** (đọc ở `8312462`), thiếu phần di động ở 20 và 24: cần chạy cùng nhau |
| BlueChat | P-CHAT-20 đến 23 |
| BlueDrive | P-DRIVE-19 đến 23 |
| BlueOffice | P-OFFICE-15 (chưa có `/blueadmin/v1/addins`), 16, 17; 14 đã có trong `main` của họ |
| Nhà cung cấp thanh toán (D17) | hoá đơn thật, thư hoá đơn kèm tệp |
