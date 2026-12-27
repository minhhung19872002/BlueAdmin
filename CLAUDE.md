# CLAUDE.md — BlueAdmin

Đặc tả gốc: `PROMPT_BlueAdmin_ClaudeCode.md` (đọc hết trước khi sửa). Làm tuần tự theo mục 12, **không dừng chờ duyệt** (D13).

## Quy tắc cứng
- BlueAdmin là **lớp gộp**: không bảng người dùng/nhóm/giấy phép/tên miền/hộp thư. Đọc/ghi qua API của chủ dữ liệu.
- Chỉ dựa vào hợp đồng: BlueID `D:\Source\BlueID\docs\05`, `11`, `12` (hợp đồng 1.42; BlueAdmin dùng `/admin/v1` từ 1.23) và `docs/05-hop-dong-quan-tri.md` của BlueAdmin.
  **Không** đọc mã/CSDL của BlueID, BlueMail, BlueChat, BlueDrive. Thiếu → thêm dòng ở `docs/yeu-cau/` (B-/P-), đánh dấu `Chờ …`.
- Không stub/mock/TODO trong mã bàn giao. BlueID giả và sản phẩm giả **chỉ** trong `tests/`.
- Mọi lời gọi ra ngoài qua `IDownstream` (D3); mọi thao tác ghi = một dòng `audit.admin_actions`.
- Mọi endpoint khai quyền (`[RequireAdminRole]`/`[AllowAnonymous]`); không chuỗi hiển thị ngoài `web/src/i18n/*.json`; không màu viết thẳng.
- Sau mỗi chức năng: cập nhật `docs/doi-chieu-m365-admin.md`.
- Commit `phase-N: …`, push `main` khi mọi phép thử xanh.

## Lệnh
- Build/test: `dotnet build BlueAdmin.slnx` · `dotnet test BlueAdmin.slnx` (cần Docker cho Testcontainers); mọi phép thử không cần sản phẩm khác chạy trên GitHub Actions khi push `main` hoặc `wip/cloud-handoff` (`.github/workflows/tests.yml`, khoảng 1 giờ)
- Web: `cd web && npm ci && npm run build && npx vitest run`
- Dev: `docker compose -f deploy/docker-compose.dev.yml -p blueadmin up -d` rồi `dotnet run --project src/BlueAdmin.Api`
- Production: `docker compose -f deploy/docker-compose.yml --env-file deploy/.env build --pull` rồi `… up -d`; nâng cấp/quay lui: `deploy/upgrade.sh` (thêm `-f deploy/docker-compose.blueid-dev.yml` khi chạy với BlueID dev) — xem `docs/06-van-hanh.md`
- Bản Release phải build sạch (`dotnet build -c Release`): analyzer coi cảnh báo là lỗi; thư mục Migrations là mã sinh (`.editorconfig`).
- Gói BlueID: biến `GITHUB_PACKAGES_TOKEN` (read:packages), `nuget.config` ở gốc.
