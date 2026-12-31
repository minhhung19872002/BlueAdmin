# Bàn giao

## Trạng thái 2026-12-31 (mới nhất)

- `main` nối BlueID 1.90 (B-53, B-54, B-55, B-62): GitHub Actions 18/18, bốn bài `RealBlueIdE2ETests` đạt với BlueID dev. Đã lên bản thật 2026-12-31 (`b9d13c4`, docs/11 mục "Đã deploy"); chạy được với BlueID 1.89. BlueID bản thật lên 1.90 cùng ngày (`2b0273b`, phiên BlueID báo).
- `withoutLicense` (người còn hộp thư mà thiếu giấy phép): chạy được với BlueID và BlueMail dev, trả rỗng. Phiên Mail báo 47 hộp thư khoá vì `license_removed`, chủ chưa từng có trong lượt đồng bộ danh bạ; tra hai người trong số đó thì BlueID đã xoá cả hai, nên không hiện là đúng. `mailboxUsage` vẫn liệt kê hộp thư sau khi gỡ giấy phép, không thời hạn (phiên Mail báo). Chưa thử ca có người phải hiện ra: dữ liệu mẫu chưa có ca nào được biết.
- BlueOffice (phiên Office báo): P-OFFICE-14, 18 đã cài, chưa triển khai; 15, 16, 17, 19 chưa làm; Hung giao phiên Office trên máy này (2026-12-31).
- Hung quyết 2026-12-31: chưa thêm ngôn ngữ (tạm thời tiếng Anh, giữ bản tiếng Việt đang có); BlueChat, BlueDrive, BlueOffice có hỏi khảo sát, làm giống Microsoft (P-CHAT-25, P-DRIVE-25, P-OFFICE-19).
- Thanh toán làm giống Microsoft (Hung quyết 2026-12-31, D27): phần BlueAdmin và hợp đồng docs/07 1.1 đã xong, chưa lên bản thật. Còn thiếu: tài khoản ở nhà cung cấp, bảng giá, dịch vụ cổng thanh toán, và cách cổng tăng ghế ở BlueID.
- Còn chờ Hung: nhà cung cấp thanh toán (D17) và bảng giá. Chờ bên khác: như danh sách 2026-12-28 ngay dưới.

## Trạng thái 2026-12-28 (trước đó; phần "Bàn giao phiên cloud" bên dưới là bản ngày 26/12, giữ để tra)

Phiên trên máy dừng theo lời Hung (phiên tổng hợp chuyển). Không còn việc dở, không có gì chưa push.

- **Nhánh:** `main` chứa hết. `wip/cloud-handoff`, `wip/cloud-export-role`, `wip/home-billing`, `wip/ra-dac-ta` đều đã nằm trong `main`; không nhánh nào giữ việc dở.
- **Bản thật:** `abd2c9e` ở admin.bluestar.com.vn từ 2026-12-28 (docs/11, mục "Đã deploy"). Các commit sau đó chỉ sửa tài liệu. Chưa ai đăng nhập thử ở bản mới.
- **Phép thử:** GitHub Actions xanh trên mã đang chạy thật (lượt 52108979348 ở `338bbaf`, 18/18; sau đó chỉ đổi tài liệu). Thử thật với BlueID, BlueMail, BlueChat, BlueDrive bản dev: đạt.
- **So với Microsoft 365** (docs/11): 202 Có, 11 Một phần, 20 Cố ý khác, 70 ngoài phạm vi, trên 303.
- **Chưa thử:** BlueOffice thật (`BlueOffices_reports_settings_audit_and_records_answer_for_real`, API dev cổng 5300 đang tắt); chặn khách ở bản thật; tạo hộp dùng chung và phòng ở bản thật.
- **Lỗi còn lại:** không có lỗi mới; các giới hạn đã biết ở mục "Biết mà chưa sửa" bên dưới.

**Chờ Hung:**

