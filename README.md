# BlueAdmin — Blue admin center

Trung tâm quản trị chung của bộ Blue (BlueID, BlueMail, BlueChat, BlueDrive/BlueSite): một cửa cho quản trị viên của khách hàng —
người dùng, nhóm, vai trò, giấy phép, tên miền, tình trạng dịch vụ, trung tâm thông báo, báo cáo, hỗ trợ, cài đặt tổ chức — tương đương
về **chức năng** với Microsoft 365 admin center. BlueAdmin không giữ dữ liệu nghiệp vụ của hệ thống khác; nó gọi API của chủ dữ liệu
thay mặt quản trị viên và dẫn sâu sang trang quản trị riêng của từng sản phẩm.

| Tài liệu | Nội dung |
|---|---|
| `PROMPT_BlueAdmin_ClaudeCode.md` | Đặc tả |
| `docs/00-quyet-dinh-ky-thuat.md` | Quyết định kỹ thuật |
| `docs/05-hop-dong-quan-tri.md` | **Hợp đồng quản trị sản phẩm 1.0** — các sản phẩm cài đặt |
| `docs/yeu-cau/` | Yêu cầu gửi BlueID (`B-…`) và từng sản phẩm (`P-…`) |
| `docs/doi-chieu-m365-admin.md` | Bảng đối chiếu với admin.microsoft.com (`A-xxx`) |

## Tiến độ

| Phase | Trạng thái |
|---|---|
| 0 — Hợp đồng, yêu cầu, khung đối chiếu | Xong (chủ sản phẩm duyệt song song) |
| 1 — Nền móng: BFF đăng nhập BlueID, điều hướng theo vai trò, bố cục, đa ngôn ngữ, nhật ký thao tác, lớp gọi hệ thống khác | Xong |
| 2 — Người dùng: danh sách, thêm (trình hướng dẫn), CSV, chi tiết, hàng loạt chạy nền | Xong (phần cần `/admin/v1` chờ BlueID B-02/B-03/B-15) |
| 3 — Nhóm, tài nguyên, vai trò | Xong (tạo/sửa nhóm chờ B-14, tài nguyên chờ B-02, gán vai trò chờ B-10) |
| 4 — Sản phẩm/giấy phép, yêu cầu mua, tên miền + DNS gộp, hướng dẫn cài đặt | Xong (ghế chờ B-11, nhóm giấy phép B-12, thao tác tên miền B-03) |
| 5 — Thẻ sản phẩm trong chi tiết người, trình nghỉ việc, cài đặt dịch vụ/bảo mật/hồ sơ tổ chức | Xong (chính sách BlueID chờ B-02/B-03) |
| 6 — Tình trạng dịch vụ (dò nền, sự cố tự động), trung tâm thông báo + thư tóm tắt, hỗ trợ, vùng người điều hành | Xong (dò sản phẩm chờ B-06, phiên hỗ trợ/danh sách tổ chức chờ B-07) |
| 7 — Báo cáo sử dụng gộp (biểu đồ, CSV, ẩn tên), trang chủ đầy đủ, tìm kiếm quản trị | Xong (báo cáo đăng nhập chờ B-13) |
| 8 — Tìm nhật ký kiểm toán gộp, việc nên làm, trung tâm quản trị chuyên sâu | Xong (nhật ký BlueID chờ B-13) |
| 9 — Hoàn thiện: Docker production + Caddy, chia nhỏ giao diện, rà bảo mật, tài liệu vận hành, rà bảng đối chiếu | Xong — stack chạy với BlueID dev; đăng nhập thật chờ đăng ký client (B-01) |

## Chạy ở máy dev

Cần: .NET SDK 10, Node 22, Docker; BlueID dev chạy ở `https://id.blue.test:54443/` (BlueID docs/12); biến `GITHUB_PACKAGES_TOKEN`
(read:packages) để tải gói `BlueID.AspNetCore`.

```bash
docker compose -f deploy/docker-compose.dev.yml -p blueadmin up -d     # PostgreSQL 55432, Valkey 55379, Mailpit 58025
cd web && npm ci && npm run build && cd ..                             # giao diện vào src/BlueAdmin.Api/wwwroot
dotnet run --project src/BlueAdmin.Api                                 # https://localhost:5301
```

Khoá riêng của client `blueadmin` (yêu cầu B-01): `deploy/dev/blueadmin-client.key.pem` (không commit, xem `deploy/dev/README.md`).
Cấu hình bằng biến môi trường tiền tố `BA_` (vd. `BA_BLUEID__ISSUER`, `BA_CONNECTIONSTRINGS__DB`, `BA_VALKEY`).
Thư (tóm tắt, sự cố, trả lời hỗ trợ): `BA_SMTPHOST`, `BA_SMTPPORT`, `BA_MAILFROM`, `BA_PUBLICURL` (liên kết trong thư) — để trống
`SmtpHost` thì không gửi thư, giao diện báo rõ. Việc nền (Hangfire, lược đồ `jobs`): dò tình trạng mỗi phút (`ProbeIntervalSeconds`,
`AutoIncidentAfter`), thư tóm tắt mỗi 15 phút; tắt bằng `BA_JOBSENABLED=false`.

Phát triển giao diện: `cd web && npm run dev` (cổng 5302, chuyển `/api` và `/signin` sang 5301).

## Production

`docker compose -f deploy/docker-compose.yml --env-file deploy/.env build --pull` rồi `… up -d` (Caddy + api + PostgreSQL + Valkey). Hướng dẫn đủ,
chạy với BlueID dev, sao lưu, nâng cấp, xử lý sự cố: [`docs/06-van-hanh.md`](docs/06-van-hanh.md).

## Kiểm thử

```bash
dotnet test BlueAdmin.slnx        # cần Docker: Testcontainers PostgreSQL + Valkey; BlueID giả và sản phẩm giả chỉ trong tests/
                                  # E2E (Category=E2E): cần web đã build (npm run build) và Chrome; BA_E2E_CHANNEL=chromium để dùng Chromium của Playwright
                                  # E2E-BlueID: BA_E2E_BLUEID_URL=https://localhost:55443 với BlueID dev thật (docs/06-van-hanh.md)
cd web && npx vitest run          # bản dịch đủ khoá, không màu/chuỗi viết thẳng, client API
```
