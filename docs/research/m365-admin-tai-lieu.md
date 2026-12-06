# Tài liệu tham chiếu: hành vi Microsoft 365 admin center (để so sánh parity với BlueAdmin)

- Ngày đọc: **2026-12-06**
- Nguồn: chỉ **learn.microsoft.com** (không truy cập admin.microsoft.com, không dùng trí nhớ).
- Quy ước: tên UI của Microsoft giữ nguyên tiếng Anh trong dấu ngoặc kép / in đậm. Mục nào tài liệu **không đề cập** thì ghi rõ "Không thấy trong tài liệu đã đọc" — tuyệt đối không suy diễn.
- Lưu ý chung: nhiều trang nhấn mạnh nguyên tắc "least privilege" — Global Administrator chỉ dùng cho tình huống khẩn cấp.

---

### A-001 — Bố cục admin center: navigation, simplified vs dashboard view, top bar

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/manage/search-in-the-mac (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/enterprise/view-service-health (đọc 2026-12-06, phần chọn ngôn ngữ)
- Hành vi M365:
  - Truy cập: admin.microsoft.com, hoặc từ app launcher chọn **"Admin"** (chỉ hiện nếu user có quyền admin). Không phải admin sẽ thấy thông báo "You don't have permission to access this page or perform this action".
  - Left navigation (dashboard view) gồm các mục: **Home, Copilot, Users, Teams and groups, Roles, Resources, Billing, Support, Settings, Setup, Reports, Health, Admin centers**.
  - **"Show all"**: chọn để hiện toàn bộ menu điều hướng (nhiều bài hướng dẫn ghi "select **... Show all**" nếu không thấy mục như Settings, Reports, Teams & Groups).
  - Có thể "expand the headings" trong navigation menu để xem thêm mục con.
  - Collapse/pin navigation: **Không thấy trong tài liệu đã đọc** (không có mô tả thao tác thu gọn hay ghim mục).
  - Hai chế độ xem: **"Simplified view"** (cho tổ chức nhỏ, tác vụ phổ biến) và **"Dashboard view"** (thiết lập phức tạp hơn). Chuyển đổi bằng một nút ở phía trên admin center; "Most users will see the Dashboard view".
  - Simplified view: phía trên hiển thị "top actions for you" (tùy theo những gì đã thiết lập: tạo tài khoản, dùng Teams, thiết lập email, cài Office). Dưới **"Your organization"** có các tab: **Users** (danh sách người dùng, thêm user, reset password, menu "three dots (more actions)"), **Teams** (tạo/quản lý team), **Products** (thêm sản phẩm, thêm license, sửa license/phương thức thanh toán), **Upcoming changes** (thông báo tính năng mới), **Learn** (video/bài viết).
  - Top bar:
    - Search box nằm "in the banner area at the top of the admin center", phím tắt **Alt+S** (xem A-003).
    - Settings icon góc trên phải → **"Language and time zone"** → "View all" để đổi ngôn ngữ ưa thích (theo trang Service health).
    - Profile: chọn tên/icon góc trên phải → **"View Account"**, **"Sign out"** (theo trang Reset passwords, mục reset mật khẩu của chính admin — https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/reset-passwords).
    - Notifications bell: **Không thấy trong tài liệu đã đọc**.
  - Help: **"Help & support"** (icon headphones) ở góc dưới bên phải (simplified view) / **"Need help"** (dashboard view); nút **"Give feedback"** cạnh "Need help?" ở cuối mọi trang; có thể nhận pop-up survey.
  - Admin center được bản địa hóa 40 ngôn ngữ (bao gồm Vietnamese - vi).
  - Targeted release admin thấy giao diện mới trước, nên giao diện có thể khác bài viết.

### A-002 — Home page: cards thêm/bớt/sắp xếp

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/enterprise/view-service-health (đọc 2026-12-06)
- Hành vi M365:
  - Home là landing page, nơi "you'll see where to manage users, billing, service health, and reports".
  - Thêm card: chọn **"Add card"**, chọn dấu cộng (+) cạnh card muốn thêm, xong thì đóng cửa sổ.
  - Sắp xếp: chọn và **kéo-thả** card tới vị trí mong muốn.
  - Xóa card: chọn "three dots (more actions)" trên card → **"Remove"**.
  - Card **Service health** trên Home dashboard cho biết có sự cố dịch vụ đang hoạt động hay không và link tới trang Service health chi tiết.
  - Danh sách đầy đủ các card có sẵn (Users, Billing, Domains, Message center, Recommendations/"Suggested", support, training/setup): **Không thấy danh mục chi tiết trong tài liệu đã đọc** — tài liệu chỉ mô tả cơ chế Add card/Remove/kéo-thả và card Service health.
  - Simplified view không có card mà có tab (xem A-001).

### A-003 — Search box của admin center

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/manage/search-in-the-mac (đọc 2026-12-06)
- Hành vi M365:
  - Có trên mọi trang, ở banner phía trên; phím tắt **Alt+S**.
  - Phải là admin mới search được; kết quả **giới hạn theo quyền admin** của người đăng nhập (VD SharePoint admin không thấy khu vực nào thì cũng không thấy trong search).
  - Kết quả chia theo category:
    - **Users**: tìm theo display name, last name, first name, username, primary email, email aliases. Chọn tên để sửa chi tiết; menu "three dots (more actions)" cạnh tên cho phép **reset password** ngay từ kết quả. Khớp chính xác theo các thuộc tính (gõ sai chính tả sẽ không ra; gõ một phần như "Jus" vẫn ra). Để khớp chính xác: tìm theo primary email hoặc username.
    - **Copilot**: các thiết lập admin Copilot.
    - **Groups**: tìm theo group name hoặc group email; chọn để sửa group từ bất kỳ trang nào.
    - **Actions**: các thao tác thường dùng ("verb"), VD "reset password", "delete a user".
    - **Navigation**: điều hướng nhanh tới trang (VD gõ "RBAC" → trang Roles).
    - **Settings**: thiết lập cấp ứng dụng, dịch vụ đã mua, security & privacy.
    - **Domain**: link nhanh tới trang overview của domain.
    - **Documentation**: bài viết trợ giúp liên quan.
  - Có mục **"Send us feedback"** cho trải nghiệm search.
  - Shared mailboxes cũng được liệt kê là một category có thể search.

### A-010 — Active users: filter, chọn cột, export CSV, bulk actions

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/add-users (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/manage/assign-licenses-to-users (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/reset-passwords (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/get-help-with-domains/remove-a-domain (đọc 2026-12-06)
- Hành vi M365:
  - Đường dẫn: **Users > Active users**.
  - Sắp xếp theo cột; **"Choose columns"** → chọn cột → **"Save"**.
  - **"Filter set"**: danh sách view chuẩn (không sửa/xóa được): Billing admins, Global admins, Guest users, Helpdesk admins, Licensed users, Service support admins, Unlicensed users, User admins, Users with errors.
    - >2.000 user: một số view chuẩn hiển thị không sắp xếp; dùng ô search.
    - "Billing admins" không xuất hiện nếu không mua Microsoft 365 trực tiếp từ Microsoft.
  - Custom filter (custom user view): **"Filter set" > "New filter"** mở pane **"Custom filter"**, nhập tên, chọn điều kiện, **"Add"**.
    - Tối đa **50 custom user views**; tạo bởi user management admin; mọi admin đều thấy/thay đổi được (hiện trong Filter set).
    - Nhiều điều kiện = AND (user khớp tất cả).
    - Điều kiện: **Domain**, **Sign-in status** (allowed/blocked), **Location** (country/region), **Assigned product license**, department, city, state/province, country/region, job title.
    - "Other conditions": **Synchronized users only**, **Users with errors**, **Unlicensed users**, **Unlicensed users with Exchange mailboxes or archives**.
    - Sửa: Filter set > Custom filters set > chọn filter > Filter set > **"Edit filter"** → **"Save"**; xóa: ellipsis (...) > **"Delete"**.
  - Bulk actions có trong tài liệu:
    - **Reset password** cho nhiều user: chọn checkbox cạnh "Display name" để chọn tất cả, bỏ chọn chính mình; tối đa **40 users mỗi lần**; không thể reset mật khẩu của chính mình cùng lúc.
    - **"Manage product licenses"** cho nhiều user: "Assign more: Keep the existing licenses and assign more" hoặc **"Unassign all"**.
    - **"Change domains"** cho nhiều user (đổi domain username).
    - **Delete user** nhiều user: chọn nhiều → three dots (more actions) → "Delete user".
  - **Export CSV danh sách user từ Active users: Không thấy trong tài liệu đã đọc** (chỉ có "Export admin list" trong Roles, và Export trong Usage reports).
  - Thêm user mới: "Add a user" (A-011), "Add multiple users" (A-012).

### A-011 — Wizard "Add a user"

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/add-users (đọc 2026-12-06)
- Hành vi M365:
  - Quyền: **License Administrator hoặc User Administrator**. Nên mua license trước.
  - Lối vào: Dashboard view → **Users > Active users > "Add a user"**; Simplified view → nút **"Add user"** ở đầu trang hoặc trong tab Users dưới "Your organization".
  - Bước 1 **"Set up the basics"**: First name, family name, Display name, Username; **Domains** (chọn domain cho username, VD jakob@contoso.com); **Password settings**:
    - **"Automatically create a password"** (mặc định chọn); bỏ chọn thì phải nhập strong password.
    - **"Require this user to change their password when they first sign in"** (mặc định chọn).
    - Chọn **"Next"**.
  - Bước 2 **"Assign product licenses"**: chọn location (usage location) và license; nếu hết license vẫn có thể thêm user và mua thêm license; mở **"Apps"** để bật/tắt từng app.
  - Bước 3 **"Optional settings"**: mở **"Roles"** để biến user thành admin; mở **"Profile info"** để thêm thông tin.
  - Bước 4 **"Review and finish"**: xem lại, sửa → **"Finish adding"**.
  - Trang hoàn tất: **"Print"** thông tin đăng nhập (bản cứng/PDF) để chia sẻ an toàn; gửi email chứa thông tin hữu ích giúp user bắt đầu; tùy chọn **lưu cấu hình thành template**; thêm user khác hoặc **"Close"**.
  - Ghi chú: từ 30/08/2024 Microsoft bỏ khả năng gửi thông tin tài khoản + mật khẩu qua email từ admin center; khuyến nghị in ra PDF (theo trang Reset passwords).
  - Nếu không gán role admin, user có "user role" (không có quyền admin) — theo https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/assign-admin-roles.

### A-012 — Thêm nhiều user bằng CSV

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/add-users (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/enterprise/add-several-users-at-the-same-time (đọc 2026-12-06)
- Hành vi M365:
  - **Users > Active users > "Add multiple users"**.
  - **"Add list of users"**: chọn nhập theo từng dòng trên trang, hoặc **"I'd like to upload a CSV with user information"**.
  - Tải CSV mẫu: trống hoặc có dữ liệu ví dụ. **Không đổi tiêu đề cột hay thứ tự cột**; bắt buộc có User Name và Display Name cho mỗi user.
  - Header mẫu: `User Name,First Name,Last Name,Display Name,Job Title,Department,Office Number,Office Phone,Mobile Phone,Fax,Alternate email address,Address,City,State or Province,ZIP or Postal Code,Country or Region`.
  - Chọn **"Browse"** → file → **"Open"**; (theo trang Enterprise) chọn **"Verify"**: lỗi file hiển thị trong panel, có thể **tải log file**.
  - **"Licenses"** / **"Set user options"**: chọn location, license, apps áp dụng cho tất cả user mới; (trang Enterprise) đặt **sign-in status**.
  - **"Review and finish adding multiple users"** → **"Add users"**.
  - **"View your result"** (trang Enterprise): gửi kết quả cho mình hoặc user khác (**mật khẩu dạng plain text**); xem số user đã tạo và có cần mua thêm license không.
  - Giới hạn số dòng tối đa trong CSV: **Không thấy trong tài liệu đã đọc**.
  - Phương án khác: PowerShell; Microsoft Entra Connect sync (chỉ tạo tài khoản, phải gán license sau); migrate mailbox từ Exchange (mailbox bị disable sau 30 ngày grace nếu không có license).

### A-013 — Pane chi tiết user: reset password, block sign-in, sign out, MFA, username, aliases, manager, groups

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/reset-passwords; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/remove-former-employee-step-1; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/change-a-user-name-and-email-address; https://learn.microsoft.com/en-us/microsoft-365/admin/email/add-another-email-alias-for-a-user; https://learn.microsoft.com/en-us/entra/identity/authentication/howto-mfa-userstates (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Mở: Users > Active users > chọn user → flyout. Tab được nhắc trong tài liệu: **Account**, **Licenses and Apps**, **Mail**, **OneDrive**.
  - **Reset password**: chọn user → **"Reset password"** → tự sinh hoặc tự đặt mật khẩu, chọn có bắt đổi khi đăng nhập lần đầu → **"Reset password"** → có thể **Print**/PDF → **"Close"**. Quyền: **Password Administrator** (trang Reset passwords); trang offboarding nêu User Administrator hoặc Helpdesk Administrator. Không còn gửi mật khẩu qua email (từ 30/08/2024).
  - **"Sign out of all sessions"** (tab Account): user bị yêu cầu đăng nhập lại **trong vòng 1 giờ** hoặc khi rời trang hiện tại (access token sống 1 giờ). Outlook on the web có thể chưa sign out ngay cho tới khi đổi tile/refresh. Sign out admin khác cần **Global Administrator**.
  - **"Block sign-in"**: trang "Block sign-in" → **"Block this user from signing in"** → **"Save changes"**. Có thể mất **tới 24 giờ** để có hiệu lực; muốn chặn ngay thì reset password.
  - **Đổi username/email**: tab Account → **"Manage username and email"** → sửa **Username**, chọn **Domains** → **"Done"**/"Save changes". Quyền: User Administrator. Lỗi "We're sorry, the user couldn't be edited..." = thiếu quyền. Lỗi tham số "EmailAddresses" = tenant/domain mới chưa setup xong (tới 4 giờ). User đồng bộ từ AD on-prem: một số trường chỉ sửa được ở AD.
  - **Display name / contact**: **"Manage contact information"** → **"Save changes"**.
  - **Aliases**: dưới **"Aliases"** → "Manage username and email" → nhập alias ở Username, chọn domain, **"Add"** → **"Save changes"**. Tối đa **400 aliases/user**, không tốn phí. Có thể mất **tới 24 giờ** để cập nhật. Tùy chọn không hiện nếu user chưa có license. Quyền: vai trò Exchange (VD Exchange Administrator). Alias phải dùng domain trong danh sách.
    - Đặt alias làm primary: **Không có bước cụ thể trong trang đã đọc** (chỉ có ghi chú: nếu mua qua GoDaddy/partner thì không đặt primary được trong admin center).
  - **Manage roles** (dưới Roles trong flyout) — xem A-030.
  - **MFA**: tài liệu M365 khuyến nghị security defaults/Conditional Access; per-user MFA (legacy) quản lý ở Microsoft Entra admin center: Identity > Users > All users > **"Per-user MFA"** → chọn user → **"Enable MFA"** / **"User MFA settings"**; trạng thái Disabled / Enabled / Enforced; quyền ít nhất **Authentication Policy Administrator**.
    - Nút "reset MFA"/"require re-register MFA" trong pane user của M365 admin center: **Không thấy trong tài liệu đã đọc**.
  - **Manager**, **Groups membership** trong pane user: **Không thấy trong tài liệu đã đọc**.
  - Forwarding email: tab **Mail > "Manage email forwarding"** (xem A-017).
  - OneDrive: tab **OneDrive > "Create link to files"** (xem A-017).

### A-015 — Deleted users: khôi phục trong 30 ngày, xóa vĩnh viễn

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/restore-user (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/delete-a-user (đọc 2026-12-06)
- Hành vi M365:
  - Quyền: **User Administrator**.
  - **Users > Deleted users** → chọn user (chọn nhiều được) → **"Restore user"** → làm theo hướng dẫn đặt mật khẩu → **"Restore"** → **"Print"** thông tin đăng nhập → gán lại license nếu cần → báo user mật khẩu đã đổi.
  - Restore trong **30 ngày**: tài khoản và mọi dữ liệu liên quan được khôi phục, mailbox khôi phục đầy đủ; user đăng nhập bằng tài khoản cũ.
  - Không thấy user trong Deleted users → có thể đã quá hạn; liên hệ support (support cũng cho biết còn bao lâu để restore).
  - **Username conflict** (đã tạo user mới cùng username): hủy restore và đổi tên user đang hoạt động, hoặc nhập primary email mới cho user khôi phục → "Restore". Nếu nhiều user restore lỗi: thông báo lỗi, xem **log**, restore từng user.
  - **Proxy address conflict**: các proxy address xung đột **tự động bị gỡ** khỏi user được khôi phục.
  - Cần đủ license để gán lại.
  - User đồng bộ AD on-prem: xóa/restore phải làm ở AD.
  - **Xóa vĩnh viễn thủ công ("permanent delete") trong M365 admin center: Không thấy trong tài liệu đã đọc** (chỉ nói sau 30 ngày dữ liệu bị xóa vĩnh viễn).

### A-016 — Guest users: danh sách, mời, xóa

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/about-guest-users (đọc 2026-12-06)
- Hành vi M365:
  - Xem: left nav > mở **Users** > **"Guest users"**.
  - Guest được thêm qua Teams, SharePoint hoặc Microsoft Entra External ID tự động xuất hiện trong danh sách Guest users; thêm trong Entra admin center cũng hiện ở đây.
  - Khi guest đã ở trong danh sách, có thể **gỡ quyền truy cập** của họ tại đây.
  - Quyền thêm guest: role tạo được user trong directory, tối thiểu **Guest Inviter** hoặc **User Administrator**.
  - Mời guest: tài liệu chỉ dẫn sang Microsoft Entra External ID ("add a guest") và "add guests in bulk"; **nút Invite trực tiếp trên trang Guest users: Không thấy trong tài liệu đã đọc**.
  - Guest access cho Microsoft 365 Groups **bật mặc định**; có thể bật/tắt cho cả tổ chức hoặc từng group.
  - Guest dự họp, xem tài liệu, chat trong Teams được mời.

### A-017 — Offboarding nhân viên nghỉ việc

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/remove-former-employee; ...-step-1; ...-step-4; ...-step-5; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/delete-a-user (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Chuỗi 7 bước: (1) chặn đăng nhập; (2) lưu nội dung mailbox; (3) wipe & block thiết bị di động; (4) forward email hoặc chuyển thành shared mailbox; (5) cấp quyền OneDrive/Outlook cho người khác; (6) gỡ/xóa license; (7) xóa tài khoản.
  - Bước 1: **Reset password** + **"Sign out of all sessions"** (hiệu lực ≤1 giờ); **"Block sign-in"** (≤24 giờ). Quyền: User Administrator / Helpdesk Administrator; sign out admin khác cần Global Admin. Chặn email ở Exchange admin center: Recipients > Mailboxes > mailbox > "Manage email apps settings" → tắt Outlook desktop (MAPI), Exchange web services, Mobile (Exchange ActiveSync), IMAP, POP3, Outlook on the web → Save.
  - Bước 4 — Forward: Active users > user > tab **Mail** > **"Manage email forwarding"** → **"Forward all emails sent to this mailbox"**, nhập **"Forwarding email address"**, chọn có **giữ bản sao** trong mailbox cũ → **"Save changes"**. Chỉ email *mới* được forward. **Không được xóa tài khoản** khi dùng forwarding/shared mailbox. Mailbox inactive vì compliance thì forward/convert không hoạt động. Nhắc hủy các cuộc họp của user (phòng/thiết bị bị giữ chỗ).
  - Bước 4 — Convert to shared mailbox: giữ toàn bộ email/lịch; không cần license nếu **< 50 GB**; có thể convert ngược lại. Quyền: Microsoft 365 Backup Administrator hoặc User Administrator.
  - Bước 5 — OneDrive: Active users > user > **OneDrive** > "Get access to files" > **"Create link to files"** → mở link, tải xuống hoặc **"Move to"/"Copy to"**. Chỉ chuyển phiên bản mới nhất. Không hỗ trợ multi-geo. Cấp quyền cho người khác: SharePoint admin center > More features > User profiles > Manage User Profiles > "Manage site collection owners". Outlook: export/import .pst.
  - Bước 6 — Gỡ license: email/contacts/calendar giữ **30 ngày** rồi xóa vĩnh viễn; nếu không xóa tài khoản thì OneDrive vẫn truy cập được sau 30 ngày.
  - Bước 7 — Delete user (wizard): chọn user → trang **"Delete user"** chọn xử lý license (gỡ license & bớt khỏi subscription — không làm được nếu mua qua Partner/VL hoặc giữa chu kỳ cam kết), email (cấp quyền cho người khác → **convert sang shared mailbox**; gợi ý đổi display name, bật automatic replies, dọn aliases), OneDrive (cấp quyền cho người khác; mặc định giữ **30 ngày**, sau đó vào site collection recycle bin **93 ngày**, restore cần PowerShell) → **"Delete user"**. Quyền đầy đủ cho wizard: User admin + SharePoint admin + Exchange admin.
  - Xóa user nhưng **vẫn trả tiền license** cho tới khi Billing admin giảm số license (Billing > Your products > subscription > "Remove licenses").
  - Lỗi "User cannot be deleted. Please try again later." → tài khoản đang có forwarding hoặc đã là shared mailbox.

### A-020 — Groups: loại, wizard tạo, members/owners, xóa/khôi phục

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/create-groups/compare-groups; https://learn.microsoft.com/en-us/microsoft-365/admin/create-groups/create-groups; https://learn.microsoft.com/en-us/microsoft-365/admin/create-groups/restore-deleted-group; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/about-admin-roles (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Loại group (khu vực Groups): **Microsoft 365 Groups**, **Distribution groups**, **Security groups**, **Mail-enabled security groups**, **Shared mailboxes**, **Dynamic distribution groups**.
  - Bảng mail-enabled / dynamic membership (Entra ID): M365 Groups (Yes/Yes), Distribution (Yes/No), Security (No/Yes), Mail-enabled security (Yes/No), Shared mailbox (Yes/No), Dynamic distribution (Yes/No — thuộc tính định nghĩa trong Exchange admin center, thành viên tính lại mỗi lần gửi mail).
  - Ràng buộc: M365 Group không là thành viên của distribution/security group; security group có thể chứa users hoặc devices; mail-enabled security không chứa devices và không dynamic.
  - Wizard tạo M365 group: **Teams & groups > Active teams & groups > "Add Microsoft 365 group"** → **Basics** (tên, mô tả) → **Owners** (một hoặc nhiều) → **Members** → **Settings** (email address duy nhất, privacy option, có thêm Microsoft Teams không) → review → **"Create group"** → **"Close"**. Domain email đổi được sau khi tạo.
  - Thêm thành viên: chọn group → tab **Membership** > **Members** > **"Add members"** → **"Save"**.
  - Owner xóa được mọi email trong Group inbox; member chỉ xóa được hội thoại do mình khởi tạo (Outlook on the web).
  - Quyền theo loại group (trích): Global Admin CRUD tất cả; User Admin CRUD M365 & Security (không sửa thuộc tính Exchange), chỉ Read distribution/mail-enabled; Exchange Admin CRUD M365/Distribution/Mail-enabled; Groups Administrator CRUD M365 & Security; Billing/Service Support/AI Admin chỉ Read.
  - Xóa/khôi phục: group xóa được giữ **30 ngày** (soft-delete). Khôi phục: **Groups > Deleted groups** → chọn → **"Restore group"** (Groups administrator). Owner cũng tự restore được trong Outlook on the web. Khôi phục: đối tượng Entra, email addresses, inbox/calendar, SharePoint site, OneNote, Planner, Teams, Viva Engage, Power BI classic workspace. Có thể mất **tới 24 giờ**; đợi **ít nhất 1 giờ** trước khi gửi mail tới group (tránh NDR 550 5.1.10). Trang này chỉ áp dụng Microsoft 365 groups.
  - Viva Engage connected groups phải tạo trong Viva Engage.

### A-021 — Shared mailboxes, Rooms & equipment ("Resources")

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/email/create-a-shared-mailbox (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/manage/room-and-equipment-mailboxes (đọc 2026-12-06)
- Hành vi M365 — Shared mailbox:
  - Quyền: Exchange admin role.
  - **Teams & Groups > Shared mailboxes** ("Show all" nếu không thấy) → **"+ Add a shared mailbox"** → nhập tên (tự sinh email, sửa được) → **"Save changes"** (có thể mất vài phút trước khi thêm member) → "Next steps" > **"Add members to this mailbox"** → **"Add members"** → chọn → **"Add"**.
  - Mỗi shared mailbox mới **mặc định bị block sign-in**.
  - Quyền mailbox: **Full Access**, **Send As**, **Send on Behalf** (Send on Behalf qua EAC hoặc Set-Mailbox). Sửa delegation trong EAC: Recipients > Mailboxes > Edit > "Manage mailbox delegation".
  - Automapping mặc định bật (không hoạt động nếu cấp quyền qua security group).
  - Có shared calendar.
  - License: thường không cần; cần **Exchange Online Plan 2** khi >50 GB, dùng in-place archiving, hoặc litigation hold. Gỡ license phải làm ở **Active users** (không ở trang Shared mailbox); trạng thái sẽ thành "Unlicensed"; vẫn trả tiền tới khi giảm license.
  - Hybrid Exchange: tạo/quản lý ở EAC on-prem. Không migrate shared mailbox sang M365 group được.
- Hành vi M365 — Rooms & equipment:
  - **"... Show all" > Resources > "Rooms & equipment" > "+ Add resource"**.
  - Trường: **Room** hoặc **Equipment** (loại), **Name**, **Email** (alias), **Capacity**, **Location**, **Phone number** → **"Save"**.
  - Khuyến nghị block sign-in cho mailbox phòng/thiết bị.
  - User đặt qua Outlook (thêm vào Required, Scheduling Assistant).
  - Booking options/xóa resource: **Không thấy trong trang đã đọc** (trang trỏ sang Room and Equipment Mailboxes FAQ — chưa đọc).

### A-030 — Admin roles: danh sách, gán cho user/group, administrative units, khuyến nghị Global admin, privileged roles

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/about-admin-roles; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/assign-admin-roles; https://learn.microsoft.com/en-us/entra/identity/role-based-access-control/best-practices; https://learn.microsoft.com/en-us/entra/identity/role-based-access-control/administrative-units (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Admin center quản lý một **tập con** của Microsoft Entra roles và Intune roles.
  - Xem role: **Roles > Role assignments** → chọn role → tab **Permissions** (chi tiết quyền), tab **Assigned / Assigned admins**. Tab theo loại: **Microsoft Entra ID, Exchange, Intune, Billing** (tùy subscription). Xem đủ: **"Show all by Category"**.
  - Gán role (2 cách):
    - Từ user: Active users > user > dưới Roles chọn **"Manage roles"** → chọn role ("Show all" nếu không thấy) → **"Save changes"**.
    - Từ role: Role assignments > role > tab Assigned > **"Add users"** hoặc **"Add groups"** → gõ display name/username → **"Add"**.
  - **Export admin list** (file .csv), **Search** theo role, **Filter**.
  - **"Compare roles"**: so sánh quyền tối đa **3 role** cùng lúc.
  - Kiểm tra role: trong user details (Account > Roles) hoặc Roles > role > assigned admins.
  - Hàng trăm user: dùng PowerShell.
  - Global Administrator: người đăng ký subscription tự động là Global Admin; **không tự gỡ được Global Admin của chính mình** (tránh tổ chức có 0 Global Admin); chỉ Global Admin xem/quản lý subscription mua qua Partner.
  - Khuyến nghị (M365): càng ít Global Admin càng tốt; có ít nhất 1 **Privileged Authentication Administrator** phòng khi Global Admin bị khóa; gán role ít quyền nhất; bắt buộc MFA cho admin.
  - Khuyến nghị (Entra best practices): **dưới 5 Global Administrators** (≥5 sẽ hiện alert card trên Entra Overview); **2 tài khoản emergency access** cloud-only gán Global Admin cố định; **dưới 10 privileged role assignments** (vượt 10 có cảnh báo trên trang Roles and administrators); nhận diện role đặc quyền qua nhãn **"PRIVILEGED"**; dùng PIM (just-in-time, cần Entra ID P2/Governance); gán role cho group (role-assignable groups).
  - Các role thông dụng có bảng mô tả (AI Administrator, AI Reader, Application Admin, Billing Admin, Exchange Admin, Fabric Admin, Global Admin, Global Reader, Groups Admin, Helpdesk Admin, License Admin, Message Center Privacy Reader, Message Center Reader, Microsoft Graph Data Connect Admin, Migration Admin, Office Apps Admin, Organizational Messages Approver/Writer, Organizational Data Source Admin, Password Admin, People Admin, Power Platform Admin, Reports Reader, Search Admin, Security Admin, Security Reader, Service Support Admin, SharePoint Admin, SharePoint Advanced Management Admin, Teams Admin, User Admin, User Experience Success Manager, Viva Glint Tenant Admin).
  - Helpdesk Admin chỉ reset mật khẩu/sign out cho user không phải admin (và một số role nhẹ).
  - Partner: role **Admin Agent** (≈ Global Admin) và **Helpdesk Agent**; cần cấp quan hệ delegated admin.
  - Volume licensing roles tách biệt; Global Admin không thấy VL nếu không được VL admin gán.
  - **Administrative units** (trang Entra): container chứa users, groups, devices; **không lồng nhau**; thêm group vào AU chỉ đưa group (không đưa thành viên) vào phạm vi. Trong **M365 admin center** hỗ trợ: tạo/xóa AU, thêm/bớt member, gán scoped admin; quản lý thuộc tính/mật khẩu, license, block/unblock sign-in user trong phạm vi; tạo/xóa group và quản lý M365 groups trong phạm vi. Không hỗ trợ trong M365 admin center: dynamic membership, MFA credentials, group licensing, quản lý group không phải M365, devices. User ngoài AU bị lọc khỏi tầm nhìn của scoped admin trong M365 admin center. Scoped role không có tính năng cấp tổ chức. License: **Entra ID P1** cho mỗi admin được gán role theo AU; tạo AU chỉ cần Entra ID Free; dynamic membership cần P1 cho mỗi member.

### A-040 — "Your products"/subscriptions: số license, gia hạn/hết hạn, trial

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/commerce/subscriptions/renew-your-subscription; https://learn.microsoft.com/en-us/microsoft-365/commerce/try-or-buy-microsoft-365; https://learn.microsoft.com/en-us/microsoft-365/commerce/licenses/buy-licenses (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Đường dẫn: Dashboard view **Billing > Your products**; Simplified view **"Subscriptions"/"Billing"**.
  - "Your products" hiển thị **mỗi subscription một dòng** (khác Licenses page gộp theo sản phẩm). Có cột **"Purchase channel"** (VD "Prepaid", "Reseller"); filter **"Trial"**.
  - Quyền: MOSA → tối thiểu **Billing Administrator**; MCA → Billing account owner/contributor hoặc Billing profile owner/contributor. Người đăng ký tự động là Billing account owner.
  - Recurring billing: mặc định bật khi trả bằng thẻ/billing profile. Subscription details → **"Edit recurring billing"** → On/Off → **"Save"**. Tắt không hủy subscription — vẫn hoạt động tới ngày hết hạn (xem trên Your products). Tắt recurring billing **hủy mọi thay đổi đã lên lịch**. Chỉ đổi được khi subscription đang active; hết hạn phải reactivate trước.
  - Trial: 30 ngày; từ admin center (Dashboard → **Marketplace**; Simplified → Billing > "Add more products") → chọn plan > **"Details"** → chọn trial plan → số license mua khi hết trial → **"Start free trial"** → checkout. Mọi trial có **25 license miễn phí**. Trial-only tenant giới hạn 30 ngày và **300 GB** pooled storage. Hết trial thường **tự chuyển sang trả phí** (annual) trừ khi tắt recurring billing. Mua sớm: subscription details → **"Start a paid subscription now"** (MCA) / **"Buy paid subscription now"** (MOSA).
  - Trạng thái sau hết hạn (Expired/Disabled/Deleted và số ngày): **Không thấy trong tài liệu đã đọc**.

### A-041 — Trang Licenses: theo sản phẩm, user được gán, gán/gỡ hàng loạt, group-based licensing

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/manage/assign-licenses-to-users (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/manage/manage-group-licenses (đọc 2026-12-06)
- Hành vi M365:
  - Quyền: tối thiểu **License Administrator** hoặc **User Administrator** (group-based: thêm **Groups Administrator**).
  - **Billing > Licenses** → chọn product → **"Assign licenses"** → gõ tên user/group (tối đa **20 users và/hoặc groups mỗi lần**) → **"Turn apps and services on or off"** → **"Assign"**.
  - Hiển thị: gán trực tiếp → từng user; gán qua group → hiện **tên group** (xem thành viên ở Teams & groups > Active teams & groups).
  - Trang Licenses **gộp tổng** license của mọi subscription cùng tên sản phẩm (khác Your products).
  - Sửa apps/services cho 1 user/group: chọn dòng → bật/tắt → **"Save"**.
  - Gỡ: chọn product → tick users/groups → **"Unassign licenses"**; group: three dots > **"Unassign"** → xác nhận.
  - Tab **"Errors & issues"**: user không nhận được license và lý do (hết license, conflicting service plans, usage location không hợp lệ, duplicate proxy addresses, add-on thiếu prerequisite...); chọn user → **"Reprocess"** (tối đa 20 user mỗi lần).
  - Group-based licensing: hỗ trợ security, mail-enabled, Microsoft 365 groups; **không hỗ trợ nested groups** (chỉ cấp 1); tối đa **20 groups mỗi lần**; danh sách phân trang **999 users**; user không có usage location kế thừa location của tenant; group lớn (VD 100.000) có thể xử lý chậm. Chuyển user giữa group có license: **thêm vào group mới trước**, xác nhận, rồi mới gỡ khỏi group cũ.
  - Từ Active users: 1 user → **"Licenses and Apps"** → tick → **"Save changes"**; nhiều user → **"Manage product licenses"** → "Assign more: Keep the existing licenses and assign more" hoặc **"Unassign all"**.
  - Gỡ license: dữ liệu Exchange giữ **30 ngày** rồi xóa; OneDrive không bị xóa trừ khi xóa user; mailbox không còn tìm được bằng eDiscovery; Office apps báo "Unlicensed Product".
  - Không gán/gỡ được license của subscription self-service do user tự mua (phải take over trước).
  - Xóa user giải phóng license ngay lập tức.

### A-042 — Mua thêm license / yêu cầu license (chỉ ghi hành vi)

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/commerce/licenses/buy-licenses (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/commerce/licenses/manage-license-requests (đọc 2026-12-06)
- Hành vi M365:
  - Your products → subscription → **"Buy licenses"** / **"Remove licenses"** → (MCA, nếu recurring billing bật) chọn áp dụng **ngay** hoặc **khi gia hạn** → nhập tổng số ở **"New quantity" > "Total licenses"** → **"Save"**. License mới **có thể gán ngay**; hóa đơn trong 1–2 ngày.
  - MCA: bớt license chỉ trong **7 ngày** sau khi mua/gia hạn và chỉ khi recurring billing bật. Không bớt được nếu mọi license đang được gán.
  - Nút bị vô hiệu khi: credit check đang chờ (tới 2 ngày làm việc), subscription prepaid (dùng product key 25 ký tự — "Add more licenses" > "Use a new and unused product key" > "Redeem"), mua qua reseller/CSP, đang trial, sản phẩm end of sale.
  - Có thể gặp thông báo **license caps**.
  - **License requests** (self-service): khi chặn self-service purchase, user gửi yêu cầu license; admin xem ở **Billing > Licenses > tab "Requests"** (sản phẩm, người yêu cầu, ngày, trạng thái; filter pending/completed; giữ **12 tháng**). Duyệt: chọn request → tick user → **"Approve"** / **"Approve x - Reject y"** / **"Reject"**, chọn product, bật/tắt apps, tùy chọn **"Assign license by adding people to the following security group"** → **"Submit"**; user nhận **email** báo duyệt/từ chối. Có thể **"Share request"** qua email (thêm personalized message), hoặc **"Connect your request process"** để hiển thị quy trình nội bộ (khi đó tab Requests không nhận request mới). Quyền: User Administrator hoặc License Administrator.

### A-050 — Wizard Add domain: verify TXT, chọn dịch vụ, DNS records, kiểm tra, set default, remove

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/setup/add-domain; https://learn.microsoft.com/en-us/microsoft-365/admin/get-help-with-domains/remove-a-domain; https://learn.microsoft.com/en-us/microsoft-365/admin/setup/domains-faq (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Quyền: **Domain Name Administrator**.
  - Lối vào: lần đầu → **Setup > "Get your custom domain set up" > "Get Started"**; hoặc **Settings > Domains > "+ Add domain"**.
  - **"Add a domain"**: nhập **Domain name** → **"Use this domain"**.
  - **Domain Connect** (registrar hỗ trợ: GoDaddy, Aruba, IONOS, EuroDNS, Cloudflare, WordPress.com, Plesk...): "Verify you own your domain" → **"Verify"** (hoặc "choose a different domain host") → cửa sổ registrar để đăng nhập và cho phép thêm TXT (cần tắt pop-up blocker) → **"How do you want to connect your domain"** > **"Continue"** → **"Add DNS records"**: chọn dịch vụ M365 cần record (mở **"Advanced options"** để thấy thêm) → **"Add DNS records"** → registrar xác nhận → **"Domain setup is complete"** > **"Done"**.
  - **Manual**: chọn cách xác minh: **TXT record**, **MX record** (nếu không thêm được TXT; đặt Priority cao để không phá mail hiện tại), hoặc **text file** trên website (VD http://mydomain.com/ms39978200.txt) → **"Continue"** → **"Verify"**. Xác minh thường ≤10 phút, có registrar tới **48 giờ**. Sau đó "Continue" (hoặc "More options" > "Add your own DNS records") → trang "Add DNS records" liệt kê từng record theo dịch vụ → tự thêm ở registrar → **"Continue"** → "Done".
  - Khi cấu hình xong, MX trỏ về M365 → **toàn bộ email** của domain về M365; nên tạo user/mailbox trước khi thêm MX. Website không bị ảnh hưởng.
  - Nếu Microsoft host DNS: domain > **"DNS records"** > **"+ Add records"** → chọn loại (A, CNAME, MX, TXT, SRV...) → **"Save"**; hiện dưới "Custom records". Nếu không có nút này → DNS do bên thứ ba host.
  - Chỉ được **một SPF TXT record**; có SPF sẵn thì nối thêm giá trị.
  - "Check DNS"/health check như một nút riêng: **Không thấy trong tài liệu đã đọc**.
  - **Set default**: Settings > Domains > chọn domain > **"Set as default"**; cần ít nhất 1 custom domain; chỉ ảnh hưởng **tài khoản mới**.
  - Giới hạn: thường tới **5.000 domains**; subdomain tự xác minh theo domain cha (không thêm được nếu Microsoft quản lý DNS/mua domain từ Microsoft); tối đa **5 onmicrosoft.com domains**; **không xóa/đổi tên** onmicrosoft.com được.
  - **Remove domain**: điều kiện — không phải default; không user/shared/resource mailbox/contact, M365 group/DL/team nào dùng; không admin nào đăng nhập bằng domain đó. Bước: chuyển users (Active users > chọn > **"Change domains"**; tự chuyển mình qua "Manage username" rồi sign out/in — đảm bảo có Global Admin khác ở domain khác), chuyển groups (group > General > Aliases > Edit > Primary email address), rồi **Settings > Domains > domain > "Remove domain"** → xác nhận **"Remove domain?"**. Mất từ **5 phút** tới **vài giờ – 1 ngày** tùy số tham chiếu. Khi gỡ, tài khoản quay về địa chỉ .onmicrosoft.com. Nhiều user nên dùng PowerShell (UI dễ sót → không gỡ được).

### A-051 — Setup guidance / trang "Setup" cho tổ chức mới

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview; https://learn.microsoft.com/en-us/microsoft-365/admin/setup/setup; https://learn.microsoft.com/en-us/microsoft-365/admin/setup/setup-business-standard; https://learn.microsoft.com/en-us/microsoft-365/admin/setup/add-domain (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Mục nav **Setup**: quản lý domain, bật/quản lý MFA, quản lý admin access, migrate mailbox, quản lý feature updates, giúp user cài app. Video dashboard view: "turn on sign-in security, mobile app protection, DLP, and other features included with your subscription".
  - Trên trang Setup có nhóm **"Sign-in and security"** chứa card **"Get your custom domain set up"** (→ "Get Started").
  - Simplified view hiện "top actions for you" tùy theo những gì đã thiết lập.
  - Quy trình thiết lập Business Standard (theo bài): đăng ký → thêm domain (A-050) → thêm user và gán license → thiết lập user cho Outlook/Teams/OneDrive → import email cũ (.pst hoặc EAC migration) → mời user tham gia subscription.
  - Trang setup.md chỉ là trang mục lục trỏ tới setup theo từng gói (Basic, Standard, Premium, Apps for business).
  - Danh sách đầy đủ các card trên trang Setup / guided setup wizard từng bước: **Không thấy trong tài liệu đã đọc**.

### A-060 — Org settings > Services

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/activity-reports/activity-reports (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-forms/administrator-settings-microsoft-forms (đọc 2026-12-06); https://learn.microsoft.com/en-us/previous-versions/microsoft-365/solutions/microsoft-365-guest-settings (đọc 2026-12-06)
- Hành vi M365:
  - Đường dẫn: **Settings > Org settings > tab "Services"** (Settings có thể nằm dưới "Show all").
  - Mỗi dịch vụ mở một **pane** riêng với các tùy chọn và nút **"Save"/"Save changes"**. Ví dụ đã xác minh:
    - **Reports**: checkbox **"Conceal user, group, and site names in all reports"** (xem A-062/A-080).
    - **Microsoft Forms**: **External sharing** (4 tùy chọn, mặc định đều bật: gửi link thu phản hồi, cộng tác, chia sẻ làm template, chia sẻ kết quả), **"Record names by default"**, **"Internal phishing protection"**, **"Include Bing search, YouTube videos"** → "Save changes". Quyền theo trang: Office apps admin với application administrator role.
    - **Microsoft 365 Groups**: "Let group members outside your organization access group content" (mặc định On), "Let group owners add people outside your organization to groups" (mặc định On). Quyền: Global administrator (theo trang guest settings).
  - Danh sách đầy đủ các dịch vụ trên tab Services: **Không thấy một trang liệt kê đầy đủ trong tài liệu đã đọc**.

### A-061 — Org settings > Security & privacy

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/manage/set-password-expiration-policy; https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/let-users-reset-passwords; https://learn.microsoft.com/en-us/microsoft-365/admin/manage/idle-session-timeout-web-apps; https://learn.microsoft.com/en-us/microsoft-365/admin/security-and-compliance/set-up-multi-factor-authentication; https://learn.microsoft.com/en-us/previous-versions/microsoft-365/solutions/microsoft-365-guest-settings (tất cả đọc 2026-12-06)
- Hành vi M365:
  - **Password expiration policy**: Settings > Org Settings > **Security & privacy** > "Password expiration policy" → bỏ chọn **"Set passwords to never expire (recommended)"** → **"Days before passwords expire"** trong khoảng **14–730** → **"Save"**. Mặc định: **không bao giờ hết hạn**. Quyền: User Administrator (không có role phù hợp sẽ không thấy "Org Settings"). Admin center và Office apps **không còn hỗ trợ thông báo sắp hết hạn mật khẩu**. Chỉ áp dụng user cloud-only. Domain mới/đổi federated→managed cần bật lại policy. Người chỉ dùng Outlook app có thể chưa bị buộc đổi ngay (cache).
  - **Self-service password reset**: Security & privacy > "Self-service password reset" > **"Go to the Azure portal to turn on self-service password reset"** → Entra "Password reset | Properties" → **All** hoặc **Selected** (chọn groups) → Save. Quyền: Password Administrator. Có trong mọi gói business trả phí, **không chạy với trial**; AD on-prem cần Entra ID P1/P2.
  - **MFA / Security defaults**: tenant tạo sau 10/2019 bật security defaults mặc định. Bật/tắt ở **Microsoft Entra admin center** (Identity > Overview > Properties > "Manage security defaults"; Enabled/Disabled, khi tắt chọn lý do). Quyền: Global Admin hoặc Security Admin. Không bật được security defaults nếu tồn tại bất kỳ Conditional Access policy nào (kể cả Off/Report-only). CA cần Entra ID P1/P2; legacy per-user MFA "không khuyến nghị".
  - **Idle session timeout**: Org Settings > Security & privacy > **"Idle session timeout"** → bật toggle, chọn thời gian mặc định hoặc tùy chỉnh → mất vài phút để áp dụng. Xem được: Security admin, Application admin, Cloud Application admin; **bật lần đầu cần Global admin**. Áp dụng **toàn tổ chức**, không scope theo user/group. User thấy cửa sổ **"Your session is about to expire"** → **"Stay signed in"** hoặc bị đăng xuất khỏi mọi M365 web apps (theo từng browser session). Không áp dụng desktop/mobile apps; không sign out khi SSO từ thiết bị joined, khi chọn "Stay signed in" lúc đăng nhập, hoặc thiết bị managed. Ghi đè policy idle của OWA và SharePoint. Không hoạt động nếu tắt third-party cookies. Chỉ áp dụng thiết bị unmanaged cần Entra ID P1/P2 + Conditional Access. Tắt: bỏ chọn "Turn on to set the period of inactivity..." → Save.
  - **Sharing**: Security & privacy > **"Sharing"** > **"Let users add new guests to the organization"** (mặc định On); thay đổi này đổi luôn "Guest invite restrictions" trong Entra External collaboration settings. Quyền: Global administrator.

### A-062 — Org settings > Organization profile

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/setup/customize-your-organization-theme; https://learn.microsoft.com/en-us/microsoft-365/admin/manage/customize-the-app-launcher; https://learn.microsoft.com/en-us/microsoft-365/admin/manage/release-options-in-office-365; https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview; https://learn.microsoft.com/en-us/microsoft-365/admin/activity-reports/activity-reports (tất cả đọc 2026-12-06)
- Hành vi M365:
  - Organization information (tên, địa chỉ, liên hệ): **Không đọc được trang chi tiết trong phiên này** (chưa fetch trang riêng).
  - **Custom themes**: Org Settings > Organization profile > **"Custom themes"** > **"Add theme"**. Tối đa **5 theme**: 1 **Default Theme** (áp dụng mọi người, không đổi tên, chỉ xóa được khi đã xóa hết group themes) + **4 group themes** (mỗi theme gán tối đa **5 Microsoft 365 Groups**; không dùng security/distribution group; user thuộc nhiều group theme → thấy default). Tab: **General** (tên, groups, ngăn user override theme, hiện display name), **Logos** (Default logo / Alternate logo cho dark theme qua HTTPS URL truy cập ẩn danh; default theme có thể upload ảnh <10 KB; JPG/PNG/GIF/SVG; SVG cao 24 px, ảnh khác co vào 200×48 px; **On-click link**, mặc định về Microsoft 365 home), **Copilot Chat** (footer thương hiệu: No label / Approved by / Provided by / Managed by; chỉ default theme), **Colors** (Navigation bar color, Text and icon color, Accent color, Reset color; cảnh báo contrast < 4.5:1 nhưng vẫn lưu được). Chỉ **Global admin** tùy chỉnh; Global reader chỉ đọc.
  - **Custom tiles for Apps**: Organization profile > **"Custom tiles for Apps"** > **"+ Add a custom tile"**: **Tile name**, **URL of website** (HTTPS), **Image URL** (60×60 px, không cần xác thực), **Description** → **"Save"**. Hiện cho user **trong 24 giờ** ở app launcher tab **All** và Microsoft 365 Apps. Admin cần có Exchange Online mailbox đã đăng nhập ít nhất một lần. Sửa/xóa qua "..." > **"Edit custom tile"** / **"Delete custom tile"** → xác nhận "Delete".
  - **Release preferences**: Organization profile > **"Release preferences"**: **Standard release** / **Targeted release for everyone** / **Targeted release for selected users** ("Select users" từng người hoặc **"Upload users"** hàng loạt) → Save. Hiệu lực **tới 24 giờ**. Quyền: Office Apps Admin, Security Admin, AI Admin. Lưu ý: **tháng 11/2026** commercial cloud không còn ghi danh thêm vào Targeted release; **tháng 1/2027** Targeted release bị khai tử → chuyển sang mô hình Frontier / Standard / Deferred release.
  - **Concealed names in reports**: thực tế nằm ở **Org Settings > Services > Reports** → checkbox **"Conceal user, group, and site names in all reports"** (mặc định ẩn) → Save; vài phút để có hiệu lực; áp dụng cả Graph reports API, Power BI, Teams admin center reports; việc hiện thông tin định danh **được ghi vào audit log** Purview. Quyền: Global administrators. Có API `adminReportSettings`.

### A-070 — Service health

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/enterprise/view-service-health (đọc 2026-12-06)
- Hành vi M365:
  - **Health > Service health**, hoặc card Service health trên Home. Xem được: Service Support admin, Helpdesk admin (và các role khác theo About admin roles).
  - Tab **Overview** (mặc định): bảng mọi dịch vụ, cột **Health** (icon + status), các incident/advisory đang hoạt động. Mục **"Issues for your organization to act on"** (ẩn nếu không có) và **"Active issues Microsoft is working on"**.
  - Tab **Issue history**: incident/advisory đã giải quyết trong **7 hoặc 30 ngày** qua.
  - **"Report an issue"**: form ngắn báo sự cố chưa được liệt kê; tab **Reported issues** hiển thị các issue tenant đã báo và trạng thái.
  - **Customize > Custom view**: chọn dịch vụ hiển thị.
  - **Customize > Email**: **"Send me email notifications about service health"**, tối đa **2 email addresses** (giới hạn theo từng admin), chọn incidents và/hoặc advisories, chọn dịch vụ. Theo dõi một issue cụ thể: **"Manage notifications for this issue"** (≤2 địa chỉ).
  - Issue detail: Title, ID, Last updated, Estimated start time, Affected services, Issue type (incident/advisory), Issue origin (Microsoft hay môi trường của bạn), Status, User Impact, All Updates.
  - **Advisory**: ảnh hưởng một số user, dịch vụ vẫn dùng được, thường có workaround. **Incident**: nghiêm trọng, dịch vụ/chức năng chính không dùng được.
  - Status: Investigating, Service degradation, Service interruption, Restoring service, Extended recovery, Investigation suspended, Service restored, False positive, Post-incident report published.
  - Loại post: **Quick Update**, **Additional Details** (cho tenant đủ điều kiện Exchange Online monitoring).
  - History: xem sự cố ảnh hưởng tenant trong **30 ngày** qua.
  - Planned maintenance **không** hiện ở Service health (xem Message center).
  - Bản dịch máy theo ngôn ngữ ưa thích (toggle tự dịch; có thể chuyển giữa tiếng Anh và ngôn ngữ ưa thích trên trang chi tiết).
  - Không đăng nhập được: status.cloud.microsoft và @MSFT365Status trên X; app Microsoft 365 Admin có push notification.

### A-071 — Message center

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/manage/message-center (đọc 2026-12-06)
- Hành vi M365:
  - **Health > Message center**; có trên app Microsoft 365 Admin (push).
  - Cột (chọn qua **"Choose columns"**; sort được trừ Service và Tag): Check mark, Message title, More options, **Favorites** (sao), Service, Platform, Last updated, Message ID, **Act by** (hạn hành động — hiếm khi có, cần chú ý), **Relevance** (High/Medium/Low; "Processing" khi đang tính), **Status for your org** (Scheduled / Rolling out / Launched), Tag, **Category** (ẩn mặc định), **Timing of change** (This week / This month / Next month / N/A / Custom).
  - **Category**: **Prevent or fix issues**, **Plan for change** (cố gắng báo trước ≥30 ngày), **Stay informed** (gồm planned maintenance).
  - **Tags**: Admin impact, Data Privacy (chỉ Global admin & Message center Privacy reader), Deferred feature, Feature update, Major update (báo trước ≥30 ngày khi cần hành động), New feature, Retirement, User impact.
  - Filter: **Service**, **Tags**, **Message state** (Unread, Favorites, updated...), Status for your org, Timing of change.
  - Đọc/chưa đọc: chưa đọc in đậm; mở là đã đọc; "More options" > **"Mark as unread"**.
  - **Archive**: từ Inbox chọn message > **"Archive"** hoặc trong pane chi tiết; tab **Archive** > **"Restore"**. Archive chỉ áp dụng cho view của tài khoản mình.
  - **Share**: mở message > **"Share"** → nhập email (cá nhân hoặc group), tùy chọn nhận bản sao, thêm lời nhắn → "Share". **"Copy link"** (người nhận phải có quyền vào Message center).
  - **Preferences**: tab **Custom View** (chọn dịch vụ theo dõi); tab **Email**: weekly digest **bật mặc định** gửi tới primary email, tối đa **2 email addresses** thêm (phân tách bằng dấu chấm phẩy), **"Send me emails for major updates"**, **"Send me emails for data privacy messages"** (data privacy không có trong weekly digest). Email chỉ bằng tiếng Anh.
  - Daily digest: **Không thấy trong tài liệu đã đọc** (chỉ có weekly digest).
  - Mỗi post hiển thị **"Service & monthly active users"** (28 ngày gần nhất).
  - Feedback: thumbs up/down, "This change isn't relevant to my org".
  - Đồng bộ sang **Microsoft Planner**; Service communications API (Graph).
  - Quyền: hầu hết admin role xem được; **Message center reader** chỉ đọc/chia sẻ. Role **không** truy cập: Compliance admin, Conditional access admin, Customer Lockbox access approver, Device admins, Directory readers, Directory synchronization accounts, Directory writers, Intune service admin, Privileged role admin, Reports reader.
  - Thời gian lưu giữ message: **Không thấy trong tài liệu đã đọc**.

### A-080 — Usage reports

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/activity-reports/activity-reports (đọc 2026-12-06)
- Hành vi M365:
  - **Reports > Usage** ("Show all" nếu không thấy) → các at-a-glance activity card theo dịch vụ → **"View more"** → trang chi tiết với nhiều tab.
  - Kỳ báo cáo: thường **7, 30, 90, 180 ngày** (tùy báo cáo). Dữ liệu thường có sau **24–72 giờ**, đôi khi vài ngày.
  - Báo cáo có sẵn (Public cloud): Active Users, Microsoft browser usage, các báo cáo Copilot (readiness, usage, Agent, Chat, Connectors, credits, Search), Cowork usage, Email activity, Email apps usage, Mailbox usage, Microsoft 365 Groups, Microsoft 365 Apps usage, Office activations, OneDrive user activity, OneDrive usage, SharePoint site usage, SharePoint activity, SharePoint storage, Teams user activity, Teams device usage, Teams team activity, Viva Engage (activity/device/groups), Forms activity, Dynamics 365 Customer Voice, Viva Learning, Viva Insights, Planner, Project, Visio, Viva Goals.
  - Export: tài liệu nói có thể export sang Excel, Power BI hoặc dùng Graph reports API (chi tiết nút Export nằm ở từng trang báo cáo — chưa đọc).
  - Quyền xem: Global Admin, Exchange Admin, SharePoint Admin, Usage Summary Reports Reader (không có chi tiết user), Reports Reader, Teams Admin, Teams Communications Admin, User Experience Success Manager (không chi tiết user), AI Administrator.
  - **Ẩn danh mặc định**: mọi báo cáo ẩn username, display name, group, site. Bỏ ẩn: Settings > Org Settings > Services > **Reports** > bỏ chọn **"Conceal user, group, and site names in all reports"** > Save (Global admin; ghi audit log).
  - Xóa user → dữ liệu usage của user bị xóa trong 30 ngày; biểu đồ tổng vẫn tính.
  - User mới có thể hiện "unknown" do trễ tạo profile.
  - Không có báo cáo "nhập 1 user → liệt kê dịch vụ user dùng".
  - Last activity date = hoạt động gần nhất bất kể kỳ đã chọn.

### A-081 — Audit log search (Microsoft Purview Audit)

- Nguồn: https://learn.microsoft.com/en-us/purview/audit-search (đọc 2026-12-06)
- Hành vi M365:
  - Purview portal > solution card **Audit** (hoặc "View all solutions" > Core > Audit) > trang **Search**.
  - Quyền: role **Audit Logs** hoặc **View-Only Audit Logs** (Purview; cmdlet cần role tương ứng ở Exchange admin center).
  - Audit log search **bật mặc định** cho tổ chức enterprise.
  - Tiêu chí: **Date and time range (UTC)** (mặc định 7 ngày qua, tối đa **180 ngày**), **Keyword Search**, **Admin Units**, **Activities - friendly names**, **Activities - operations names** (nhập chính xác, phân tách dấu phẩy), **Record types**, **Search name**, **Users** (để trống = tất cả), **File, folder, or site** (hỗ trợ wildcard * ở cuối URL), **Workloads** → **"Search"**.
  - Search job chạy nền (đóng trình duyệt vẫn chạy); giữ job đã xong **30 ngày**; tối đa **10 job đồng thời/user**, trong đó chỉ **1 job không filter**. Tenant lớn có thể mất tới **48 giờ**.
  - Dashboard job: Search name, Job status (Queued / In Progress / Completed), Progress (%), Search time, Total results (>100.000 hiển thị xấp xỉ), Creation time, Search performed by. **Delete**, **"Copy this search"**.
  - Chi tiết kết quả: Date (UTC), IP Address, User, Record type, Activity, Item, Admin Units, Details; sort/filter; flyout chi tiết.
  - **Export** CSV: tối đa **50.000 dòng** (Audit Standard) / **1.000.000 dòng** (Audit Premium).
  - Retention: mặc định **180 ngày** (non-E5; trước 17/10/2023 là 90 ngày); E5/Purview Suite: **1 năm** cho Entra, Exchange, SharePoint; retention policy tới 1 năm cho dịch vụ khác.
  - Độ trễ record: lõi (Exchange, SharePoint, OneDrive, Teams) thường **60–90 phút**; không cam kết.
  - Admin bị scope theo administrative units chỉ thấy log của user trong AU.
  - Thay thế: cmdlet Search-UnifiedAuditLog, Office 365 Management Activity API.

### A-090 — Support: tạo yêu cầu, xem yêu cầu, severity, liên hệ, đính kèm, giải pháp gợi ý

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/get-help-support (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview (đọc 2026-12-06)
- Hành vi M365 (worldwide):
  - Chỉ admin của business subscription; cần ít nhất 1 subscription mua trực tiếp từ Microsoft (mua toàn bộ qua partner → liên hệ partner).
  - Khuyến nghị kiểm tra Service health trước.
  - Bước: góc dưới phải **"Help & support"** → trang **Support Assistant**: gõ câu hỏi → nhận **danh sách kết quả/giải pháp gợi ý** → nếu không giúp được chọn icon **"Contact Support" (headset)** → chọn cách liên hệ **phone hoặc email**, nhập & xác nhận thông tin liên hệ → **"Contact me"**; pane "Contact support" hiển thị **thời gian chờ dự kiến**.
  - Khuyến nghị mở **request riêng cho từng sự cố**.
  - Nav **Support**: "View existing service requests or create new ones" (overview).
  - Phone support: hỗ trợ kỹ thuật tiếng Anh 24/7; billing tiếng Anh 9h–17h thứ 2–6; xác minh bằng **PIN** gửi tới email/điện thoại đã đăng ký nếu gọi từ số lạ.
  - Volume licensing: Help & support → gõ "manage volume licensing" + câu hỏi → Contact Support → nhập License ID/VL agreement number.
  - Role có quyền tạo/quản lý service request (theo About admin roles): Helpdesk Admin, Service Support Admin, User Admin, Billing Admin, Office Apps Admin, Power Platform Admin, AI Administrator...
  - Severity, trường **attachments**, màn hình danh sách "View service requests": **Không thấy cho bản worldwide trong tài liệu đã đọc** (bảng Sev A/B/C với thời gian phản hồi 1 giờ / 1 ngày làm việc / 3 ngày làm việc chỉ được mô tả cho **Microsoft 365 operated by 21Vianet**; ở đó tạo request qua **Support > New service request**).

### A-095 — Danh sách specialized admin centers ("Admin centers")

- Nguồn: https://learn.microsoft.com/en-us/microsoft-365/admin/admin-overview/admin-center-overview (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/add-users/remove-former-employee-step-5 (đọc 2026-12-06); https://learn.microsoft.com/en-us/microsoft-365/admin/manage/search-in-the-mac (đọc 2026-12-06)
- Hành vi M365:
  - Mục nav **"Admin centers"** (ở cuối navigation; có thể cần **"Show all"**): mở admin center riêng cho **Exchange, Teams, SharePoint, Viva Engage, Microsoft Entra**; FAQ còn nhắc các "specialist workspaces" **Security, Compliance**.
  - Mỗi admin center chứa toàn bộ thiết lập của dịch vụ đó (VD Exchange: email, calendar, distribution groups; SharePoint: site collections, OneDrive; Teams: messaging, dial-in conferencing, presence).
  - "The admin centers available to you depend on your plan and region."
  - Trải nghiệm "tailored and customizable for each admin and role"; search cũng bị giới hạn theo quyền.
  - Danh sách admin center thay đổi cụ thể theo **từng role**: **Không thấy mô tả chi tiết trong tài liệu đã đọc** (chỉ có câu chung "tailored ... for each admin and role" và "depend on your plan and region").

---

## Tổng hợp tình trạng nguồn

| Mã | Có nguồn learn.microsoft.com | Ghi chú khoảng trống |
|---|---|---|
| A-001 | Có | Không có tài liệu về collapse/pin nav, notifications bell |
| A-002 | Có (một phần) | Không có danh mục card đầy đủ |
| A-003 | Có | — |
| A-010 | Có | Không có tài liệu nút Export users CSV |
| A-011 | Có | — |
| A-012 | Có | Không thấy giới hạn số dòng CSV |
| A-013 | Có (một phần) | Không thấy MFA reset, manager, groups trong pane user |
| A-015 | Có | Không thấy "permanent delete" thủ công |
| A-016 | Có (một phần) | Mời guest dẫn sang Entra |
| A-017 | Có | — |
| A-020 | Có | — |
| A-021 | Có | Chưa đọc FAQ booking options |
| A-030 | Có | — |
| A-040 | Có (một phần) | Không thấy vòng đời Expired/Disabled/Deleted |
| A-041 | Có | — |
| A-042 | Có | — |
| A-050 | Có | Không thấy nút "Check DNS" riêng |
| A-051 | Có (một phần) | Không có danh sách card trang Setup |
| A-060 | Có (một phần) | Không có danh sách đầy đủ tab Services |
| A-061 | Có | — |
| A-062 | Có (một phần) | Chưa đọc trang Organization information |
| A-070 | Có | — |
| A-071 | Có | Không có daily digest, retention message |
| A-080 | Có | Chi tiết nút Export ở từng báo cáo chưa đọc |
| A-081 | Có | — |
| A-090 | Có (một phần) | Severity/attachments chỉ có cho 21Vianet |
| A-095 | Có | Không có ma trận admin center theo role |

Trang bị lỗi khi fetch: `.../admin/add-users/change-user-name-and-email-address` (404, đã dùng `change-a-user-name-and-email-address` thay thế); `.../admin/add-users/administrative-units` (404, đã dùng trang Entra administrative units thay thế).