1. Danh sách ngôn ngữ thêm ngoài Anh, Việt (M-020; khoảng 3.554 chuỗi mỗi ngôn ngữ).
2. Ai làm P-OFFICE-14 đến 17 của BlueOffice (M-203, 204, 238, 261, 273, 274).
3. Có cho BlueChat, BlueDrive, BlueOffice hỏi khảo sát NPS không (P-CHAT-25, P-DRIVE-25, P-OFFICE-19). BlueMail đang bật theo mặc định.
4. Nhà cung cấp thanh toán (D17).

**Chờ bên khác:** M-239 chờ sản phẩm có tính năng đang thử đầu tiên; M-271 chưa có nguồn số liệu sức khoẻ thiết bị.

# Bàn giao phiên cloud

Cập nhật 2026-12-26. Phiên cloud dừng ở đây; làm tiếp trên máy của Hung. Số lỗi (BUG-…) xem `docs/08-so-loi.md`.

## Nhánh

| Nhánh | Nội dung |
|---|---|
| `main` | Mọi phần của phiên cloud: web, máy chủ, phép thử, script `deploy/`. **Bốn migration.** |
| `wip/cloud-export-role` | Đã gộp vào `main` ngày 2026-12-26 theo lời Hung; không dùng nữa |
| `wip/cloud-handoff` | Của phiên trên máy: `main` + giấy phép/Billing, add-in, thư nhóm, bộ lọc và góp ý Message center. Đã gộp `main` (`e0f27e3`). **Thêm một migration.** Chưa gộp vào `main` |

## Phép thử

Chạy trên máy cloud với gói `BlueID.AspNetCore` 1.38.0 thật (tự đóng gói từ nhãn `v1.38.0`, ngoài repo) và BlueID, sản phẩm giả trong `tests/`.

| | `main` trước khi gộp (`37a23da`) | Sau khi gộp phần máy chủ (`main` hiện nay) |
|---|---|---|
| Build | 0 lỗi, 0 cảnh báo | 0 lỗi, 0 cảnh báo |
| Unit, hợp đồng | 29/29, 11/11 | 29/29, 11/11 |
| Tích hợp | 193/193 | 295/295 |
| Web | 357/357 | 374/374 |
| E2E | 195/195: lượt đầu 182, 13 ca đỏ đã sửa và chạy lại xanh | 196/197 |
| `RealBlueIdE2ETests` với BlueID thật (`949ef2e`) | chưa chạy | 13 đạt, 0 đỏ, 8 bỏ qua (cần sản phẩm thật, và ca chạy lâu) |

- Ca E2E đỏ sau khi gộp: `Reads_invoices_and_goes_to_the_providers_page…` (1366 px) hết giờ chờ mạng yên dù không còn yêu cầu nào mở. Chạy lại riêng 5 lượt đều xanh; **chưa rõ nguyên nhân**, chưa sửa.
- Lượt BlueID thật chạy trên `e81a9bf`, trước khi gộp bản sửa sao đánh giá.

**Dựng lại BlueID thật trên máy tạm:** SDK 10.0.405, hoặc nới `global.json` trong một bản sao và build với `-p:TreatWarningsAsErrors=false`;
`127.0.0.1 id.blue.test` trong `hosts`; client `blueadmin` (khoá EC P-256, `https://localhost:55443/signin-oidc`) và client công khai `blueadmin-cli`
(device code); chứng chỉ gốc của Caddy vào `deploy/ca/`; biến `BA_E2E_BLUEID_URL`, `BA_E2E_BLUEID_PASSWORD`, `BA_E2E_OPERATOR_USER`,
`BA_E2E_OPERATOR_PASSWORD`, `BA_E2E_MAIL_API`, `BA_E2E_CHANNEL`; ca lâu cần `BA_E2E_LONG=1`.

## Có gì mới

**Giao diện và triển khai**

