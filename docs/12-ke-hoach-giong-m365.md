# Kế hoạch làm cho giống Microsoft 365 admin center

Ngày 2026-12-27, theo yêu cầu của Hung. Mã M-… ở `docs/11-so-sanh-m365-admin.md`. Phạm vi: 13 mục `Một phần` và 30 mục `Cố ý khác`.
Xong mục nào thì sửa trạng thái ở `docs/11`, `docs/doi-chieu-m365-admin.md` và đánh dấu ở đây.

## Đợt 0 — Gộp nhánh

- [x] Chạy lại toàn bộ phép thử trên `wip/cloud-handoff`, gộp vào `main` (2026-12-27, `698e2ab`, GitHub Actions xanh cả 18 phần). Các đợt sau làm từ `main`.

## Đợt 1 — BlueAdmin tự làm được, không chờ ai

- [x] M-203: thêm add-in bằng địa chỉ manifest. Máy chủ BlueAdmin tải tệp (chỉ https, chặn địa chỉ nội bộ, giới hạn dung lượng) rồi gửi nội dung như hiện nay; hợp đồng 9.2 không đổi.
- [x] M-188: đính kèm tệp vào lời nhắc; bảng theo dõi các yêu cầu đã chuyển lên kỹ thuật.
- [x] M-271: đối chiếu lại từng trang chi tiết của Adoption Score, bổ sung phần dữ liệu hiện có cho phép.
- [x] M-245: đối chiếu lại trang Setup, thêm các bước tính được từ nguồn hiện có.
- [x] M-063: gửi thông tin đăng nhập qua thư, **không kèm mật khẩu**.
- [ ] M-020: vá phần ngôn ngữ chưa kiểm (đã xong 2026-12-27: thư gửi đi, các bước của trình hướng dẫn, hộp thoại mở từ hộp thoại khác), rồi thêm ngôn ngữ theo danh sách Hung chọn (3.554 chuỗi mỗi ngôn ngữ). Hung quyết 2026-12-31: tạm thời chỉ tiếng Anh, chưa thêm ngôn ngữ nào; bản tiếng Việt đang có giữ nguyên.
- [x] Khác biệt nhỏ ghi ở `BAN-GIAO-CLOUD.md`: bộ chọn kỳ báo cáo, trình tự thêm tên miền.

## Đợt 2 — Cần sản phẩm khác làm phần của họ

- [ ] M-203, M-204: BlueOffice làm API add-in (P-OFFICE-15).
- [ ] M-261: BlueOffice tách số liệu web, máy tính, di động (P-OFFICE-16).
- [ ] M-273, M-274: BlueOffice hiện thông điệp (P-OFFICE-17); BlueMail đã làm (P-MAIL-25), cần thử cùng nhau.
- [ ] M-238: thử đầu cuối ô ứng dụng với BlueOffice (P-OFFICE-14).
- [ ] M-290: khảo sát NPS. Hợp đồng 10.5 và phần kết quả ở BlueAdmin đã xong; chờ sản phẩm hỏi người dùng (P-MAIL-28, P-CHAT-25, P-DRIVE-25, P-OFFICE-19).
- [ ] M-151, M-158, M-160, M-174, M-175, M-181: thanh toán trực tuyến (D27). Phần BlueAdmin xong 2026-12-31; chờ nhà cung cấp, bảng giá và dịch vụ cổng thanh toán (docs/07 1.1).
- [ ] M-271, phần sức khoẻ thiết bị: chưa sản phẩm nào có số liệu này.

## Đợt 3 — 30 mục "Cố ý khác"

| Lý do | Mục | Số | Làm giống được không |
|---|---|---|---|
| Chưa chọn nhà cung cấp thanh toán, không giữ thẻ (D17, A-046) | M-151, 153, 158, 160, 165, 174, 175, 226 (và M-181 ở mục Một phần) | 8 | Được, sau khi chọn nhà cung cấp. Thẻ vẫn nhập ở trang của họ |
| Mỗi tổ chức một tài khoản thanh toán; gói do người điều hành quản | M-164, 177, 178 | 3 | Được, cùng lúc với nhóm trên |
| Không có "nhóm Microsoft 365" (nhóm có hộp thư, tệp, chat chung) | M-104, 119, 131, 260 | 4 | BlueID xong (1.84) và phần BlueAdmin xong (2026-12-27); BlueMail, BlueChat và BlueDrive đạt khi thử cùng trên bản dev; BlueMail và BlueDrive đã lên bản thật (2026-12-28), BlueChat chưa ghi nhận |
| BlueID chỉ gán vai trò quản trị cho người | M-111, 138 | 2 | Xong, đạt với BlueID dev thật (2026-12-27); BlueID bản thật đã có (1.89, 2026-12-27), BlueAdmin chờ deploy |
| Quan hệ đối tác để đợt sau (D16) | M-206, 207, 208 | 3 | BlueAdmin đã viết theo hợp đồng 1.87 (2026-12-27); thử cùng BlueID dev 1.89 đạt trọn vòng, gồm đăng nhập lại ở khách và trở về nhà; BlueID bản thật đã có (1.89), BlueAdmin chờ deploy |
| Mọi tổ chức nhận bản mới cùng lúc | M-239 | 1 | Trang cài đặt đã xong (2026-12-27); chờ từng sản phẩm đọc kênh phát hành |
| Không có chợ ứng dụng bên thứ ba | M-155, 157, 172 | 3 | Chỉ khi mở chợ ứng dụng |
| Không quản lý thiết bị, không có bộ cài trên máy | M-094, 219, 295 | 3 | Chỉ khi có sản phẩm quản lý thiết bị |
| Không bán tên miền (D16) | M-191, 196 | 2 | Chỉ khi hợp tác với nhà đăng ký tên miền |
| ServiceNow: Microsoft đã bỏ từ tháng 5/2025 | M-189 | 1 | Không nên làm |

21 mục đầu làm được khi có đủ điều kiện ở cột cuối; 9 mục sau cần sản phẩm hoặc dịch vụ chưa có.

Hung bảo làm hết các đợt và phối hợp với các phiên khác (2026-12-27). Đã ghi yêu cầu: vai trò cho nhóm B-57, đối tác B-58, nhóm cộng tác B-59 (P-MAIL-27, P-CHAT-24, P-DRIVE-24), kênh phát hành B-60.

## Hung cần quyết

1. Nhà cung cấp thanh toán (mở khoá 11 mục của đợt 3 và M-181).
2. Thêm những ngôn ngữ nào.

70 mục `Ngoài phạm vi` (Copilot, Agents, Viva, Windows…) không nằm trong kế hoạch này: Blue chưa có sản phẩm tương ứng để quản trị.
