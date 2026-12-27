# Vận hành BlueAdmin (production)

## 1. Thành phần

| Dịch vụ | Ảnh | Vai trò |
|---|---|---|
| `caddy` | `caddy:2-alpine` | TLS (ACME, hoặc CA nội bộ khi `BA_SITE=localhost`), HTTP/2, HSTS, kiểm `/healthz` của `api` |
| `api` | `blueadmin/api` (Dockerfile ở gốc kho) | BFF .NET + giao diện React tĩnh; chạy người dùng `app` (không root), cổng 8080 chỉ trong mạng compose |
| `postgres` | `postgres:16-alpine` | Dữ liệu riêng của BlueAdmin (mục 5 đặc tả); migration tự chạy khi `api` khởi động |
| `valkey` | `valkey/valkey:8-alpine` | Phiên BFF, đệm ngắn, khoá chống chạy trùng — không lưu đĩa (mất thì người dùng đăng nhập lại) |

Việc nền (Hangfire, lược đồ `jobs` trong PostgreSQL) chạy trong `api`: dò tình trạng mỗi phút, thư tóm tắt mỗi 15 phút, nhắc hạn gói 01:00 UTC, nhắc nhóm không chủ 02:00 UTC. Chạy nhiều bản
`api` được (Hangfire khoá việc qua PostgreSQL); phiên dùng chung qua Valkey.

## 2. Chuẩn bị

1. **Đăng ký ở BlueID** (yêu cầu B-01): tài nguyên `BA_BLUEID_RESOURCE`, ứng dụng `blueadmin` (`private_key_jwt`) với
   `redirectUris = https://<BA_SITE>/signin-oidc`, `backchannelLogoutUri = https://<BA_SITE>/blueid/backchannel-logout`,
   `eventEndpoint = https://<BA_SITE>/blueid/events`.