- Bố cục và thứ tự thao tác theo tài liệu công khai của trung tâm quản trị Microsoft 365: menu trái, nút bánh răng, trang chủ, thanh lệnh khi chọn người, khung người dùng, trình hướng dẫn, tên miền, sức khoẻ dịch vụ, Message center.
- Ngôn ngữ và múi giờ: không trang nào lẫn hai thứ tiếng (có phép thử mở mọi trang bằng cả hai).
- Lỗi và lý do đăng nhập thất bại của BlueID hiện bằng chữ, không còn mã thô.
- `deploy/upgrade.sh`: bước nào hỏng thì bản cũ vẫn chạy được; quay lui khôi phục sang bản bên cạnh trước (cần thêm đĩa); tệp sao lưu chỉ chủ tài khoản đọc được. **Bản sao lưu cũ phải tự `chmod 600`.**

**Máy chủ**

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

## `wip/cloud-handoff`: đã gộp và kiểm trên máy của Hung

Chạy với gói `BlueID.AspNetCore` thật từ GitHub Packages, Windows, 2026-12-26.

| Việc | Kết quả |
|---|---|
| `7509871` (gộp `f087bec`), 23 bước: web, Release, unit, hợp đồng, tích hợp, E2E, axe, độ rộng màn hình | đạt hết |
| `RealBlueIdE2ETests` với BlueID dev `580879b` (hợp đồng 1.81), trên `7509871` | 14 đạt, 0 đỏ; 7 bỏ qua vì cần BlueMail, BlueChat, BlueDrive, BlueOffice thật. Ca chạy lâu (`BA_E2E_LONG`) chưa chạy |
| `wip/cloud-export-role` `e4f7815` trong worktree riêng, không sửa mã | Release và Debug 0 lỗi 0 cảnh báo; unit 29/29, hợp đồng 11/11, tích hợp 295/295, web 374/374, E2E 197/197 |
| `aad642f` (gộp `e0f27e3`, thêm BUG-094, BUG-095): Release, unit 29/29, hợp đồng 11/11, tích hợp 300/300, E2E với BlueID và sản phẩm giả, axe, độ rộng 320–1920 px | đạt hết |
| `aad642f`, web | 376/376, sau khi nới hạn giờ của `largeTenant.test.tsx` lên 30 giây (ca này quá 5 giây khi máy bận) |
| `RealBlueIdE2ETests` sau khi gộp, image dựng từ `45a8569`, BlueID dev | 14 đạt, 0 đỏ (`Profile_card_owner…` chạy riêng với sản phẩm mẫu `sample.standard`; ca lâu `BA_E2E_LONG` chạy riêng, 15 phút); 7 bỏ qua vì cần sản phẩm thật |

- Ca `Reads_invoices_and_goes_to_the_providers_page…` mà phiên cloud ghi đỏ: xanh ở lượt `e4f7815` trên máy này.
- Migration `20261226085617_MessageFeedbackDetails` (cột `health_kinds`, `not_relevant`, `feedback_comment`) tạo lại bằng `dotnet ef` sau bốn migration trên; `has-pending-model-changes` báo khớp. **Stack dev trên máy đã áp bản này trước bốn migration kia**, EF sẽ áp nốt phần thiếu. Đã diễn tập trên bản sao dữ liệu của stack dev: nâng từ cả hai trạng thái (đã có bản này trước, và `20261223205520_OrgMessages`), quay lui năm migration rồi nâng lại; không bảng nào mất dòng, lược đồ cuối giống nhau. Chưa diễn tập với bản sao dữ liệu production.
- Hai sửa lỗi Billing của `9b76edf` (nhắc thanh toán gửi hai lần, xuất hoá đơn cắt ở 1.000 dòng) đã có: BUG-092, BUG-093; yêu cầu mua không còn gửi trùng: BUG-095; `Phase11BillingReviewTests`.
- Endpoint mới đã khai trong `Phase11AccessTableTests` và `Phase11TenantIsolationTests`. Riêng sửa, gỡ add-in chưa thử chéo tổ chức, vì BlueOffice không nối trong bộ phép thử đó.
- Add-in của BlueOffice chưa thử với BlueOffice thật: họ chưa có API (P-OFFICE-15).

**Add-in và thư nhóm của handoff so với bản agent đã viết** (`git show 43fc09c`, `git show e79a00a`; bản đó không dùng):

- Đã có: quyền và máy chủ ngoài của add-in hiện trước khi thêm; `whoCanPost`, `otherExternalMembers` của nhóm; nhật ký ghi số liên hệ thêm, bớt và tên add-in do máy chủ đọc từ BlueOffice.
- Cố ý không có, theo khuôn đã chốt với BlueOffice (docs/05 mục 9.2): tự triển khai (`DEPLOYED`), thêm bằng địa chỉ manifest, `dryRun`, phân trang. Muốn có phải đổi hợp đồng trước.
- Chưa có: thẻ, cài đặt, báo cáo nói rõ sản phẩm bản cũ còn thiếu phần nào.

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

- `tenant.deleted`: hợp đồng BlueID bắt xoá dữ liệu của tổ chức; nhật ký BlueAdmin chỉ ghi thêm nên chưa xoá.
- Quyền còn hẹp hơn Microsoft: nhiều vai trò chưa gửi được yêu cầu hỗ trợ; quản trị ứng dụng không xem sức khoẻ dịch vụ; quản trị ứng dụng và người đọc báo cáo không xem nhật ký.
- Quyền còn rộng hơn: bốn vai trò (tên miền, vai trò đặc quyền, đọc báo cáo, đọc Message center) xem được sức khoẻ dịch vụ; bài về quyền riêng tư ai đọc Message center cũng thấy.
- `CLAUDE.md` còn cấm đọc mã của BlueID và bốn sản phẩm; hôm nay Hung đã cho đọc.

## Biết mà chưa sửa

- Tổ chức lớn: "Nhóm không có chủ" gọi BlueID khoảng 505 lần và "Người chưa có giấy phép thư" đọc hết danh sách khi BlueID cũ hơn 1.90; báo cáo mức sử dụng dừng ở khoảng 50.000 người (từ 2026-12-27 trang báo rõ là đếm thiếu). Thao tác hàng loạt lưu cả danh sách sau mỗi mục: giữ như vậy, tối đa 500 mục và nhờ thế máy tắt giữa chừng vẫn biết mục nào đã xong.
- Chi tiết nhật ký: tên trường và tên dịch vụ đã có chữ (2026-12-27); giá trị khác giữ như lúc ghi.
- Vai trò bị gỡ ở BlueID mất hiệu lực ngay khi có sự kiện của BlueID 1.85 (B-56); BlueID bản thật trước 1.85 thì vẫn tới 12 giờ.
- Khoá PEM đúng dạng nhưng chưa đăng ký ở BlueID vẫn qua `upgrade.sh check`; ảnh và bản sao lưu cũ không tự dọn.

## Chờ bên khác (không làm giả)

Chi tiết, ví dụ JSON và mã lỗi ở `docs/yeu-cau/`.

| Chờ ai | Chờ gì |
|---|---|
| BlueID | B-53 đến B-56; lọc nhóm không có chủ và người thiếu giấy phép |
| BlueMail | P-MAIL-19 đến 25 **đã có trong `main` của họ** (đọc ở `8312462`), thiếu phần di động ở 20 và 24: cần chạy cùng nhau |
| BlueChat | P-CHAT-20, 21, 23, 24 **đạt khi thử cùng bản dev** (2026-12-27); 22 Chat tự thử ở `AdminCenterTests` (đặt `BC_RECORDING_DEPLOYED=false`), không thử cùng được vì bản dev có máy ghi; còn 25 |
| BlueDrive | P-DRIVE-19 đến 24 **đạt khi thử cùng bản dev** (2026-12-27) và đã lên bản thật 2026-12-28; P-DRIVE-25 |
| BlueOffice | P-OFFICE-15 (chưa có `/blueadmin/v1/addins`), 16, 17; 14 đã có trong `main` của họ |
| Nhà cung cấp thanh toán (D17) | hoá đơn thật, thư hoá đơn kèm tệp |