2. **Khoá riêng** của client (EC P-256, PKCS#8), chỉ ở máy chủ:
   `openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out deploy/secrets/blueadmin-client.key.pem`,
   rồi `chmod 700 deploy/secrets && chmod 644 deploy/secrets/blueadmin-client.key.pem`: `openssl` tạo tệp 600, còn `api` không chạy bằng root
   nên không đọc được (log `Access to the path '/run/secrets/blueadmin_client_key' is denied`); thư mục 700 giữ khoá khỏi người dùng khác.
   Đưa JWK công khai (kid = `BA_BLUEID_KEYID`) cho người vận hành BlueID. Tệp được gắn vào container như Docker secret.
3. `cp deploy/.env.example deploy/.env` và điền. `BA_DB_PASSWORD` chỉ gồm chữ và số (`openssl rand -hex 24`); PostgreSQL chỉ nhận nó ở lần chạy đầu. `deploy/.env`, `deploy/secrets/`, `deploy/ca/*.crt` **không** commit.
4. Biến `GITHUB_PACKAGES_TOKEN` (read:packages) khi build: được truyền như BuildKit secret, không nằm trong lớp ảnh nào.
5. Thông báo đẩy (D20) không cần cấu hình; `api` phải ra được Internet cổng 443 tới `fcm.googleapis.com`, `*.push.services.mozilla.com`, `*.notify.windows.com`, `*.push.apple.com`. Đổi khoá client (bước 2) thì quản trị viên bật lại thông báo trên thiết bị của họ.

## 3. Chạy

```bash
export GITHUB_PACKAGES_TOKEN=...            # chỉ cần khi build
# --pull: ảnh nền .NET luôn là bản vá mới nhất (ảnh cũ trong cache từng đóng runtime 10.0.15, CVE-2026-128145)
docker compose -f deploy/docker-compose.yml --env-file deploy/.env build --pull
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d
docker compose -f deploy/docker-compose.yml --env-file deploy/.env ps
curl -fsS https://$BA_SITE/healthz          # {"status":"OPERATIONAL"}
```

**Với BlueID dev** (BlueID docs/12 §3): lấy CA gốc của Caddy dev rồi dùng lớp phủ vào mạng `blueid-dev_bidnet`:

```bash
docker exec blueid-dev-caddy-1 cat /data/caddy/pki/authorities/local/root.crt > deploy/ca/blueid-dev-root.crt
# deploy/.env: BA_SITE=localhost, BA_BLUEID_ISSUER=https://id.blue.test:54443/, BA_BLUEID_RESOURCE=https://api.admin.blue.test
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.blueid-dev.yml --env-file deploy/.env build --pull
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.blueid-dev.yml --env-file deploy/.env up -d
# https://localhost:55443/
```

Lớp phủ thêm `host.docker.internal` cho `api`: sản phẩm dev chạy trên máy (BlueID docs/12 §3) khai `__BASEURL=https://host.docker.internal:<cổng>`
hoặc theo tên miền dev của sản phẩm. BlueID dev phải đang chạy (`dev-run.sh web` và `api` — BlueID docs/12 §2), không thì trang lỗi
đăng nhập có mã `blueid_unreachable`.

E2E với BlueID thật (tài khoản mẫu BlueID docs/12 §5):

```bash
BA_E2E_BLUEID_URL=https://localhost:55443 dotnet test tests/BlueAdmin.IntegrationTests --filter Category=E2E-BlueID
# BA_E2E_BLUEID_PASSWORD nếu mật khẩu mẫu khác mặc định
# BA_E2E_OPERATOR_USER=e2e-operator@blue.test: người điều hành chỉ có ở BlueID dev (B-21, mật khẩu mẫu) — thiếu thì bài trang người điều hành bỏ qua
# BlueID dev gửi sự kiện tới http://localhost:5400/blueid/events (cổng của api trong docker-compose.blueid-dev.yml); thiếu thì phần gỡ vai trò của bài đối tác đỏ
# BA_E2E_MAIL_API=http://127.0.0.1:54025: thêm bài gói có ứng dụng và thư nhận nhóm (Mailpit của BlueID dev); products.env cần một khối SAMPLE (RESOURCE=https://sample.blue.test:54443/api, SKUS__0=sample.standard, không BASEURL); API của BlueAdmin cần BA_SMTPHOST=host.docker.internal và BA_SMTPPORT=54026 (cổng SMTP của Mailpit đó)
# BA_E2E_LONG=1: thêm bài làm mới thẻ sau 14,5 phút
# Trên Linux: đặt BA_E2E_CHANNEL=chromium; tiến trình BlueID phải nghe địa chỉ của docker0 (172.17.0.1) để Caddy dev tới được
# BA_E2E_MAIL=1: thêm bài BlueMail thật (P-MAIL) — cần API dev của BlueMail ở cổng 5080 (`cd ../BlueMail && sh scripts/dev-run.sh api`, đặt BM_BLUEID_KEY_FILE và BM_BLUEID_CA_FILE theo CLAUDE.md của BlueMail)
# BA_E2E_DRIVE=1: thêm bài BlueDrive thật (P-DRIVE) — cần API dev của BlueDrive ở cổng 5132 (products.env BASEURL host.docker.internal:5132; BlueDrive docs/chuyen-sang-blueid.md "Chạy dev với BlueID"); đăng nhập admin@acme.test (BA_E2E_DRIVE_ADMIN để đổi); thêm BA_E2E_DRIVE_LEAVER và BA_E2E_DRIVE_RECEIVER (sub người thử của BlueDrive) để chạy thật `transferFiles` (202 + thao tác)
# BA_E2E_OFFICE=1: thêm bài BlueOffice thật (P-OFFICE) — cần API dev của BlueOffice ở cổng 5300 (products.env khối OFFICE, BASEURL host.docker.internal:5300); đăng nhập admin@acme.test (BA_E2E_OFFICE_ADMIN để đổi)
# BA_E2E_CHAT=1: thêm bài BlueChat thật (P-CHAT) — API dev của BlueChat phải nghe 0.0.0.0:5180; BA_E2E_CHAT_ADMIN đổi người đăng nhập, BA_E2E_MAIL_API và web dev (BA_E2E_CHAT_WEB, mặc định cổng 5173; BlueDrive: BA_E2E_DRIVE_WEB, 5200) cho bài khách trong nhóm, BA_E2E_CHAT_LEAVER (sub người thử của BlueChat) để chạy thật `removeFromTeams`
```

Chứng chỉ riêng chỉ được thêm làm gốc tin cậy (`BA_BLUEID__CAFILE`); kiểm chứng chỉ không bao giờ bị tắt.

## 4. Cấu hình (biến `BA_…`)

| Biến | Ý nghĩa |
|---|---|
| `BA_SITE` | Tên máy công khai; cũng là `AllowedHosts` và gốc liên kết trong thư |
| `BA_BLUEID_ISSUER`, `BA_BLUEID_RESOURCE`, `BA_BLUEID_CLIENTID`, `BA_BLUEID_KEYID` | Hợp đồng BlueID 1.22 |
| `BA_BLUEID_ADMINURL` | Cổng quản trị BlueID, hiện ở "Trung tâm quản trị chuyên sâu" |
| `BA_BLUEID_CLICLIENTID` | (BlueID 1.31) máy khách công khai cho script, mặc định `blueadmin-cli`; trống = tắt script. Người vận hành BlueID khai máy khách này trong `BID_PRODUCT_CLIENTS_FILE` (`{ "type": "public", "clientId": "blueadmin-cli", "resource": <BA_BLUEID_RESOURCE>, "deviceCode": true }`) |
| `BA_PLATFORMADMINURL` | Trang quản trị nền tảng BlueID, hiện ở tổng quan người điều hành |
| `BA_SMTPHOST`, `BA_SMTPPORT`, `BA_MAILFROM` | Thư sự cố, tóm tắt, trả lời hỗ trợ; trống = không gửi (giao diện báo rõ) |
| Sản phẩm | `BA_PRODUCTS__0__KEY`, `__NAME`, `__RESOURCE`, `__SCOPE`, `__BASEURL`, `__ADMINCENTERURL`, `__SKUS__0` … trong `deploy/products.env` (chép từ `products.env.example`, không đưa vào git; compose nạp nếu có) |
| Cổng thanh toán (D17) | `BA_BILLING__BASEURL`, `__RESOURCE`, `__SCOPE` (mặc định `billing.admin`), `__PORTALNAME` — hợp đồng `docs/07-hop-dong-thanh-toan.md`; đặt trong `deploy/products.env`. Trống = trang hoá đơn báo "Chưa cấu hình" |
| `BA_JOBSENABLED` | `false` tắt việc nền ở một bản `api` (đặt trong `deploy/.env`) |
| `BA_ALLOWNEWERSCHEMA` | `true` cho ảnh cũ chạy trên CSDL đã được bản mới migrate (mục 6); đặt trong `deploy/.env`; mặc định tắt |

### Script gọi API quản trị (A-009)

1. `POST {issuer}connect/device` với `client_id=blueadmin-cli`, `scope=openid offline_access admin.center`, `resource=<BA_BLUEID_RESOURCE>`.
2. Người quản trị mở `verification_uri` và nhập mã (MFA, truy cập có điều kiện như trên web).
3. Script hỏi `POST {issuer}connect/token` với `grant_type=urn:ietf:params:oauth:grant-type:device_code` tới khi có thẻ; giữ refresh token
   (xoay vòng) để lấy thẻ mới.
4. Gọi `https://<BA_SITE>/api/...` với `Authorization: Bearer <thẻ>`; mô tả ở `GET /api/openapi.json`. Không cần cookie hay `X-BA-CSRF`.
   Cùng quyền (vai trò của chính người đó), kiểm tra và nhật ký như trang web; thao tác nhạy cảm cần đăng nhập trong 10 phút gần nhất
   (`reauth_required` → làm lại bước 1).
   Danh sách trả về bị cắt ở giới hạn thì câu trả lời có tiêu đề `X-BA-More: true` (yêu cầu hỗ trợ, bài đăng) hoặc `"more": true` (người dùng).

BlueAdmin đổi thẻ của script (Token Exchange) cho `/admin/v1`, `/directory/v1` (BlueID 1.32, B-27: `directory.read`/`directory.readwrite`,
ghi theo vai trò của chính người đó) và các sản phẩm — mỗi API một lần đổi. Cần BlueID ≥ 1.32; BlueID cũ hơn từ chối đổi `directory.*`
thì phần đọc/ghi danh bạ (người dùng, nhóm, thành viên) báo "chưa cấu hình", khi đó người vận hành nền tảng có thể đặt luật đổi thẻ
`PUT /admin/v1/platform/exchange-rules` `{ "from": <BA_BLUEID_RESOURCE>, "to": "{issuer}directory", "scopes": ["directory.read", "directory.readwrite"] }`.

## 5. Sao lưu, khôi phục

- Chỉ PostgreSQL cần sao lưu (nhật ký thao tác có chuỗi băm, yêu cầu hỗ trợ và tệp đính kèm, bài thông báo, sự cố, tuỳ chọn).
  `deploy/upgrade.sh backup` sao lưu vào `deploy/backups/` và đọc lại thử bản sao lưu; bằng tay:
  `docker compose -f deploy/docker-compose.yml exec postgres pg_dump -U blueadmin -Fc blueadmin > blueadmin-$(date +%F).dump`.
- Khôi phục bằng tay: dừng `api`, chạy `docker compose … exec -T postgres pg_restore -U blueadmin -d blueadmin --clean --if-exists --exit-on-error < <tệp>.dump`
  vào container mới (thiếu `--if-exists` thì báo hàng trăm lỗi "does not exist" và mã 1 dù dữ liệu vào đủ), rồi khởi động `api`.
- Sau khôi phục, kiểm chuỗi nhật ký: `GET /api/audit/verify` (quản trị viên có quyền đọc nhật ký).
- Valkey không cần sao lưu. Khoá bảo vệ dữ liệu (cookie) nằm trong Valkey: mất thì mọi người đăng nhập lại.

## 6. Nâng cấp và quay lui

Dùng `deploy/upgrade.sh` (đọc `deploy/.env`; thêm tệp compose bằng `BA_COMPOSE_FILES=deploy/docker-compose.yml:deploy/docker-compose.blueid-dev.yml`):

```bash
git pull
deploy/upgrade.sh check      # chỉ kiểm, không đổi gì: cấu hình compose, khoá client, postgres, chỗ trống cho sao lưu, GITHUB_PACKAGES_TOKEN
deploy/upgrade.sh upgrade    # giữ ảnh đang dùng (blueadmin/api:pre-<mốc>), build --pull, in migration sẽ áp, sao lưu, chạy, chờ /healthz
deploy/upgrade.sh list       # các mốc: bản sao lưu và ảnh giữ lại
deploy/upgrade.sh rollback <mốc>   # khôi phục bản sao lưu của mốc, chạy ảnh giữ ở mốc, chờ /healthz
```

- Sao lưu nằm ở `deploy/backups/blueadmin-<mốc>.dump` (đọc lại **hết tệp** bằng `pg_restore -f -` trước khi đi tiếp, ghi lại tối đa ba lần); dọn tay khi không cần.
- Hỏng trước bước chạy (build, đọc CSDL, sao lưu): `api` cũ vẫn chạy và `BA_IMAGE` vẫn trỏ ảnh cũ. Hỏng sau đó: `rollback <mốc>` như script in ra.
- `rollback` khôi phục vào CSDL tạm `blueadmin_restore` rồi mới đổi chỗ, nên khôi phục hỏng thì bản đang chạy còn nguyên; cần chỗ trống cho thêm một bản CSDL.
- Script chỉ tạo lại `api`. Bản mới có đổi `deploy/Caddyfile` thì chạy thêm `docker compose … restart caddy`; đổi `docker-compose.yml` thì `… up -d`.
- Migration chạy khi `api` khởi động. Trước khi chạy, script in báo cáo chỉ đọc
  `docker compose … run --rm --no-deps api migrations` → `{"known", "applied", "pending", "unknown"}`.
- **Ảnh cũ trên lược đồ mới bị chặn**: nếu CSDL có migration mà ảnh không biết (quay lui mà không khôi phục bản sao lưu), `api`
  dừng ngay với lỗi `The database holds migrations this build does not know…` (lệnh `migrations` trả mã 3). Cách đúng là
  `rollback <mốc>` (mất các thay đổi sau nâng cấp — nhật ký thao tác sau mốc cũng mất, nên chỉ quay lui khi bản mới hỏng). Chỉ khi biết
  chắc các migration mới chỉ **thêm** bảng/cột, có thể đặt `BA_ALLOWNEWERSCHEMA=true` để chạy ảnh cũ trên CSDL mới.
- Sau quay lui: kiểm chuỗi nhật ký `GET /api/audit/verify`.
- Diễn tập (2026-12-12, bản cài thử `-p blueadmin-trial`, ảnh `blueadmin-trial/api`, cổng riêng):
  1. Cài `4defb0f` (8 migration; gói nâng lên 10.0.16 chỉ trong bản thử vì bản gốc không còn build được sau CVE-2026-128145), ghi dấu dữ liệu.
  2. `upgrade` → báo `pending: [FavoriteSetupSteps]`, áp, `/healthz` OPERATIONAL, 9 migration; ghi dấu thứ hai.
  3. `rollback <mốc>` → CSDL về đúng bản sao lưu (8 migration, chỉ còn dấu trước nâng cấp), ảnh cũ chạy, `/healthz` OPERATIONAL.
  4. `upgrade` lần hai → lại đúng một migration chờ, chạy tốt.
  5. Thêm một migration "của bản mới hơn" vào CSDL → `api` từ chối khởi động với thông báo trên, `migrations` trả mã 3; gỡ dòng đó → `api` tự lên lại.
  Lỗi tìm được khi diễn tập và đã sửa: `BA_CLIENT_KEY_FILE` dạng `D:/…` bị coi là đường dẫn tương đối.
- Diễn tập (2026-12-26, máy tạm, chỉ dữ liệu thử; **gói BlueID thay thế và BlueID giả**, không phải bản thật): `main` (22 migration) →
  `agent/round2` (24 migration).
  - Cài mới; nạp 50 yêu cầu hỗ trợ kèm tệp, 5 sự cố, tuỳ chọn, thư tóm tắt, 120 dòng nhật ký (3 chuỗi). `upgrade` báo đúng hai migration chờ;
    dữ liệu cũ giữ nguyên (so mã băm từng bảng), ba chuỗi nhật ký nguyên vẹn, chỉ sự cố hẹn giờ trong tương lai chưa xoá có `notice_pending`.
  - `upgrade` lần hai: không còn migration chờ. `rollback`: về đúng 22 migration và dữ liệu trước nâng cấp. Ảnh cũ trên lược đồ mới: bị chặn, `migrations` trả mã 3;
    với `BA_ALLOWNEWERSCHEMA=true` thì chạy. `Down()` của hai migration rồi `Up()` lại: dữ liệu nguyên vẹn, ảnh cũ chạy được ở lược đồ đã hạ.
  - Cố ý làm hỏng: build lỗi, ảnh mới không khoẻ, sai mật khẩu CSDL, sai/không đọc được khoá, đầy đĩa sao lưu, bản sao lưu cụt, khôi phục hỏng giữa chừng, postgres tắt,
    thiếu `.env` hay biến bắt buộc: đều có thông báo rõ và bản cũ còn chạy hoặc quay lui được.
  - Đã sửa: hỏng trước bước chạy để lại `latest` trỏ ảnh mới; không in lý do; khôi phục hỏng làm mất CSDL đang chạy; `api` đang dừng thì không giữ ảnh;
    chờ `/healthz` cần Caddy của stack nên luôn báo hỏng với `docker-compose.vm.yml`; `BA_ALLOWNEWERSCHEMA`, `BA_JOBSENABLED` trong `.env` không tới `api`;
    bản sao lưu dở vẫn có trong `list`; Caddy còn trả 503 tới 15 giây sau khi `api` đã lên (nay khoảng 3 giây); đọc sai `.env` có dấu nháy hay xuống dòng kiểu Windows.
  - Phép thử script, không cần Docker: `bash tests/deploy/upgrade.test.sh`.

### Bản thật trên máy dùng chung BlueStar (2026-12-14)

Máy dùng chung có Caddy riêng (`~/proxy`, giữ cổng 80/443 và chứng chỉ), không swap, RAM trống ít. Vì vậy BlueAdmin chạy theo cách sau:

- Mã nguồn: `~/BlueAdmin` (bản clone của repo). Lớp phủ `deploy/docker-compose.vm.yml` tắt Caddy của stack và giới hạn RAM
  (api 512 MB, postgres 256 MB, valkey 96 MB; lúc chạy dùng khoảng 170 MB). Lệnh compose gói trong `~/BlueAdmin/ba.sh`.
- Bí mật chỉ có trên máy: `deploy/.env` (600) và `deploy/secrets/` (thư mục 700). Tệp khoá ở 644 vì api không chạy bằng root.
  Khoá công khai (kid `blueadmin-prod-1`) đã gửi cho người vận hành BlueID (B-01 bản thật).
- Tên miền: `admin.bluestar.com.vn` (`BA_SITE`) và `api.admin.bluestar.com.vn` (identifier `BA_BLUEID_RESOURCE`; sản phẩm gọi
  `/api/launcher/tiles` ở đây). Hai tên vào cùng api; tên thứ hai được đổi `Host` sang `BA_SITE` (`deploy/vm/blueadmin.caddy`).
- Caddy chung: mạng `blueadmin_default` có trong `~/proxy/docker-compose.yml` (bản sao lưu `docker-compose.yml.bak-truoc-them-blueadmin-*`)
  và được nối bằng `docker network connect`, không tạo lại Caddy. Khi bản ghi DNS đã trỏ về máy thì bật site:
  `mv ~/proxy/sites/blueadmin.caddy.cho-dns ~/proxy/sites/blueadmin.caddy`, rồi `caddy validate` và `caddy reload` trong `proxy-caddy`
  (đã bật 2026-12-14: chứng chỉ Let's Encrypt cho cả hai tên, `/healthz` OPERATIONAL từ ngoài).
- Không build trên máy dùng chung. Build ảnh ở máy dev rồi chuyển sang:
  `docker save blueadmin/api:<sha> | gzip | ssh … 'gunzip | docker load'`, gắn tag `latest`.
  Trước khi chạy ảnh mới, sao lưu CSDL: `./ba.sh exec -T postgres pg_dump -U blueadmin -Fc blueadmin > deploy/backups/<mốc>.dump`, rồi kiểm mã trả về 0 của
  `./ba.sh exec -T postgres pg_restore -f - < deploy/backups/<mốc>.dump > /dev/null` (`pg_restore -l` không phát hiện bản bị cụt).
  Sau đó chạy `./ba.sh up -d --no-build api`.
  Kiểm tra: `docker exec proxy-caddy wget -qO- --header "Host: admin.bluestar.com.vn" http://blueadmin-api-1:8080/healthz`.
- Quay lui:
  - Về ảnh trước: `docker tag blueadmin/api:<sha cũ> blueadmin/api:latest && ./ba.sh up -d --no-build api`. Nếu có migration mới,
    khôi phục bản sao lưu như mục 6.
  - Gỡ hẳn: đổi tên tệp site về `.cho-dns` rồi `caddy reload`, `docker network disconnect blueadmin_default proxy-caddy`, chép bản sao
    lưu đè lên `~/proxy/docker-compose.yml`, rồi `./ba.sh down`. Không dùng `-v` nếu còn muốn giữ dữ liệu.

## 7. Bảo mật đã rà (Phase 9)

- BFF: trình duyệt chỉ có cookie `__Host-` HttpOnly SameSite=Lax; thẻ BlueID ở máy chủ (Valkey).
- Mọi yêu cầu ghi cần tiêu đề CSRF; mọi endpoint khai quyền (phép thử quét); quyền kiểm ở máy chủ và ở hệ thống đích.
- CSP `script-src 'self'`, `frame-ancestors 'none'`, `form-action` chỉ tới BlueID; `nosniff`, `Referrer-Policy: no-referrer`, HSTS.
- `X-Forwarded-*` chỉ được tin từ mạng riêng/loopback (Caddy) — IP trong nhật ký không giả được từ ngoài.
- Tệp đính kèm: ≤ 10 MB, loại cho phép, tên làm sạch, luôn tải xuống (không hiển thị trong trang).
- CSV xuất: ô bắt đầu bằng `= + - @` được vô hiệu (chống chèn công thức). Báo cáo ẩn tên áp cả vào CSV.
- Liên kết từ sản phẩm chỉ nhận `https` (hoặc `http` loopback khi dev).
- Đăng nhập: BlueID từ chối/không tới được → trang lỗi có mã ổn định (`blueid_invalid_client`, `blueid_unreachable`), không 500.

## 8. Xử lý sự cố

| Triệu chứng | Nguyên nhân thường gặp |
|---|---|
| Caddy 503 "no upstreams" | `api` chưa lên (migration, thiếu biến bắt buộc) hoặc `/healthz` trả 400 vì `BA_SITE` khác `Host` |
| Log `api`: `The database holds migrations this build does not know` | Ảnh cũ trên CSDL đã nâng cấp — `deploy/upgrade.sh rollback <mốc>` (mục 6) |
| `/signin-error?code=blueid_invalid_client` | Client `blueadmin` chưa đăng ký ở BlueID (B-01) hoặc sai `BA_BLUEID_CLIENTID` |
| `blueid_unreachable`, lỗi chứng chỉ trong log | Sai `BA_BLUEID_ISSUER`, chưa vào mạng của BlueID, hoặc thiếu CA riêng (`BA_BLUEID__CAFILE`) |
| Trang hiện "Chờ BlueID (B-xx)" | Chức năng cần một yêu cầu BlueID chưa cài — xem `docs/yeu-cau/B-blueid.md` |
| Một sản phẩm báo "không tới được" | Sản phẩm hỏng/chậm (thời gian chờ 3 s); các phần khác vẫn chạy; tình trạng dịch vụ mở sự cố tự động |
