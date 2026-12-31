# So sánh đầy đủ với Microsoft 365 admin center

Ngày: **2026-12-14**

Nguồn: chỉ tài liệu công khai trên Microsoft Learn (`L/` = `https://learn.microsoft.com/en-us/`), đọc ngày 2026-12-14, **không đăng nhập**
vào tenant nào. Danh mục 303 chức năng lấy theo cây điều hướng của admin center (Home · Copilot · Users · Teams and groups · Roles ·
Resources · Billing · Support · Settings · Setup · Reports · Health · Admin centers, và nút Agents). Phía BlueAdmin dựa vào
`docs/doi-chieu-m365-admin.md` (mã A-…), quyết định trong `docs/00-quyet-dinh-ky-thuat.md` (mã D…), yêu cầu trong `docs/yeu-cau/`
(mã B-/P-) và mã nguồn của chính BlueAdmin (`web/src`, `src/BlueAdmin.Application/Features`). Không đọc mã hay CSDL của sản phẩm khác.

Tài liệu này **không thay** `docs/doi-chieu-m365-admin.md` (vẫn là sổ ghi từng chức năng kèm phép thử chấp nhận) và
`docs/research/m365-admin-tai-lieu.md` (ghi chép tài liệu gốc). Nó là ảnh chụp đầy đủ: mọi dòng của danh mục M365, BlueAdmin đang ở đâu.

## Chú giải trạng thái

| Trạng thái | Nghĩa |
|---|---|
| `Có` | BlueAdmin đã có — kèm bằng chứng (đường dẫn trang, mã dòng đối chiếu, tên phép thử) |
| `Một phần` | Có một phần — ghi phần còn thiếu |
| `Chưa` | Chưa có và là việc của BlueAdmin (giao diện/gộp), hoặc cần API mới của chủ dữ liệu — ghi sản phẩm và mã yêu cầu nếu đã có, không thì "cần yêu cầu mới sang <sản phẩm>" |
| `Cố ý khác` | Khác có chủ ý — ghi lý do (dòng đối chiếu hoặc mã quyết định) |
| `Ngoài phạm vi` | Không áp dụng cho nền tảng Blue (sản phẩm chỉ có ở Microsoft: Copilot, Viva, Windows release health, Microsoft 365 Backup, Marketplace bên thứ ba…) hoặc thuộc trang quản trị riêng của một sản phẩm Blue |

Chỉ ghi `Có` khi thấy bằng chứng; chỗ chưa xác nhận được ghi `Một phần` kèm điều chưa xác nhận. Copilot và Agents ghi `Ngoài phạm vi`
theo chú giải trên; trong sổ đối chiếu chúng là `Khác có chủ ý` (D16: để cho một sản phẩm AI sau này, không phải bỏ vĩnh viễn).

## Tổng hợp

| Khu vực | Có | Một phần | Chưa | Cố ý khác | Ngoài phạm vi | Tổng |
|---|---|---|---|---|---|---|
| 1. Shell / Home | 19 | 1 | 0 | 0 | 2 | 22 |
| 2. Copilot và Agents | 0 | 0 | 0 | 0 | 29 | 29 |
| 3. Users | 51 | 0 | 0 | 1 | 0 | 52 |
| 4. Teams & groups | 33 | 0 | 0 | 0 | 0 | 33 |
| 5. Roles | 10 | 0 | 0 | 0 | 1 | 11 |
| 6. Resources | 3 | 0 | 0 | 0 | 0 | 3 |
| 7. Billing | 16 | 6 | 0 | 8 | 3 | 33 |
| 8. Support | 4 | 0 | 0 | 1 | 1 | 6 |
| 9. Settings — Domains, Search & intelligence, Integrated apps, Partners, Backup, Viva | 12 | 2 | 0 | 2 | 9 | 25 |
| 10. Settings › Org settings › Services | 7 | 0 | 0 | 2 | 7 | 16 |
| 11. Settings › Org settings › Security & privacy | 6 | 0 | 0 | 0 | 0 | 6 |
| 12. Settings › Org settings › Organization profile | 3 | 2 | 0 | 0 | 0 | 5 |
| 13. Setup | 4 | 0 | 0 | 0 | 2 | 6 |
| 14. Reports | 14 | 4 | 0 | 0 | 10 | 28 |
| 15. Health | 14 | 1 | 0 | 1 | 4 | 20 |
| 16. Admin centers (Show all) | 6 | 0 | 0 | 0 | 2 | 8 |
| **Tổng** | **202** | **16** | **0** | **15** | **70** | **303** |

## 1. Shell / Home

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-001 | Shell — Left navigation menu + "Show all" | Có | A-001, A-007; thứ tự và nhóm mục theo admin center, mở đầu bằng danh sách ngắn, "Show all" mở phần còn lại (2026-12-26, `lib/navLayout.ts`, vitest `navLayout`); E2E `Navigation_starts_short_and_shows_all_in_the_admin_center_order`, `Customizes_the_navigation_and_shows_only_pinned_entries` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-002 | Shell — Simplified view / Dashboard view switch | Có | A-001, A-008; E2E `Simplified_view_shows_everyday_tabs_on_home` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-003 | Home (simplified) — Top actions for you | Có | `/recommendations` (A-004), dải thao tác nhanh (A-008) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-004 | Home (simplified) — Your organization > Users tab | Có | Tab Người dùng của chế độ rút gọn (A-008) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-005 | Home (simplified) — Teams tab | Có | Tab Nhóm (thêm nhóm, A-008) và liên kết "Create a chat space in BlueChat" sang trang quản trị BlueChat (A-095 `links`) — `Simplified_view_shows_everyday_tabs_on_home` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-006 | Home (simplified) — Products tab | Có | Tab Sản phẩm (A-008), `/billing/bills` (A-044); phương thức thanh toán ở nhà cung cấp (A-046) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-007 | Home (simplified) — Upcoming changes tab | Có | Tab Thay đổi sắp tới (A-008) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-008 | Home (simplified) — Learn tab | Có | Tab "Learn" ở chế độ rút gọn: 9 hướng dẫn ngắn theo quyền, mỗi bài có liên kết tới trang làm việc đó (2026-12-22, E2E `Simplified_view_shows_everyday_tabs_on_home`) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-009 | Home (dashboard) — Cards: Add card / drag to reorder / ⋯ > Remove | Có | A-002: nút **Add cards**, ⋯ › Remove trên từng thẻ, kéo thả, lưu ngay theo người (2026-12-26, vitest `homePage`, E2E `Home_cards_are_removed_added_and_moved_in_place`) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-010 | Home (dashboard) — Service health card | Có | Thẻ tình trạng trên trang chủ (A-002) | L/microsoft-365/enterprise/view-service-health |
| M-011 | Home (dashboard) — Data location card | Có | Thẻ "Data location" trên trang chủ đọc `dataRegion` của BlueID (B-25); bố cục đã lưu tự thêm thẻ mới ở cuối — `A_home_layout_saved_before_the_data_location_card_still_shows_it` | L/microsoft-365/enterprise/o365-data-locations |
| M-012 | Home — Experience insights (preview) dashboard | Có | `/reports/experience`: mỗi sản phẩm một dòng — người hoạt động ngày gần nhất và thay đổi trong kỳ (A-080) cạnh số góp ý, điểm trung bình, vấn đề (A-103, khi có quyền đọc góp ý); 7/30/90 ngày | L/microsoft-365/admin/misc/experience-insights-dashboard |
| M-013 | Top bar — Search box | Có | Tìm trang/cài đặt, người, nhóm, lệnh "đặt lại mật khẩu" (A-003, `AdminSearch`), tên miền (BlueID) và bài trợ giúp (bài Message center như Help & support) — `Search_finds_users_and_groups_only_where_the_admin_may_read` | L/microsoft-365/admin/manage/search-in-the-mac |
| M-014 | Top bar — Search result: user ⋯ > Reset password | Có | A-003: lệnh nhanh mở trang người để đặt lại mật khẩu | L/microsoft-365/admin/manage/search-in-the-mac |
| M-015 | Top bar — Copilot button (Microsoft 365 Admin agent) | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/copilot/copilot-for-microsoft-365-admin |
| M-016 | Top bar — Account menu > View account / Sign out | Có | Menu tài khoản: My account, API, đăng xuất (A-005, A-009); ngôn ngữ, giao diện, phím tắt ở nút bánh răng cạnh đó (trên điện thoại vẫn trong menu tài khoản; 2026-12-26) | L/microsoft-365/admin/add-users/reset-passwords |
| M-017 | Footer — Help & support (Need help?) | Có | A-006; E2E `Sends_a_support_request_from_the_help_panel_on_any_page` | L/microsoft-365/admin/get-help-support |
| M-018 | Footer — Give feedback | Có | Nút "Give feedback" ở chân mọi trang (số sao, góp ý, cho phép liên hệ, trang đang xem) lưu ở BlueAdmin (`support.admin_feedback`, `feedback.submit`); người điều hành đọc ở `/operator/feedback` — `Admins_give_feedback_about_the_admin_center_and_operators_read_it` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-019 | Global — Keyboard shortcuts (Shift+? shows all) | Có | A-068 phím tắt (`?`, `/`, `g`+chữ); E2E `Keyboard_shortcuts_list_open_pages_and_go_to_search` | L/microsoft-365/admin/admin-overview/admin-center-accessibility-overview |
| M-020 | Global — 40 UI languages | Một phần | Hai ngôn ngữ EN (mặc định) và VI (`web/src/i18n/*.json`); mỗi người chọn ngôn ngữ và múi giờ ở nút bánh răng trên thanh trên cùng (điện thoại: menu tài khoản) › **Language and time zone** (`LanguageRegion`). E2E `LanguageE2ETests` (1366×768, 375×812, 2026-12-26): quản trị viên mới thấy tiếng Anh; đổi ngôn ngữ, múi giờ thì trang đang mở, ngày trong danh sách, `lang` của tài liệu và tiêu đề tab đổi ngay, còn nguyên sau khi tải lại và ở lần đăng nhập mới; Huỷ thì không ghi gì; hộp thoại qua axe. `No_page_mixes_languages` (EN và VI, 1366×768) mở mọi trang cùng nút, thẻ, bộ lọc, danh sách chọn, lịch, hộp thoại, chuông, trợ giúp, menu tài khoản, lúc không có kết quả và lúc đọc lỗi: không còn chữ, tên cho trình đọc màn hình, gợi ý của ngôn ngữ kia; vitest `language`, `languageRegion`. Thư gửi đi: hai ngôn ngữ đủ khoá và cùng giá trị điền vào (vitest `scan`, 2026-12-27). Bước sau của trình hướng dẫn: `No_wizard_step_mixes_languages` (EN và VI, 2026-12-27). Hộp thoại mở từ hộp thoại khác cũng vậy: `No_dialog_opened_from_another_mixes_languages` (EN và VI, 2026-12-27). Thêm ngôn ngữ: chờ Hung chọn danh sách | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-021 | Global — Microsoft 365 Admin mobile app | Có | PWA cài được, mở ngoại tuyến (A-094, D16); **thông báo đẩy** cho từng thiết bị (2026-12-22, D20): bật trong chuông thông báo, nhận bài mới của trung tâm thông báo và kết quả việc chạy nền của chính mình. `Phase11PushTests`, `WebPushCryptoTests`, E2E `Turns_notifications_on_and_off_for_this_device` | L/microsoft-365/admin/admin-overview/admin-mobile-app |
| M-022 | Global — Admin app in Teams | Ngoài phạm vi | Tương đương là ứng dụng trong BlueChat — thuộc BlueChat | L/microsoftteams/manage-admin-app |

## 2. Copilot và Agents

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-023 | Copilot > Settings — Find a Copilot setting (search / View all / All settings) | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-024 | Copilot > Settings > View all — Copilot Frontier | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-025 | Copilot > Settings > User access — Microsoft Copilot in admin centers | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-026 | Copilot > Settings > User access — Microsoft Copilot self-service purchases | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-027 | Copilot > Settings > User access — Pin the Microsoft Copilot app to the Windows taskbar | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-028 | Copilot > Settings > User access — Pin Copilot Chat | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-029 | Copilot > Settings > User access — Copilot pay-as-you-go billing | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-030 | Copilot > Settings > User access — Copilot in Edge / Copilot in Bing, Edge, and Windows | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-031 | Copilot > Settings > Data access — Agents | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-032 | Copilot > Settings > Data access — AI providers operating as independent processors / as Microsoft subprocessors | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-033 | Copilot > Settings > Data access — Azure DevOps data in Microsoft 365 Copilot | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-034 | Copilot > Settings > Data access — People Skills in Microsoft Copilot | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-035 | Copilot > Settings > Data access — Recommendations for Microsoft Copilot licensing | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-036 | Copilot > Settings > Data access — Web search for Microsoft Copilot and Copilot Chat | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-037 | Copilot > Settings > Data access — Data security and compliance / Copilot in Power Platform and Dynamics 365 | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-038 | Copilot > Settings > Copilot actions — Copilot image generation | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-039 | Copilot > Settings > Copilot actions — Screen and camera sharing | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-040 | Copilot > Settings > Copilot actions — Copilot in Teams meetings | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-041 | Copilot > Settings > Other settings — Copilot custom dictionary | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-042 | Copilot > Settings > Other settings — Copilot diagnostics logs | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-043 | Agents > All agents > Registry — Agent registry list (filters, sort, Normal/Compact view) | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-044 | Agents > Registry — Refresh / Export / Search | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-045 | Agents > Registry — Add agent | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-046 | Agents > Registry — Manage pinned agents | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-047 | Agents > Registry — Customize view | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-048 | Agents > Registry — Agents without owners card | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-049 | Agents > Settings — User access / Agent management rules / Agent feedback sharing / Tags | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-settings |
| M-050 | Agents > Overview — Agent overview | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |
| M-051 | Agents > Tools — Plugins, skills and MCP servers | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-agent-365/admin/agent-registry-overview |

## 3. Users

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-052 | Users > Active users — User list with sortable columns | Có | `/users` (A-010), sắp xếp `users.sort` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-053 | Users > Active users — Choose columns | Có | "Choose columns" (A-010) | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-054 | Users > Active users — Filter set: standard filters | Có | Chế độ xem tất cả/thành viên/khách/tài nguyên/bị chặn/quản trị/có-không giấy phép (A-010); **lọc theo từng vai trò** ở chế độ Admins (2026-12-14, `Admins_view_lists_the_holders_of_one_role`, E2E `Lists_the_holders_of_one_admin_role`); **"Users with errors"** = "Lỗi giấy phép" ở menu Filters (BlueID 1.45, B-37; 2026-12-23, `Phase11LicenseIssuesTests`, E2E `Answers_a_license_request_and_lists_license_errors`; chạy thật với BlueID dev 1.46) | L/microsoft-365/admin/add-users/add-users |
| M-055 | Users > Active users — Filter set > New filter (custom filter pane) | Có | Lọc tên miền, quốc gia (A-010), **phòng ban, chức danh, nguồn** (`filter` của BlueID, mục 8.3); **lưu bộ lọc** cho cả tổ chức (nút Filters, `prefs.org_prefs.user_filters`, mỗi lần ghi một dòng kiểm toán); `Department_job_title_and_source_filter_the_list_and_filters_are_saved_for_the_organization`, E2E `Saves_a_filter_of_active_users_and_applies_it_again` (2026-12-15). Thành phố: BlueID chưa có thuộc tính lọc `city` — chỉ lọc được văn phòng; nút "More conditions": văn phòng, trạng thái đăng nhập, giấy phép đang có (BlueID không lọc theo SKU nên BlueAdmin đọc tiếp các trang của BlueID tới khi đủ người), áp cả cho xuất CSV và bộ lọc đã lưu (2026-12-25, `Office_sign_in_and_license_narrow_the_list_and_the_export`, E2E `Narrows_active_users_by_office_sign_in_and_license`) | L/microsoft-365/admin/add-users/add-users |
| M-056 | Users > Active users — Custom filter "Other conditions" | Có | Có "không giấy phép" và **"chỉ người đồng bộ"** (lọc Nguồn: SCIM, LDAP, đăng nhập lần đầu; 2026-12-15); **"còn hộp thư, không giấy phép"** (menu Filters, báo cáo `mailboxUsage` của BlueMail, D24; 2026-12-22, `Phase11MailboxUnlicensedTests`, E2E `Lists_people_with_a_mailbox_and_no_license`); **"có lỗi giấy phép"** (B-37; 2026-12-23) | L/microsoft-365/admin/add-users/add-users |
| M-057 | Users > Active users — Edit filter / ⋯ > Delete (custom view) | Có | Filters › "Update … with the current filter" và "Delete this filter" (đổi tên qua cùng hộp lưu); 2026-12-15, cùng phép thử với M-055 | L/microsoft-365/admin/add-users/add-users |
| M-058 | Users > Active users — Search (list > 2,000 users) | Có | Ô tìm `users.search` (A-010) | L/microsoft-365/admin/add-users/add-users |
| M-059 | Users > Add a user (wizard) — Step 1 Set up the basics | Có | A-011; `Phase2UsersTests.Add_user_with_license_end_to_end_and_products_provision` | L/microsoft-365/admin/add-users/add-users |
| M-060 | Users > Add a user (wizard) — Step 2 Assign product licenses | Có | Chọn giấy phép, ghế còn lại (A-011); bật/tắt từng ứng dụng trong gói (BlueID 1.54, B-46) | L/microsoft-365/admin/add-users/add-users |
| M-061 | Users > Add a user (wizard) — Step 3 Optional settings: Roles, Profile info | Có | Bước "Optional settings" chọn vai trò quản trị; quyền, đăng nhập còn mới và mã vai trò được kiểm trước khi tạo tài khoản; đăng nhập cũ thì sang BlueID rồi về bước Xem lại (2026-12-22, `A_new_person_gets_admin_roles_and_a_refusal_comes_before_the_account`, E2E `Gives_an_admin_role_while_adding_a_person`) | L/microsoft-365/admin/add-users/add-users |
| M-062 | Users > Add a user (wizard) — Step 4 Review and finish > Finish adding | Có | Bước Xem lại → Xong (A-011) | L/microsoft-365/admin/add-users/add-users |
| M-063 | Users > Add a user (done page) — Print credentials / email info / Save as template / Add another user | Có | Trang Xong có **In** (chỉ in phần kết quả, kể cả mật khẩu hiện một lần), **Lưu thành mẫu** (tên miền, giấy phép, hồ sơ; A-018), **Thêm người khác**, Mở người dùng; E2E `Saves_a_user_template_and_adds_a_person_from_it` (2026-12-14). **Gửi thông tin đăng nhập qua thư** (2026-12-27: tên đăng nhập, địa chỉ đăng nhập, `Sign_in_info_goes_by_email_without_the_password`); mật khẩu không bao giờ đi qua thư (D56/B-15) | L/microsoft-365/admin/add-users/add-users |
| M-064 | Users > Add multiple users — Add users via rows on the page | Có | Nút **Add a row** ở Add multiple users: gõ từng người trên lưới (không cần CSV), cùng bộ kiểm dòng của A-012; phải kiểm lại sau mỗi lần sửa mới được thêm; E2E `Adds_people_typed_as_rows_with_licenses_for_every_row` (2026-12-15) | L/microsoft-365/admin/add-users/add-users |
| M-065 | Users > Add multiple users — Upload a CSV (blank or sample template, Browse) | Có | A-012; `Phase2UsersTests.Csv_import_validates_rows_then_creates_in_background` | L/microsoft-365/admin/add-users/add-users |
| M-066 | Users > Add multiple users — Licenses step + Review > Add users | Có | Ô **Licenses for every row** + "Give to all N rows": thêm giấy phép cho mọi dòng rồi kiểm lại (chỗ ngồi, SKU), sau đó Add N users chạy nền; cùng phép thử với M-064 (2026-12-15) | L/microsoft-365/admin/add-users/add-users |
| M-067 | Users > Active users — User templates > Add a template | Có | A-018; E2E `Saves_a_user_template_and_adds_a_person_from_it` (mẫu theo tổ chức) | L/microsoft-365/admin/add-users/create-and-use-a-template-to-add-users |
| M-068 | Users > Active users — User templates > pick a template / Manage templates > Use template | Có | A-018 (thêm người theo mẫu) | L/microsoft-365/admin/add-users/create-and-use-a-template-to-add-users |
| M-069 | Users > Active users — Manage templates > Delete / Delete template | Có | A-018; `Phase2UsersTests.User_templates_are_saved_edited_and_deleted_with_audit` | L/microsoft-365/admin/add-users/create-and-use-a-template-to-add-users |
| M-070 | Users > Active users (multi-select) — Reset password (up to 40 users) | Có | A-008: tối đa 40 người/lần, in được danh sách (2026-12-26), BlueID tạo mật khẩu; `Passwords_of_several_people_are_reset_at_once_…` | L/microsoft-365/admin/add-users/reset-passwords |
| M-071 | Users > Active users (multi-select) — Manage product licenses: Assign more / Replace / Remove | Có | Thao tác hàng loạt Gán / Gỡ / **Thay** giấy phép chạy nền, kết quả từng người; Thay gán gói mới trước rồi mới gỡ gói cũ; `Bulk_replace_license_gives_the_new_one_before_taking_the_old_one`, E2E `Replaces_a_license_for_selected_people_in_one_step` (2026-12-14) | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-072 | Users > Active users (multi-select) — Change domains | Có | Actions › Change domains: chạy nền, mỗi người giữ phần tên và chuyển sang tên miền đã xác minh (đổi tên đăng nhập A-013, tên cũ thành bí danh, mỗi lần một dòng kiểm toán); `Bulk_change_domain_keeps_user_names_and_moves_them_to_the_new_domain`, E2E `Moves_selected_people_to_another_domain` (2026-12-14) | L/microsoft-365/admin/get-help-with-domains/remove-a-domain |
| M-073 | Users > Active users (multi-select) — ⋯ > Delete user | Có | Xoá hàng loạt chạy nền (A-010) | L/microsoft-365/admin/add-users/delete-a-user |
| M-074 | Users > Active users — Priority accounts page (Tag accounts / Remove tag) | Có | Đánh dấu/bỏ đánh dấu ở khung người và thao tác hàng loạt, nhãn trong danh sách, chế độ xem "Priority accounts" (lọc, xuất CSV), tối đa 250; danh sách là một nhóm riêng tư ở BlueID (D22) (2026-12-22; `Phase11PriorityAccountsTests`, E2E `Marks_a_priority_account_and_lists_it`) | L/microsoft-365/admin/security-and-compliance/priority-accounts |
| M-075 | User pane (header) — Change photo | Có | Hiện, đặt và gỡ ảnh ở đầu khung người: trình duyệt cắt vuông, vẽ lại ba cỡ 48/96/240 qua canvas (bỏ EXIF), `GET\|PUT\|DELETE users/{id}/photo` (hợp đồng 1.43, B-34), `user.photo.set`, `user.photo.remove`; 2026-12-23, `Phase11UserPhotoTests`, E2E `Sets_a_persons_photo_from_a_file`, `Shows_and_removes_a_persons_photo` | L/microsoft-365/admin/add-users/change-user-profile-photos |
| M-076 | User pane (header) — Reset password | Có | A-013 `ResetPasswordDialog` (hiện một lần), in được hoặc lưu PDF từ hộp in (2026-12-26) | L/microsoft-365/admin/add-users/reset-passwords |
| M-077 | User pane (header) — Block sign-in | Có | A-013 chặn/bỏ chặn | L/microsoft-365/admin/add-users/remove-former-employee-step-1 |
| M-078 | User pane (header) — Delete user | Có | A-015 (xoá mềm) + trình nghỉ việc A-017 (giấy phép, hộp thư, tệp) | L/microsoft-365/admin/add-users/delete-a-user |
| M-079 | User pane > Account tab — Manage username and email | Có | Khung người › "Quản lý địa chỉ email" (`AddressesDialog`): thêm/gỡ địa chỉ phụ trên tên miền đã xác minh (hợp đồng 8.7); địa chỉ chính là tên đăng nhập, đổi bằng `RenameDialog` (tên cũ thành địa chỉ phụ) (2026-12-22) | L/microsoft-365/admin/add-users/change-a-user-name-and-email-address |
| M-080 | User pane > Account tab — Manage contact information | Có | Hồ sơ sửa có ETag (A-013) | L/microsoft-365/admin/add-users/change-a-user-name-and-email-address |
| M-081 | User pane > Account tab — Sign out of all sessions | Có | A-013 "Sign out of all sessions" | L/microsoft-365/admin/add-users/remove-former-employee-step-1 |
| M-082 | User pane > Account tab — Groups > Manage groups > Assign memberships | Có | Nút "Manage groups" trong khung người: thêm vào/bỏ khỏi nhóm (trừ nhóm động) qua API thành viên nhóm, có kiểm toán; E2E `Adds_a_person_to_a_group_and_takes_them_out_from_their_panel` (2026-12-14) | L/microsoft-365/admin/create-groups/add-or-remove-members-from-groups |
| M-083 | User pane > Account tab — Roles > Manage roles | Có | Nút "Manage roles" trong khung người: gán/bỏ vai trò toàn tenant (vai trò theo đơn vị tổ chức đổi ở trang Vai trò), BlueID quyết định ai được gán gì; E2E `Assigns_and_removes_an_admin_role_from_the_persons_panel` (2026-12-14) | L/microsoft-365/admin/add-users/admin-roles-page |
| M-084 | User pane > Licenses and apps tab — Licenses section + Apps toggles > Save changes | Có | Gán/gỡ giấy phép (A-013, A-041); bật/tắt từng ứng dụng trong gói (BlueID 1.54, B-46; 2026-12-23, `Phase11LicensePlansTests`, E2E `Turns_apps_of_a_license_off_for_a_person_and_adds_a_platform_domain`) | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-085 | User pane > Mail tab — Read and manage permissions | Có | Thẻ BlueMail của người: "Toàn quyền đọc" (`fullAccess`) (P-MAIL-19, BlueMail ở production 2026-12-26) | L/microsoft-365/admin/add-users/give-mailbox-permissions-to-another-user |
| M-086 | User pane > Mail tab — Send as permissions | Có | Thẻ BlueMail của người: "Gửi với tư cách" (`sendAs`) (P-MAIL-19, BlueMail ở production 2026-12-26) | L/microsoft-365/admin/add-users/give-mailbox-permissions-to-another-user |
| M-087 | User pane > Mail tab — Send on behalf of permissions | Có | Thẻ BlueMail của người: "Gửi thay" (`sendOnBehalf`) (P-MAIL-19, BlueMail ở production 2026-12-26) | L/microsoft-365/admin/add-users/give-mailbox-permissions-to-another-user |
| M-088 | User pane > Mail tab — Email apps | Có | Thẻ BlueMail: chương trình thư (IMAP/SMTP) và web thư bật/tắt theo người (P-MAIL-20, 2026-12-26); không có di động vì BlueMail chưa có ứng dụng di động | L/microsoft-365/admin/email/office-365-user-email-settings |
| M-089 | User pane > Mail tab — Show in global address list | Có | Thẻ BlueMail: "Hiện trong sổ địa chỉ" (`showInAddressList`, P-MAIL-20, 2026-12-26) | L/microsoft-365/admin/email/office-365-user-email-settings |
| M-090 | User pane > Mail tab — Manage email forwarding | Có | Thẻ BlueMail: chuyển tiếp, giữ bản sao (A-014, P-MAIL-04) | L/microsoft-365/admin/email/configure-email-forwarding |
| M-091 | User pane > Mail tab — Automatic replies | Có | Thẻ BlueMail: trả lời tự động (P-MAIL-04) | L/microsoft-365/admin/email/office-365-user-email-settings |
| M-092 | User pane > Mail tab — Convert to shared mailbox | Có | Bước nghỉ việc `convert-to-shared-mailbox` (A-017, BlueID 1.24) | L/microsoft-365/admin/email/convert-user-mailbox-to-shared-mailbox |
| M-093 | User pane > OneDrive tab — Get access to files > Create link to files | Có | Thẻ BlueDrive: liên kết tới ổ (P-DRIVE-04); chuyển tệp khi nghỉ việc (A-017) | L/microsoft-365/admin/add-users/remove-former-employee-step-5 |
| M-094 | User pane > Devices tab — (listed in mobile app capabilities as "wipe device data") | Cố ý khác | A-099 (D16): bộ Blue không quản lý thiết bị | L/microsoft-365/admin/admin-overview/admin-mobile-app |
| M-095 | Users > Active users — MFA (security defaults / Conditional Access in Entra) | Có | Đặt lại MFA (A-013), chính sách MFA mặc định (A-061) | L/microsoft-365/admin/security-and-compliance/set-up-multi-factor-authentication |
| M-096 | Offboarding guide (7 steps) — Block sign-in, save mailbox, wipe device, forward/convert mail, hand over OneDrive, remove licence, delete account | Có | A-017; `Phase5ProductsTests.Offboarding_previews_then_runs_…` | L/microsoft-365/admin/add-users/remove-former-employee |
| M-097 | Users > Contacts — Mail contacts list | Có | `/users/contacts` (A-019, P-MAIL-12) | L/microsoft-365/admin/email/add-user-or-contact-to-distribution-list |
| M-098 | Users > Guest users — Guest list | Có | `/users/guests` (A-016) | L/microsoft-365/admin/add-users/about-guest-users |
| M-099 | Users > Guest users — Delete a user (remove guest) | Có | Gỡ khách (A-016) | L/microsoft-365/admin/create-groups/manage-guest-access-in-groups |
| M-100 | Users > Deleted users — Restore user (single or multi) | Có | Khôi phục từng người hoặc chọn nhiều người rồi **Restore N users** (chạy nền, kết quả từng người); khôi phục một người xong thì mời đặt mật khẩu mới ngay (2026-12-26); nhiều người thì đặt ở Reset password (tối đa 40 người); E2E `Restores_several_deleted_users_in_one_go` (2026-12-14) | L/microsoft-365/admin/add-users/restore-user |
| M-101 | Users > Deleted users — Username conflict handling | Có | BlueID giữ chỗ tên của người đã xoá tới khi xoá hẳn nên khôi phục không bao giờ trùng (hợp đồng 1.43, B-33); đặt tên đang giữ chỗ cho người khác thì báo rõ phải khôi phục hoặc xoá hẳn người cũ trước; 2026-12-23, `A_deleted_persons_name_stays_reserved_until_they_are_deleted_for_good` | L/microsoft-365/admin/add-users/restore-user |
| M-102 | Users > Deleted users — Proxy-address conflict handling | Có | Như M-101: mọi địa chỉ của người đã xoá cũng được giữ chỗ (hợp đồng 1.43, B-47) | L/microsoft-365/admin/add-users/restore-user |
| M-103 | Users (sync) — Microsoft Entra preparation page / directory sync link | Có | `/health/directory-sync` (A-069); cài đặt ở cổng BlueID; cảnh báo kết nối đang hỏng (B-52, 2026-12-25) | L/microsoft-365/enterprise/set-up-directory-synchronization |

## 4. Teams & groups

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-104 | Teams & groups > Active teams & groups — Tab: Teams & Microsoft 365 groups | Có | Loại nhóm **Collaboration** (BlueID 1.84, B-59) ở tab riêng; thêm nhóm có thư, chủ, công khai/riêng tư, cho khách vào; thẻ **Apps** của nhóm mở hộp thư chung, không gian chat, site. E2E `Adds_a_collaboration_group_and_reads_its_apps_and_activity` (1366×768, 375×812). Đạt với bản dev thật của BlueID, BlueMail, BlueChat, BlueDrive (2026-12-27); các bản đó chưa lên bản thật | L/microsoft-365/admin/get-help-with-domains/remove-a-domain |
| M-105 | Active teams & groups — Tab: Distribution list | Có | Tab Phân phối (A-022) | L/microsoft-365/admin/setup/create-distribution-lists |
| M-106 | Active teams & groups — Tab: Security groups | Có | Tab Bảo mật (A-022) | L/microsoft-365/admin/email/create-edit-or-delete-a-security-group |
| M-107 | Active teams & groups — Mail-enabled security group type | Có | Loại "Mail-enabled security" (A-020) | L/microsoft-365/admin/create-groups/compare-groups |
| M-108 | Active teams & groups — Filter > Ownerless groups | Có | Công tắc "Only groups without an owner" ở Active teams & groups: BlueAdmin đọc chủ của từng nhóm theo loại và tìm kiếm, mỗi trang xét 500 nhóm, nút Tiếp xét các nhóm sau; `Ownerless_filter_lists_only_groups_nobody_owns` (2026-12-14) | L/microsoft-365/admin/create-groups/ownerless-groups-teams |
| M-109 | Add Microsoft 365 group (wizard) — Basics → Owners → Members → Settings → Review → Create group | Có | Trình 5 bước: Cơ bản (loại, tên, mô tả, kiểu thành viên/luật) → Chủ nhóm → Thành viên (bỏ qua với nhóm động) → Cài đặt (địa chỉ thư, quyền riêng tư) → Xem lại; tạo nhóm ở BlueID rồi thêm từng chủ/thành viên qua API có kiểm toán; E2E `Creates_a_group_gives_it_a_licence_and_deletes_it` (2026-12-15); không tạo không gian BlueChat kèm (A-022) | L/microsoft-365/admin/create-groups/create-groups |
| M-110 | Add a distribution list (wizard) — Set up the basics → Assign owners → Add members → Edit settings → Review and finish | Có | Tạo nhóm phân phối (A-020); cho người ngoài gửi thư ở thẻ Email của nhóm sau khi tạo (P-MAIL-22, 2026-12-26) | L/microsoft-365/admin/setup/create-distribution-lists |
| M-111 | Add a security group (wizard) — Basics → Edit settings ("Microsoft Entra roles can be assigned to the group") → Create group | Có | Nhóm bảo mật có thành viên chọn sẵn: công tắc **Admin roles** ở bước Settings của trình hướng dẫn (BlueID 1.86, B-57); chỉ quản trị viên toàn cục, không đổi lại được về sau. `Phase3GroupsRolesTests`, E2E `Makes_a_group_for_admin_roles_and_gives_it_one` (1366×768, 375×812). Đạt với BlueID dev thật (1.87, 2026-12-27, `RealBlueIdE2ETests.Release_track_collaboration_group_and_group_with_a_role_round_trip_at_BlueID`); BlueID bản thật có từ 2026-12-27 (1.89); BlueAdmin chờ deploy | L/microsoft-365/admin/email/create-edit-or-delete-a-security-group |
| M-112 | Group pane > General tab — Edit name and description | Có | Sửa tên/mô tả (A-020) | L/microsoft-365/admin/create-groups/manage-groups |
| M-113 | Group pane > General tab — Email addresses > Edit (primary + aliases) | Có | Đổi địa chỉ của nhóm có thư ở "Edit group" (`PATCH groups/{id}`, tên miền đã xác minh; 2026-12-22, `A_group_gets_another_address_on_a_verified_domain`, E2E `Changes_the_address_of_a_distribution_list`); địa chỉ phụ thêm/gỡ ở thẻ General › "Manage email addresses" (`POST/DELETE groups/{id}/aliases`, hợp đồng BlueID 1.44; 2026-12-23, `A_group_has_extra_addresses`, chạy thật với BlueID dev); BlueID trước 1.44 không trả `addresses` thì không hiện nút | L/microsoft-365/admin/create-groups/manage-groups |
| M-114 | Group pane > General tab — Add owners | Có | Thêm chủ (A-020) | L/microsoft-365/admin/email/create-edit-or-delete-a-security-group |
| M-115 | Group pane > General tab — Delete group | Có | Xoá nhóm có xác nhận (A-020) | L/microsoft-365/admin/email/create-edit-or-delete-a-security-group |
| M-116 | Group pane > Membership tab — Owners > Add owners / X to remove | Có | Thêm/gỡ chủ (A-020) | L/microsoft-365/admin/create-groups/add-or-remove-members-from-groups |
| M-117 | Group pane > Membership tab — Members > Add members / X to remove | Có | Thêm/gỡ thành viên, gồm khách (A-020) | L/microsoft-365/admin/create-groups/add-or-remove-members-from-groups |
| M-118 | Group pane > Members tab (DL/security) — View all and manage members > Add members / Remove members | Có | Thành viên là người, nhóm, hoặc liên hệ thư (thẻ Email của khung nhóm; P-MAIL-22, 2026-12-26, `Outside_senders_and_contacts_of_a_group_are_changed_at_BlueMail`) | L/microsoft-365/admin/email/add-user-or-contact-to-distribution-list |
| M-119 | Group pane > Settings tab — Send copies of group conversations and events to group members | Có | Công tắc gửi bản sao thư và lịch của nhóm cho thành viên ở thẻ thư của nhóm; hiện khi BlueMail trả `copyToMembers`. `Phase11CollaborationGroupsTests`. Mail thử với bản dev, đạt (2026-12-27); đã lên bản thật 2026-12-28 | L/microsoft-365/admin/create-groups/manage-groups |
| M-120 | Group pane > Settings tab — Let people outside the organization email this group | Có | Khung nhóm › Email: cho người ngoài tổ chức gửi thư tới nhóm (P-MAIL-22, 2026-12-26) | L/microsoft-365/admin/create-groups/manage-groups |
| M-121 | Teams & groups > Deleted groups — Restore group | Có | `/groups/deleted` (A-024, B-19) | L/microsoft-365/admin/create-groups/restore-deleted-group |
| M-122 | Teams & groups > Shared mailboxes — + Add a shared mailbox | Có | `/groups/shared-mailboxes` (A-025) | L/microsoft-365/admin/email/create-a-shared-mailbox |
| M-123 | Shared mailbox pane — Basic information > Edit | Có | Khung tài khoản tài nguyên sửa tên như người dùng, phòng sửa thêm sức chứa và vị trí (`PATCH` với `capacity`, `location`, hợp đồng 8.6); không có nút mật khẩu/chặn/phiên/MFA vì tài khoản không đăng nhập (2026-12-20) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-124 | Shared mailbox pane — Email addresses > Edit | Có | Cùng hộp "Quản lý địa chỉ email" như M-079, cho hộp thư dùng chung, phòng và thiết bị (2026-12-22) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-125 | Shared mailbox pane — Members > Edit (Add members / Remove member) | Có | Quyền truy cập ở thẻ BlueMail (A-021, A-025) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-126 | Shared mailbox pane — Manage mailbox permissions (Read and manage / Send as / Send on behalf) | Có | Đọc toàn quyền / gửi với tư cách / gửi thay (P-MAIL-04) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-127 | Shared mailbox pane — Email forwarding > Edit | Có | Thẻ BlueMail của hộp thư: địa chỉ chuyển tiếp, giữ bản sao (P-MAIL-21, BlueMail ở production 2026-12-26; E2E `Changes_the_settings_of_a_shared_mailbox`) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-128 | Shared mailbox pane — Automatic replies > Edit | Có | Thẻ BlueMail của hộp thư: bật trả lời tự động và nội dung (P-MAIL-21, BlueMail ở production 2026-12-26; E2E `Changes_the_settings_of_a_shared_mailbox`) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-129 | Shared mailbox pane — Sent items > Edit | Có | Thẻ BlueMail của hộp thư: lưu thư gửi với tư cách / gửi thay (P-MAIL-21, BlueMail ở production 2026-12-26; E2E `Changes_the_settings_of_a_shared_mailbox`) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-130 | Shared mailbox pane — Email apps > Edit | Có | Thẻ BlueMail của hộp thư: bật/tắt chương trình thư (IMAP/SMTP) (P-MAIL-21, BlueMail ở production 2026-12-26; E2E `Changes_the_settings_of_a_shared_mailbox`) | L/microsoft-365/admin/email/configure-a-shared-mailbox |
| M-131 | Settings > Org settings > Microsoft 365 Groups — Let group members outside your organization access group content | Có | Đặt theo từng nhóm (cho khách vào hay không) lúc thêm và ở thẻ chi tiết của nhóm cộng tác; Microsoft đặt chung cho cả tổ chức. `Phase11CollaborationGroupsTests`. Thiết lập chung cho cả tổ chức: Cài đặt › Bảo mật và quyền riêng tư › Khách trong nhóm cộng tác (2026-12-27, BlueID 1.89, B-61; `The_organization_keeps_guests_out_of_every_collaboration_group`); đọc, tắt, bật đạt với BlueID dev thật (cùng ngày). Các sản phẩm chặn khách theo `guestAccess`: BlueMail không mở thư nhóm cho khách nên đáp ứng sẵn (P-MAIL-30); BlueChat (P-CHAT-27) và BlueDrive (P-DRIVE-27) đạt với một khách thật ở dev; BlueDrive đã lên bản thật 2026-12-28 | L/microsoft-365/solutions/microsoft-365-guest-settings |
| M-132 | Settings > Org settings > Microsoft 365 Groups — Let group owners add people outside your organization to groups | Có | Cài đặt › Khách: ai được mời (A-064) và ô riêng cho chủ nhóm mời vào nhóm mình (BlueID 1.49, B-42; 2026-12-23, `Phase5ProductsTests`, E2E `Limits_guest_invitations_to_partner_domains`) | L/microsoft-365/solutions/microsoft-365-guest-settings |
| M-133 | Settings > Org settings > Microsoft 365 Groups — Ownerless group policy (Configure policy wizard) | Có | Nhóm › Chính sách › "Ownerless groups": số thành viên nhận thư mỗi nhóm (1–90), lời nhắn, "Email members now" chạy việc nền gửi thư cho thành viên các nhóm không chủ (`group.ownerless.notify`); **gửi định kỳ hằng tuần** 0–12 tuần mỗi nhóm, việc nền bằng thẻ ứng dụng (D25; 2026-12-22, `Phase11OwnerlessReminderTests`); thư có đường dẫn riêng cho từng thành viên để đồng ý hoặc từ chối làm chủ (BlueID 1.53, B-45; 2026-12-23, `Phase11OwnerlessReminderTests`) — `Ownerless_policy_is_saved_and_emails_members_of_groups_nobody_owns`, E2E `Emails_members_of_groups_nobody_owns` | L/microsoft-365/admin/create-groups/ownerless-groups-teams |
| M-134 | Group policies (Entra) — Expiration policy | Có | A-023 (B-22) | L/microsoft-365/admin/create-groups/office-365-groups-expiration-policy |
| M-135 | Group policies (Entra) — Naming policy (prefix/suffix, blocked words) | Có | A-023; không có biến theo thuộc tính | L/microsoft-365/admin/create-groups/groups-naming-policy |
| M-136 | Billing > Licenses — Group-based licensing (Assign licenses to a group, Unassign, Reprocess) | Có | A-041 (B-12); chưa có "xử lý lại" | L/microsoft-365/admin/manage/manage-group-licenses |

## 5. Roles

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-137 | Roles > Role assignments — Tabs: Microsoft Entra ID, Exchange, Intune, Billing | Có | Tab nguồn BlueID / sản phẩm (A-031) | L/microsoft-365/admin/add-users/admin-roles-page |
| M-138 | Roles > Role assignments — Role detail > Assigned tab > Add users / Add groups | Có | Gán vai trò BlueID cho người hoặc nhóm (nhóm tạo riêng cho việc đó, BlueID 1.86, B-57), vai trò sản phẩm cho người hoặc nhóm; người có vai trò qua nhóm hiện "through …" và chỉ gỡ được ở nhóm. Phép thử như M-111. Đạt với BlueID dev thật (1.87, 2026-12-27, `RealBlueIdE2ETests.Release_track_collaboration_group_and_group_with_a_role_round_trip_at_BlueID`); BlueID bản thật có từ 2026-12-27 (1.89); BlueAdmin chờ deploy | L/microsoft-365/admin/add-users/admin-roles-page |
| M-139 | Roles > Role assignments — Compare roles (up to 3) | Có | Chọn tối đa 3 vai trò (ô chọn ở bảng vai trò BlueID) → **Compare roles**: bảng từng quyền BlueAdmin (`roles.permission`) × vai trò; E2E `Searches_roles_and_compares_up_to_three` (2026-12-15) | L/microsoft-365/admin/add-users/admin-roles-page |
| M-140 | Roles > Role assignments — Export admin list | Có | A-031 "Xuất danh sách quản trị" | L/microsoft-365/admin/add-users/admin-roles-page |
| M-141 | Roles > Role assignments — Search / Filter | Có | Ô **Search roles** lọc cả vai trò BlueID và vai trò sản phẩm theo tên, mã, mô tả, sản phẩm (phía máy khách); cùng phép thử với M-139 (2026-12-15) | L/microsoft-365/admin/add-users/admin-roles-page |
| M-142 | Roles > Role assignments — Role descriptions (built-in roles list) | Có | `roles.description` (A-030) | L/microsoft-365/admin/add-users/about-admin-roles |
| M-143 | Roles > Administrative units — Create or delete administrative units | Có | `/roles/org-units` (A-032) | L/entra/identity/role-based-access-control/administrative-units |
| M-144 | Roles > Administrative units — Add or remove members | Có | Thêm/gỡ người (A-032) và nhóm ở khung của đơn vị; quản trị viên theo đơn vị xem, tạo, sửa, xoá, khôi phục nhóm của đơn vị mình (BlueID 1.48, B-40; 2026-12-23, `A_unit_admin_manages_only_the_groups_of_the_unit`, E2E `A_unit_groups_admin_adds_a_group_to_their_unit`) | L/entra/identity/role-based-access-control/administrative-units |
| M-145 | Roles > Administrative units — Assign administrative unit-scoped administrators | Có | Giao vai trò cho đơn vị (A-032) | L/entra/identity/role-based-access-control/administrative-units |
| M-146 | Roles > Administrative units — AU-scoped admin abilities | Có | Người có vai trò theo đơn vị (BlueID `me/admin-access`, hợp đồng 1.42, B-32) vào được BlueAdmin: chỉ thấy Người dùng › Đang hoạt động với người của đơn vị mình và đơn vị con; sửa, đổi tên, địa chỉ email, chặn, đặt lại mật khẩu/MFA, xoá, thao tác hàng loạt theo đúng vai trò; mọi phần toàn tenant đóng. Có thêm vai trò toàn tenant thì đọc theo vai trò đó, ghi chỉ trong đơn vị (D21). Thêm người vào đơn vị của mình và đơn vị con (hợp đồng 1.43, B-35; không giấy phép, không vai trò; `A_unit_user_admin_adds_people_to_their_units_only`, chạy thật với BlueID dev 2026-12-23). BlueID chưa lên 1.42 thì như cũ (2026-12-22) | L/entra/identity/role-based-access-control/administrative-units |
| M-147 | Roles — Privileged Identity Management (just-in-time roles) | Ngoài phạm vi | Thuộc cổng quản trị BlueID (như Entra), không ở admin center | L/entra/id-governance/privileged-identity-management/pim-configure |

## 6. Resources

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-148 | Resources > Rooms & equipment — + Add resource | Có | `/groups/resources` (A-026) | L/microsoft-365/admin/manage/room-and-equipment-mailboxes |
| M-149 | Rooms & equipment > Add resource — Fields: Room or Equipment, Name, Email, Capacity, Location, Phone number | Có | Sức chứa, vị trí (A-026, M-123); **điện thoại** = "Office phone" (`businessPhone`) của khung người, vì hợp đồng 8.6 sửa tài nguyên như người dùng (2026-12-21, `Resource_accounts_change_name_capacity_and_location`, E2E `Edits_a_room_without_sign_in_actions`) | L/microsoft-365/admin/manage/room-and-equipment-mailboxes |
| M-150 | Resources > Sites — SharePoint site collections | Có | `/groups/sites` (A-027, P-DRIVE-12) | L/microsoft-365/admin/admin-overview/admin-center-overview |

## 7. Billing

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-151 | Billing > Purchase services / Marketplace — Try or buy a subscription; buy from trial | Một phần | Khung Mua thêm: "Mua ngay" cho gói có giá (số giấy phép, kỳ thanh toán, tổng tiền), trả ở trang nhà cung cấp; gói không có giá vẫn là yêu cầu (A-042) — `Seats_are_bought_at_the_provider_and_it_emails_new_invoices`, E2E `Buys_licenses_online_and_has_invoices_emailed` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/try-or-buy-microsoft-365 |
| M-152 | Billing > Your products — Products tab (filter e.g. Self-service) | Có | `/billing` (A-040) | L/microsoft-365/commerce/subscriptions/manage-self-service-purchases-admins |
| M-153 | Billing > Your products — Self-service trials tab | Cố ý khác | D17, A-042: không có mua tự phục vụ của người dùng | L/microsoft-365/commerce/subscriptions/manage-self-service-purchases-admins |
| M-154 | Billing > Your products — Export users | Có | "Export users" ở mỗi sản phẩm và giấy phép: CSV những người giữ giấy phép đó (`GET /api/users/export?view=licensed&sku=…`; 2026-12-22, `Exports_the_people_who_hold_one_license`) | L/microsoft-365/commerce/subscriptions/manage-self-service-purchases-admins |
| M-155 | Billing > Your products > Apps — Third-party (SaaS) apps; Manage in publisher's portal | Cố ý khác | A-043: không có ứng dụng bên thứ ba | L/microsoft-365/commerce/manage-saas-apps |
| M-156 | Subscription details — Buy licenses / Remove licenses | Có | Yêu cầu mua thêm ghế và **giảm ghế** gửi người điều hành (A-042; BlueAdmin không ghi gói) — `Requests_to_remove_seats_change_or_cancel_a_subscription_reach_the_operator` | L/microsoft-365/commerce/licenses/buy-licenses |
| M-157 | Subscription details — Add-ons > Find more add-ons in Marketplace | Cố ý khác | A-043: không có add-on ngoài | L/microsoft-365/commerce/buy-or-edit-an-add-on |
| M-158 | Subscription details — Edit recurring billing (On/Off) | Một phần | Hoá đơn và thanh toán › Gia hạn tự động: bật/tắt theo gói, hỏi lại trước khi tắt — `An_invoice_is_paid_and_payment_methods_and_recurring_billing_change_at_the_provider`, E2E `Pays_an_invoice_and_changes_payment_methods_and_recurring_billing` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/subscriptions/renew-your-subscription |
| M-159 | Subscription details — Change to a different subscription / View upgrades recommended for your org | Có | Yêu cầu "dùng thử → trả phí" và **đổi sang gói khác** (chọn SKU đích) gửi người điều hành (A-042) | L/microsoft-365/commerce/subscriptions/upgrade-to-different-plan |
| M-160 | Subscription details — Edit settings (subscription length & billing frequency) / Edit billing frequency | Một phần | Hoá đơn và thanh toán › Gia hạn tự động: đổi kỳ thanh toán hằng tháng/hằng năm từ kỳ kế tiếp — `An_invoice_is_paid_and_payment_methods_and_recurring_billing_change_at_the_provider`, E2E `Pays_an_invoice_and_changes_payment_methods_and_recurring_billing` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/billing-and-payments/change-payment-frequency |
| M-161 | Subscription details — Cancel subscription | Có | Yêu cầu **huỷ gói**: cảnh báo và gõ lại mã gói để xác nhận; người điều hành huỷ ở BlueID (`billing.purchase.request`) | L/microsoft-365/commerce/subscriptions/cancel-your-subscription |
| M-162 | Subscription details — Reactivate (Subscription status) | Có | Gói SUSPENDED/EXPIRED hiện trạng thái và nút "Kích hoạt lại" mở sẵn yêu cầu gia hạn với số ghế cũ (A-042) | L/microsoft-365/commerce/subscriptions/reactivate-your-subscription |
| M-163 | Subscription details — View scheduled changes | Có | Thay đổi đã hẹn (số ghế, đổi SKU) dưới số ghế của gói ở Sản phẩm và Giấy phép; thay đổi không thực hiện được hiện kèm lý do; ngày hết gói như trước (BlueID 1.50, B-41; 2026-12-23, E2E `Shows_the_planned_changes_of_a_subscription`) | L/microsoft-365/commerce/subscriptions/view-scheduled-changes |
| M-164 | Subscription details — Delete subscription | Cố ý khác | Người điều hành quản gói (`/admin/v1/platform`, A-102) | L/microsoft-365/commerce/close-your-account |
| M-165 | Storage — SharePoint/OneDrive storage options (pay-as-you-go or packs) | Cố ý khác | D17: dung lượng không bán riêng; hạn mức đặt ở BlueDrive (A-027) | L/microsoft-365/commerce/add-storage-space |
| M-166 | Billing > Licenses — Product list → Assign licenses (≤20 users/groups at once) | Có | Nút "Gán" trên từng SKU ở trang Giấy phép: chọn tối đa 20 người và nhóm; người qua việc nền hàng loạt, nhóm qua gán theo nhóm (A-041) | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-167 | Billing > Licenses — Turn apps and services on or off | Có | Ô chọn ứng dụng khi gán ở trang Giấy phép, ở người và ở nhóm (BlueID 1.54, B-46). Mail, Chat, Drive, Office chưa khai ứng dụng con nên với các SKU đó chưa hiện | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-168 | Billing > Licenses — Unassign licenses | Có | Gỡ theo người, hàng loạt (A-010), theo nhóm (A-041) | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-169 | Billing > Licenses — Errors & Issues tab (retry, View errors and issues) | Có | Thẻ "Errors and issues" ở trang Giấy phép: người, SKU, nhóm, nguyên nhân, từ lúc nào; "Check again" đọc lại (BlueID tính ngay lúc hỏi nên không có lệnh gán lại) (B-37; 2026-12-23, `Phase11LicenseIssuesTests`, E2E `Answers_a_license_request_and_lists_license_errors`; chạy thật với BlueID dev 1.46) | L/microsoft-365/admin/manage/assign-licenses-to-users |
| M-170 | Billing > Licenses — Requests tab (approve/deny; Connect your request process) | Có | Thẻ "Requests": lọc theo trạng thái, duyệt (gán ngay, báo số chỗ trống) hoặc từ chối kèm lời nhắn; số yêu cầu chờ ở thẻ Giấy phép của trang chủ (BlueID 1.46, B-38; 2026-12-23, `Phase11LicenseIssuesTests`, E2E `Answers_a_license_request_and_lists_license_errors`; chạy thật với BlueID dev 1.46). "Connect your request process": lời nhắn và đường dẫn của tổ chức thay cho yêu cầu mới (BlueID 1.57, B-49; `The_organizations_own_request_process_is_kept_at_BlueID_and_checked`); khi duyệt có thể tắt bớt ứng dụng con của giấy phép (2026-12-25, `An_approval_can_leave_apps_of_the_license_off`); "Share request" gửi yêu cầu cho đồng nghiệp qua thư (2026-12-26) | L/microsoft-365/commerce/licenses/manage-license-requests |
| M-171 | Billing > Licenses — Auto-claim policy tab (Turn on setting, create policy) | Có | A-048 (B-23) | L/microsoft-365/commerce/licenses/manage-auto-claim-policies |
| M-172 | Billing > Licenses — ISV app licences (Assign/Unassign) | Cố ý khác | A-043: không có ứng dụng bên thứ ba | L/microsoft-365/commerce/licenses/manage-third-party-app-licenses |
| M-173 | Billing > Bills & payments — Invoices tab (date range, Change billing account, Download invoice PDF) | Có | `/billing/bills` (A-044); chờ chọn nhà cung cấp thật (D17) | L/microsoft-365/commerce/billing-and-payments/view-your-bill-or-invoice |
| M-174 | Billing > Bills & payments — Pay now (card, partial payments) | Một phần | Nút "Trả ngay" ở hoá đơn chưa trả: toàn bộ hoặc một phần, trả ở trang nhà cung cấp — `An_invoice_is_paid_and_payment_methods_and_recurring_billing_change_at_the_provider`, E2E `Pays_an_invoice_and_changes_payment_methods_and_recurring_billing` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/billing-and-payments/pay-for-your-subscription |
| M-175 | Billing > Bills & payments — Payment methods tab (Add a payment method) | Một phần | Danh sách phương thức thanh toán, đặt mặc định, gỡ; thêm ở trang nhà cung cấp, BlueAdmin không giữ thẻ — `An_invoice_is_paid_and_payment_methods_and_recurring_billing_change_at_the_provider`, E2E `Pays_an_invoice_and_changes_payment_methods_and_recurring_billing` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/billing-and-payments/manage-payment-methods |
| M-176 | Billing > Billing accounts — Billing account list + details (Edit name, Update sold to, Update registration) | Có | `/billing/accounts` (A-045), sửa ở trang nhà cung cấp | L/microsoft-365/commerce/manage-billing-accounts |
| M-177 | Billing > Billing accounts — Set as default billing account | Cố ý khác | A-044: một tổ chức một tài khoản thanh toán | L/microsoft-365/commerce/manage-billing-accounts |
| M-178 | Billing > Billing accounts — Billing profiles tab (name, status, bill-to address, roles) | Cố ý khác | A-044: không có hồ sơ thanh toán | L/microsoft-365/commerce/billing-and-payments/manage-billing-profiles |
| M-179 | Billing > Billing accounts — Bill-to address > Edit | Có | A-045 (trang nhà cung cấp) | L/microsoft-365/commerce/billing-and-payments/change-your-billing-addresses |
| M-180 | Billing > Billing accounts — Update contact preferences | Ngoài phạm vi | Tuỳ chọn tiếp thị của Microsoft | L/microsoft-365/admin/manage/change-address-contact-and-more |
| M-181 | Billing notifications — Get invoices in email attachments; Add account payable contact | Một phần | Người nhận thư thanh toán (A-047); "Hoá đơn qua thư": địa chỉ nhận, kèm PDF, nhà cung cấp gửi — `Seats_are_bought_at_the_provider_and_it_emails_new_invoices`, E2E `Buys_licenses_online_and_has_invoices_emailed` (2026-12-31, hợp đồng docs/07 1.1); chỉ chạy thật khi có nhà cung cấp (D17) | L/microsoft-365/commerce/billing-and-payments/manage-billing-notifications |
| M-182 | Billing > Pay-as-you-go services — Billing policies tab > Add a billing policy | Ngoài phạm vi | Gắn Azure subscription | L/microsoft-365/commerce/services/pay-as-you-go-setup-billing-node |
| M-183 | Setup > Activate pay-as-you-go services — Settings tab (Storage > Backup, Billing) | Ngoài phạm vi | Microsoft 365 Backup / dịch vụ trả theo dùng | L/microsoft-365/backup/backup-setup |

## 8. Support

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-184 | Support > Help & support — Support assistant search | Có | Gợi ý bài khi gõ (A-006, A-090) | L/microsoft-365/admin/get-help-support |
| M-185 | Support > New service request — Contact support (phone or email, Contact me) | Có | Yêu cầu `BA-…`, liên hệ, mức (A-090); cố ý không gọi lại điện thoại | L/microsoft-365/admin/get-help-support |
| M-186 | Support > New service request — Volume licensing support request (License ID/VL agreement) | Ngoài phạm vi | Volume licensing của Microsoft | L/microsoft-365/admin/get-help-support |
| M-187 | Support > View service requests — Service request list / status | Có | Trang Hỗ trợ, lọc, xuất CSV (A-091) | L/microsoft-365/admin/admin-overview/admin-mobile-app |
| M-188 | Support (Enhanced engagements) — Engineering escalations, nudge status/timeline | Có | "Nhắc hỗ trợ" ở yêu cầu đang mở: lý do, ghi chú, trạng thái (đã gửi/đã tiếp nhận/đã xử lý), số lần, người và lúc nhắc gần nhất, diễn biến; bàn hỗ trợ lọc và trả lời lời nhắc (`support.nudge`) — `An_organization_nudges_support_and_follows_what_became_of_it`, E2E `Nudges_support_and_follows_the_timeline` (2026-12-25). Lời nhắc kèm tệp; bàn hỗ trợ chuyển yêu cầu lên kỹ thuật (mã, ghi chú, bốn trạng thái), tổ chức xem diễn biến và lọc riêng — `A_nudge_carries_files_and_a_request_goes_to_engineering_and_back` (2026-12-27) | L/microsoft-365/admin/whats-new-in-preview |
| M-189 | Support integration — ServiceNow integration (retired May 2025) | Cố ý khác | A-068: tích hợp hỗ trợ ngoài ngoài phạm vi; đi qua bàn hỗ trợ A-100 | L/microsoft-365/admin/manage/servicenow-overview |

## 9. Settings — Domains, Search & intelligence, Integrated apps, Partners, Backup, Viva

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-190 | Settings > Domains — + Add domain (wizard) | Có | A-050; `Phase4BillingDomainsTests.A_domain_is_added_…` | L/microsoft-365/admin/setup/add-domain |
| M-191 | Settings > Domains — Buy domain | Cố ý khác | A-052 (D16): không bán tên miền | L/microsoft-365/admin/get-help-with-domains/buy-a-domain-name |
| M-192 | Settings > Domains — Status column + ⋯ > Check health | Có | Kiểm DNS ngay, trạng thái (A-050) | L/microsoft-365/admin/get-help-with-domains/find-and-fix-issues |
| M-193 | Settings > Domains — Set as default | Có | Đặt mặc định (A-050) | L/microsoft-365/admin/setup/domains-faq |
| M-194 | Domain properties — Remove domain | Có | Gỡ, chặn khi còn dùng (A-050) | L/microsoft-365/admin/get-help-with-domains/remove-a-domain |
| M-195 | Domain properties — Add onmicrosoft domain / Make fallback domain | Có | Thêm tên miền nền tảng, đặt làm dự phòng, gỡ tên miền mặc định về dự phòng (BlueID 1.55, B-48; `Phase11LicensePlansTests`) | L/microsoft-365/admin/setup/add-or-replace-your-onmicrosoftcom-domain |
| M-196 | Domain properties — Transfer domain / Registration tab / Complete domain transfer | Cố ý khác | A-052: không bán nên không chuyển tên miền | L/microsoft-365/admin/get-help-with-domains/transfer-a-domain-from-microsoft-to-another-host |
| M-197 | Domains — DNS records reference (any DNS host, per registrar) | Có | Bảng DNS gộp mọi sản phẩm, tải zone (A-050) | L/microsoft-365/admin/get-help-with-domains/create-dns-records-at-any-dns-hosting-provider |
| M-198 | Settings > Search & intelligence — Microsoft Search admin portal | Ngoài phạm vi | Microsoft Search (A-098, D16) | L/microsoftsearch/setup-microsoft-search |
| M-199 | Search & intelligence > Answers — Bookmarks (create, publish/draft, CSV import) | Ngoài phạm vi | Microsoft Search (A-098) | L/microsoftsearch/manage-bookmarks |
| M-200 | Search & intelligence — Search admin / Search editor roles | Ngoài phạm vi | Microsoft Search (A-098) | L/microsoftsearch/setup-microsoft-search |
| M-201 | Settings > Integrated apps — Deployed apps list (Get apps, Edit users, Remove app) | Có | `/settings/apps` (A-066) | L/microsoft-365/admin/manage/teams-apps-work-on-outlook-and-m365 |
| M-202 | Settings > Integrated apps — Available apps / Blocked apps lists | Có | Danh mục, bị chặn (A-066, B-29, B-30) | L/microsoft-365/admin/manage/teams-apps-work-on-outlook-and-m365 |
| M-203 | Settings > Integrated apps — Add-ins > Deploy Add-in (Marketplace, manifest file, manifest URL; Everyone/Specific users/Just me) | Một phần | Settings › Add-in: triển khai từ tệp manifest (xem trước quyền và máy chủ ngoài), mọi người hoặc người/nhóm cụ thể, cờ tin cậy — `Deploys_an_add_in_changes_who_gets_it_and_removes_it` (2026-12-26); triển khai và cập nhật từ địa chỉ manifest (2026-12-27: chỉ https công cộng, xem trước rồi mới gửi; `ManifestSourceTests`); không có Marketplace; BlueOffice chưa có API — chờ P-OFFICE-15 | L/microsoft-365/admin/manage/manage-deployment-of-add-ins |
| M-204 | Integrated apps > add-in pane — Overview (Remove) / Users (edit access) / Update | Một phần | Khung add-in: thông tin, bật/tắt, đổi người dùng, tải bản mới, gỡ (như trên) — chờ P-OFFICE-15 | L/microsoft-365/admin/manage/manage-addins-in-the-admin-center |
| M-205 | Settings > Integrated apps — Controls matrix (add-in, SPFx, web app, Teams app, agents) | Có | Thẻ "What you can control": điều khiển × loại ứng dụng (SAML, OIDC, nhà phát hành khác, sản phẩm Blue) trên `/settings/apps` (A-066); nền tảng Blue không có loại SPFx/Teams app; E2E `Adds_an_app_of_another_publisher_and_grants_it_permissions` | L/microsoft-365/admin/manage/test-and-deploy-microsoft-365-apps |
| M-206 | Settings > Partner relationships — Partner list (Relationship type, Roles) | Có | Settings › **Partner relationships**: đối tác, vai trò, trạng thái, ngày kết thúc; cả phía đối tác (khách hàng, lời mời, người làm việc ở khách). `Phase11PartnersTests`, E2E `Invites_a_customer_that_accepts_and_ends_the_partner`. Đạt với BlueID dev thật (1.89, 2026-12-27, `A_partner_is_accepted_works_at_the_customer_and_goes_home_at_BlueID`): mời, chấp nhận bớt vai trò, vào tổ chức khách, đọc, đăng nhập lại ở khách, trở về tổ chức nhà, kết thúc | L/microsoft-365/commerce/review-partner-admin-privileges |
| M-207 | Partner relationships — Partner detail > Remove roles | Có | Bảng chi tiết: gỡ từng vai trò, kết thúc quan hệ, người của đối tác và lần đăng nhập gần nhất. Phép thử như M-206. Đạt với BlueID dev thật (1.89, 2026-12-27, `A_partner_is_accepted_works_at_the_customer_and_goes_home_at_BlueID`): mời, chấp nhận bớt vai trò, vào tổ chức khách, đọc, đăng nhập lại ở khách, trở về tổ chức nhà, kết thúc | L/microsoft-365/commerce/manage-partners |
| M-208 | Partner relationships — Accept & Authorize (partner invite) | Có | Trang **Accept a partner** mở từ liên kết: bỏ bớt vai trò, chấp nhận (đăng nhập lại có MFA) hoặc từ chối. Phép thử như M-206. Đạt với BlueID dev thật (1.89, 2026-12-27, `A_partner_is_accepted_works_at_the_customer_and_goes_home_at_BlueID`): mời, chấp nhận bớt vai trò, vào tổ chức khách, đọc, đăng nhập lại ở khách, trở về tổ chức nhà, kết thúc | L/microsoft-365/commerce/manage-partners |
| M-209 | Settings > Microsoft 365 Backup — Backup policies (OneDrive, SharePoint, Exchange) | Ngoài phạm vi | Microsoft 365 Backup | L/microsoft-365/backup/backup-setup |
| M-210 | Settings > Microsoft 365 Backup — Restore (same/new URL, express restore points) | Ngoài phạm vi | Microsoft 365 Backup | L/microsoft-365/backup/backup-overview |
| M-211 | Settings > Microsoft 365 Backup — Email notifications (multi-admin) | Ngoài phạm vi | Microsoft 365 Backup | L/microsoft-365/backup/backup-setup |
| M-212 | Settings > Viva — Data management > People Skills | Ngoài phạm vi | Viva (A-098) | L/copilot/microsoft-365/microsoft-365-copilot-page |
| M-213 | Settings > Viva — Feature access policies | Ngoài phạm vi | Viva (A-098) | L/viva/manage-access-policies |
| M-214 | Settings > Microsoft Edge — Configuration policies | Ngoài phạm vi | Microsoft Edge (A-098) | L/copilot/microsoft-365/microsoft-365-copilot-page |

## 10. Settings › Org settings › Services

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-215 | Org settings > Services — Adoption Score | Có | Công tắc "Adoption score" ở Cài đặt › Hồ sơ tổ chức › Quyền riêng tư của báo cáo: tắt thì ẩn trang, API trả `adoption_score_off`, ghi `org.adoptionScore.update` (A-082, `Turning_the_adoption_score_off_hides_its_page_and_stops_reading_it`, E2E `Turns_the_adoption_score_off_and_on`); thông điệp của tổ chức: M-273 | L/microsoft-365/admin/misc/organizational-messages-microsoft-365 |
| M-216 | Org settings > Services — Calendar | Có | Cài đặt BlueMail `calendarExternalSharing`: tắt / chỉ rảnh-bận / đầy đủ (P-MAIL-23, 2026-12-26) | L/microsoft-365/admin/manage/share-calendars-with-external-users |
| M-217 | Org settings > Services — Loop | Ngoài phạm vi | Microsoft Loop | L/microsoft-365/loop/loop-components-configuration |
| M-218 | Org settings > Services — Microsoft 365 Groups | Có | Dòng "Groups" ở Cài đặt › Dịch vụ mở Nhóm › Chính sách (đặt tên, hết hạn, nhóm không chủ M-133) và phần chủ nhóm mời khách (M-132); tìm được ở ô tìm cài đặt (2026-12-23, E2E `Searches_all_settings_and_opens_the_one_found`) | L/microsoft-365/solutions/microsoft-365-guest-settings |
| M-219 | Org settings > Services — Microsoft 365 installation options | Cố ý khác | A-099 (D16): không cài ứng dụng máy | L/microsoft-365-apps/deploy/manage-software-download-settings-office-365 |
| M-220 | Org settings > Services — Microsoft Edge site lists | Ngoài phạm vi | Microsoft Edge | L/deployedge/edge-ie-mode-cloud-site-list-mgmt |
| M-221 | Org settings > Services — Microsoft Forms | Ngoài phạm vi | Microsoft Forms | L/microsoft-forms/administrator-settings-microsoft-forms |
| M-222 | Org settings > Services — News | Ngoài phạm vi | Tin tức Microsoft/Bing | L/microsoft-365/admin/manage/manage-industry-news |
| M-223 | Org settings > Services — Office Scripts | Có | BlueOffice `blueScript` qua Cài đặt › Dịch vụ (A-060, P-OFFICE-08) | L/microsoft-365/admin/manage/manage-office-scripts-settings |
| M-224 | Org settings > Services — People settings | Có | Đại từ, cách đọc tên (A-065); chọn và sắp thứ tự trường của thẻ hồ sơ, kể cả thuộc tính mở rộng (BlueID 1.52, B-44; 2026-12-23, E2E `Chooses_the_fields_of_the_profile_card`) | L/microsoft-365/admin/manage/people-settings-in-microsoft-365-admin-center |
| M-225 | Org settings > Services — Reports | Có | Che tên trong báo cáo (A-062, A-080); Power BI ngoài phạm vi | L/microsoft-365/admin/activity-reports/activity-reports |
| M-226 | Org settings > Services — Self-service trials and purchases | Cố ý khác | D17, A-042: không có mua tự phục vụ | L/microsoft-365/commerce/subscriptions/manage-self-service-purchases-admins |
| M-227 | Org settings > Services — Shared Bookings | Ngoài phạm vi | Microsoft Bookings | L/microsoft-365/bookings/turn-bookings-on-or-off |
| M-228 | Org settings > Services — User owned apps and services | Có | Tự nhận giấy phép (A-048); Office Store ngoài phạm vi | L/microsoft-365/admin/manage/manage-addins-in-the-admin-center |
| M-229 | Org settings > Services — Whiteboard | Ngoài phạm vi | Microsoft Whiteboard | L/microsoft-365/whiteboard/manage-whiteboard-access-organizations |
| M-230 | Org settings > Services — Windows 365 | Ngoài phạm vi | Windows 365 | L/microsoft-365/admin/manage/change-address-contact-and-more |

## 11. Settings › Org settings › Security & privacy

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-231 | Org settings > Security & privacy — Customer Lockbox | Có | Cài đặt › Bảo mật & quyền riêng tư › "Support access requests": bật thì phiên hỗ trợ (A-100) chờ quản trị viên toàn cục duyệt; duyệt/từ chối tại đó; người điều hành thấy trạng thái và mở phiên đã duyệt ở yêu cầu hỗ trợ (BlueID 1.47, B-39; 2026-12-23, `Phase11SupportAccessTests`, E2E `Approves_a_support_session_before_the_operator_opens_it`) | L/purview/customer-lockbox-requests |
| M-232 | Org settings > Security & privacy — Idle session timeout | Có | A-063; E2E `Sets_the_idle_timeout_and_is_warned_before_being_signed_out` | L/microsoft-365/admin/manage/idle-session-timeout-web-apps |
| M-233 | Org settings > Security & privacy — Password expiration policy | Có | Chính sách mật khẩu BlueID (A-061) | L/microsoft-365/admin/manage/set-password-expiration-policy |
| M-234 | Org settings > Security & privacy — Pronouns | Có | A-065 (B-24) | L/microsoft-365/admin/add-users/turn-pronouns-on-or-off |
| M-235 | Org settings > Security & privacy — Self-service password reset | Có | A-061 (B-20) | L/microsoft-365/admin/add-users/let-users-reset-passwords |
| M-236 | Org settings > Security & privacy — Sharing | Có | A-064; E2E `Limits_guest_invitations_to_partner_domains` | L/microsoft-365/solutions/microsoft-365-guest-settings |

## 12. Settings › Org settings › Organization profile

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-237 | Org settings > Organization profile — Custom themes (General, Logos, Copilot Chat, Colors tabs) | Có | Thương hiệu BlueID (A-062, A-068), logo cho nền tối, tối đa năm chủ đề theo nhóm có thứ tự ưu tiên, màu và logo riêng (BlueID 1.51, B-43; 2026-12-23, E2E `Adds_a_theme_for_a_group`); báo ngay khi chữ trắng trên màu đã chọn dưới 4,5:1 (2026-12-25); tab Copilot Chat không áp dụng | L/microsoft-365/admin/setup/customize-your-organization-theme |
| M-238 | Org settings > Organization profile — Custom tiles for Apps | Một phần | Ô lưu ở BlueAdmin, `GET /api/launcher/tiles` (A-068); BlueDrive (`c2df9cf`) và BlueOffice (`eb2b5ad9`, nhánh `feat/blueid`) báo đã làm xong (2026-12-24), BlueDrive đã thử đầu cuối trên dev, BlueOffice chưa — P-OFFICE-14 | L/microsoft-365/admin/manage/customize-the-app-launcher |
| M-239 | Org settings > Organization profile — Release preferences | Một phần | Settings › Organization profile › Release preferences: mọi người theo lịch thường, mọi người sớm, hoặc nhóm được chọn sớm (2026-12-27, BlueID 1.83, B-60; `Release_preferences_are_BlueIDs_and_take_groups_only_with_the_selected_track`); đạt với BlueID dev thật (cùng ngày); chưa sản phẩm nào đọc (P-MAIL-29, P-CHAT-26, P-DRIVE-26, P-OFFICE-20) | L/microsoft-365/admin/manage/release-options-in-office-365 |
| M-240 | Org settings > Organization profile — Send email notifications from your domain | Có | A-068; `Phase11NotificationSenderTests` | L/microsoft-365/admin/email/select-domain-to-use-for-email-from-microsoft-365-products |
| M-241 | Org settings > Organization profile — Organization information (address, contacts) | Có | A-062 (PATCH `/admin/v1/tenant`) | L/microsoft-365/admin/manage/change-address-contact-and-more |

## 13. Setup

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-242 | Setup — Sign-in and security > Get your custom domain set up | Có | A-050, A-051 | L/microsoft-365/admin/setup/add-domain |
| M-243 | Setup — Billing and licenses > Activate pay-as-you-go services | Ngoài phạm vi | Dịch vụ trả theo dùng của Microsoft | L/microsoft-365/backup/backup-setup |
| M-244 | Setup — Advanced deployment guides & assistance (Suggested guides, tags, export progress to Excel) | Có | Hướng dẫn có tìm, lọc tiến độ, yêu thích (A-051); **xuất tiến độ ra CSV** (mọi bước, tên và trạng thái theo ngôn ngữ đang dùng, có BOM để mở bằng bảng tính — 2026-12-21, E2E `Marks_a_setup_step_as_favorite_and_filters_the_guide`) | L/microsoft-365/admin/whats-new-in-preview |
| M-245 | Setup — Setup page overview | Có | Tên miền, người dùng, chuyển thư (A-051, A-053); **bước "Bật xác thực đa yếu tố"** xong khi chính sách MFA của tenant bắt buộc (`policies/mfa`, 2026-12-21, `Setup_guide_is_computed_from_sources`); 9 bước chia theo nhóm Bắt đầu, Bảo mật, Tổ chức, thêm tự đặt lại mật khẩu, quản trị viên thứ hai, nhận diện, liên hệ kỹ thuật (2026-12-27); không có DLP và bảo vệ ứng dụng di động vì chưa có sản phẩm tương ứng | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-246 | Setup — Verify nonprofit/education status; Become an admin | Ngoài phạm vi | Xác minh tổ chức phi lợi nhuận/giáo dục của Microsoft | L/microsoft-365/admin/setup/domains-faq |
| M-247 | Setup (small business) — Business Standard setup: domain, users, Outlook, import email | Có | A-051; chuyển thư A-053 | L/microsoft-365/admin/setup/o365-setup-wizard-and-setup-page |

## 14. Reports

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-248 | Reports > Usage — Usage dashboard; at-a-glance cards > View more | Có | `/reports` (A-080) | L/microsoft-365/admin/activity-reports/activity-reports |
| M-249 | Reports > Usage — Period selector: 7, 30, 90, 180 days | Có | 7/30/90/180 ngày (A-080) | L/microsoft-365/admin/activity-reports/active-users-ww |
| M-250 | Reports > Usage — Choose columns; legend filters; table export | Có | Xuất CSV (A-080); "Choose columns" cho bảng báo cáo của từng sản phẩm, nhớ theo báo cáo trong trình duyệt; chú giải biểu đồ có sẵn — E2E `Chooses_the_columns_of_a_product_report` | L/microsoft-365/admin/activity-reports/active-users-ww |
| M-251 | Reports > Usage — Microsoft 365 apps > Active users | Có | Thẻ tóm tắt từng sản phẩm với "View more" và biểu đồ người hoạt động mọi sản phẩm (A-080); **Active users by person** (2026-12-25): từng người, giấy phép, lần đăng nhập cuối và số ngày hoạt động ở mỗi sản phẩm (D7/D30, từ báo cáo `adoption`), chọn cột, sắp xếp, CSV, tôn trọng che tên; ngày hoạt động cuối hiện khi sản phẩm có cột `lastActivityDate` (P-MAIL-26, P-CHAT-19, P-DRIVE-17, P-OFFICE-18) — `Active_users_by_person_lists_days_active_in_each_product` | L/microsoft-365/admin/activity-reports/active-users-ww |
| M-252 | Reports > Usage — Microsoft browser usage | Ngoài phạm vi | Microsoft Edge | L/microsoft-365/admin/activity-reports/browser-usage-report |
| M-253 | Reports > Usage — Microsoft Copilot readiness | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/admin/activity-reports/microsoft-365-copilot-readiness |
| M-254 | Reports > Usage — Microsoft Copilot usage | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/admin/activity-reports/microsoft-365-copilot-usage |
| M-255 | Reports > Usage — Microsoft Copilot Agent usage | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/admin/activity-reports/microsoft-365-copilot-agents-new |
| M-256 | Reports > Usage — Copilot Chat usage / Connectors usage / Copilot credits / Search usage / Cowork usage | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/admin/activity-reports/activity-reports |
| M-257 | Reports > Usage — Email activity | Có | BlueMail `mailActivity` (P-MAIL-07) | L/microsoft-365/admin/activity-reports/email-activity-ww |
| M-258 | Reports > Usage — Email apps usage | Có | Báo cáo `emailApps` của BlueMail: số người theo ngày dùng web, IMAP, SMTP (P-MAIL-24, 2026-12-26); không có di động | L/microsoft-365/admin/activity-reports/email-apps-usage-ww |
| M-259 | Reports > Usage — Mailbox usage | Có | BlueMail `mailboxUsage` (P-MAIL-07) | L/microsoft-365/admin/activity-reports/mailbox-usage |
| M-260 | Reports > Usage — Microsoft 365 Groups activity | Có | Reports › Usage › **Groups activity**: thư, tin nhắn, tệp, dung lượng và lần hoạt động cuối của từng nhóm, xuất CSV, che tên theo thiết lập. E2E `Adds_a_collaboration_group_and_reads_its_apps_and_activity` (1366×768, 375×812). Đọc được số liệu từ bản dev thật của ba sản phẩm (2026-12-27); chưa lên bản thật | L/microsoft-365/admin/activity-reports/office-365-groups-ww |
| M-261 | Reports > Usage — Microsoft 365 Apps usage | Một phần | BlueOffice `activeUsers`, `documentActivity` (P-OFFICE-07); chưa tách web/máy/di động — chờ P-OFFICE-16 | L/microsoft-365/admin/activity-reports/microsoft365-apps-usage-ww |
| M-262 | Reports > Usage — Microsoft Office activations | Ngoài phạm vi | Kích hoạt Office trên máy | L/microsoft-365/admin/activity-reports/microsoft-office-activations-ww |
| M-263 | Reports > Usage — OneDrive activity / OneDrive usage | Có | BlueDrive `fileActivity`, `storagePerUser` (P-DRIVE-07) | L/microsoft-365/admin/activity-reports/onedrive-for-business-activity-ww |
| M-264 | Reports > Usage — SharePoint activity / site usage / storage | Có | BlueDrive `storagePerSite` (P-DRIVE-07) | L/microsoft-365/admin/activity-reports/sharepoint-activity-ww |
| M-265 | Reports > Usage — Microsoft Teams user activity / usage activity / device usage / team activity | Có | BlueChat `chatActivity`, `meetingActivity` (P-CHAT-07), `deviceUsage` (P-CHAT-16, BlueChat `9a8c8f6c`, 2026-12-24): hiện ở Reports theo danh mục báo cáo của sản phẩm. Chưa xem với BlueChat thật | L/microsoft-365/admin/activity-reports/microsoft-teams-user-activity-preview |
| M-266 | Reports > Usage — Viva Engage activity / device usage / groups activity | Ngoài phạm vi | Viva Engage | L/microsoft-365/admin/activity-reports/activity-reports |
| M-267 | Reports > Usage — Forms activity / Dynamics 365 Customer Voice activity | Ngoài phạm vi | Microsoft Forms | L/microsoft-365/admin/activity-reports/forms-activity-ww |
| M-268 | Reports > Usage — View usage for a specific user; licensing info | Có | Tab "Usage" trong khung người: dòng của người đó trong mọi báo cáo `PER_USER` của sản phẩm (kỳ D7–D180); ẩn khi tổ chức che tên trong báo cáo; giấy phép ở tab Licenses — `Usage_of_one_person_shows_their_row_of_each_product_unless_names_are_concealed` | L/microsoft-365/admin/activity-reports/activity-reports |
| M-269 | Reports > Usage — Show/conceal user, group and site names | Có | A-080, A-062 | L/microsoft-365/admin/activity-reports/activity-reports |
| M-270 | Reports > Adoption Score — Org score + categories: Communication, Meetings, Content collaboration, Teamwork, Mobility, AI adoption | Có | `/reports/adoption` (A-082); điểm cộng theo hạng mục (100 mỗi hạng mục) và **lịch sử điểm** 180 ngày, ghi mỗi ngày một lần khi có quản trị viên mở trang (2026-12-25, `The_score_of_a_day_is_kept_once_and_shown_as_history`, E2E `Shows_the_adoption_score_per_category`); so với tổ chức khác (peer benchmark) không có | L/microsoft-365/admin/adoption/adoption-score |
| M-271 | Reports > Adoption Score — Category detail pages, Group level aggregates, Microsoft 365 Apps health | Một phần | Hành động, chất lượng kết nối (A-082); lọc theo một nhóm BlueID (BlueAdmin đếm thành viên, `Scores_only_the_members_of_a_group_when_one_is_chosen`); **trang chi tiết từng hạng mục** (2026-12-27): diễn biến, theo ứng dụng, mức thường xuyên, theo phòng ban/văn phòng/quốc gia, nhóm dưới 10 người không hiện (`A_category_shows_products_frequency_and_groups_of_ten_or_more`); còn thiếu: sức khoẻ thiết bị không có | L/microsoft-365/admin/adoption/adoption-score |
| M-272 | Reports > Adoption Score — AI adoption score | Ngoài phạm vi | D16, A-096/A-097: Copilot/Agents để cho một sản phẩm AI sau này | L/microsoft-365/admin/adoption/ai-adoption-score |
| M-273 | Reports > Organizational messages — Create a message (pre-made/custom), drafts, approve/reject, copy, urgent/delayed delivery | Một phần | `/reports/messages`: thông điệp soạn sẵn hoặc tự viết (Anh, Việt), nháp, gửi duyệt, duyệt/trả lại, sao chép, hẹn giờ, khẩn, theo nhóm, dừng; API cho sản phẩm ở docs/05 mục 2.6 — `A_message_waits_for_approval_then_reaches_its_people_once_and_is_counted`, `A_message_for_a_group_reaches_only_its_members`, E2E `Writes_schedules_and_stops_an_organizational_message` (2026-12-24). BlueDrive và BlueChat hiện được, thử đầu cuối trên dev 2026-12-24 (chưa ở bản thật); BlueMail cũng vậy (P-MAIL-25, 2026-12-27); còn chờ P-OFFICE-17; mục tiêu, tìm và lọc, hiện lại sau 1/7/30 ngày cho người đã đóng mà chưa bấm, yêu cầu quá hạn chưa duyệt tự trả về người viết (2026-12-25, `A_message_can_come_back_after_it_is_closed_and_all_messages_are_counted_together`) | L/microsoft-365/admin/misc/organizational-messages-microsoft-365 |
| M-274 | Reports > Organizational messages — Review activity + export performance | Một phần | Số người đã thấy, bấm, đóng theo ngày và sản phẩm; xuất CSV (`orgMessage.export`). Số đếm đã khớp với BlueDrive, BlueChat (2026-12-24) và BlueMail (2026-12-27) trên dev; còn chờ BlueOffice; thẻ "Review activity" cộng mọi thông điệp theo ngày (7–180 ngày), tỉ lệ bấm ở bảng, thẻ và CSV (2026-12-25) | L/microsoft-365/admin/misc/organizational-messages-microsoft-365 |
| M-275 | Reports — Microsoft 365 usage analytics (Power BI template app) | Ngoài phạm vi | Power BI | L/microsoft-365/admin/usage-analytics/usage-analytics |

## 15. Health

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-276 | Health > Service health — Overview tab | Có | `/health` (A-070) | L/microsoft-365/enterprise/view-service-health |
| M-277 | Health > Service health — Issue history tab (7 or 30 days) | Có | Lịch sử 30 ngày (A-070); thẻ "Issue history", chọn 7 hoặc 30 ngày (2026-12-25, `Phase11MessageCenterTests`, E2E `Reads_posts_one_after_another_and_sees_issues_to_act_on`) | L/microsoft-365/enterprise/view-service-health |
| M-278 | Health > Service health — Report an issue | Có | A-072; E2E `Reports_a_service_issue_from_service_health` | L/microsoft-365/enterprise/view-service-health |
| M-279 | Health > Service health — Customize > Custom view / Email | Có | Nút "Customize": chọn dịch vụ hiện trên trang và nhận thư báo sự cố, lưu theo quản trị viên (`messages.digest_prefs.health_services`) — `Admins_choose_the_services_of_incident_emails_and_follow_one_incident`; chọn loại sự cố / khuyến cáo nhận thư (2026-12-26) | L/microsoft-365/enterprise/view-service-health |
| M-280 | Health > Service health — Issue detail page (feed, Manage notifications, translate) | Có | `/health/incidents/:id`, song ngữ; nút "Email me about updates" theo dõi từng sự cố (gửi thư mỗi lần cập nhật kể cả khi tắt thư sự cố; nhật ký `health.incident.watch`) | L/microsoft-365/enterprise/view-service-health |
| M-281 | Health > Service health — Status values (Investigating, Service degradation, Service interruption, Restoring service, …) | Có | `health.incidentStatus` (6 trạng thái); thêm Extended recovery, Investigation suspended, False positive; sự cố có mã "SH", nơi phát sinh (dịch vụ hay môi trường của tổ chức) và mục "Issues for your organization to act on" (2026-12-25, `Phase11MessageCenterTests`, E2E `Reads_posts_one_after_another_and_sees_issues_to_act_on`) | L/microsoft-365/enterprise/view-service-health |
| M-282 | Health > Message center — Message list (columns: title, Service, Platform, Last updated, Message ID, Act by, Relevance, Status for your org, Tag, Category, Timing of change) | Có | Lọc dịch vụ, nhãn, mức liên quan, thời điểm (A-071); cột Message ID ("MC" + 8 ký tự, tìm được theo mã), Tags, trạng thái với bạn; Platform không áp dụng (sản phẩm web) — `Posts_are_found_by_message_ID_and_operators_see_how_helpful_they_were`; cột "Status for your org" (Scheduled / Rolling out / Launched theo ngày người điều hành nhập), Relevance, Last updated; sắp xếp theo cột; nhãn New feature, Deferred feature (2026-12-25, `Phase11MessageCenterTests`, E2E `Reads_posts_one_after_another_and_sees_issues_to_act_on`); khung bài có số người hoạt động 30 ngày qua của dịch vụ liên quan (2026-12-25); lọc theo tuần này, tháng này, tháng sau, khoảng ngày và theo "Status for your org" (2026-12-26, `Posts_are_narrowed_by_when_the_change_happens_and_its_rollout`) | L/microsoft-365/admin/manage/message-center |
| M-283 | Health > Message center — Preferences (Custom View, Email digest, language) | Có | Thư tóm tắt theo dịch vụ, ngôn ngữ (A-071); thư riêng cho từng bài Major update hoặc Data privacy, mỗi bài một lần (2026-12-25, `Phase11MessageCenterTests`, E2E `Reads_posts_one_after_another_and_sees_issues_to_act_on`) | L/microsoft-365/admin/manage/message-center |
| M-284 | Health > Message center — Choose columns, filters (Tags e.g. Major update, Message state) | Có | Lọc (A-071); "Choose columns" cho danh sách bài, nhớ trong trình duyệt | L/microsoft-365/admin/manage/message-center |
| M-285 | Health > Message center — Favorites, Read/unread, Archive/restore, Share, Get a link, Give feedback | Có | Yêu thích, đã đọc, lưu trữ, chia sẻ qua thư, liên kết `/messages/:id` (A-071); "Was this helpful?" trên bài, người điều hành thấy tổng có/không (`messages.feedback`); bài trước / bài sau, chép liên kết, gửi một bản cho chính mình khi chia sẻ (2026-12-25, `Phase11MessageCenterTests`, E2E `Reads_posts_one_after_another_and_sees_issues_to_act_on`); "không liên quan tới tổ chức của tôi" và lời nhắn, người điều hành đọc không kèm tên (2026-12-26) | L/microsoft-365/admin/manage/message-center |
| M-286 | Health > Message center — Sync to Planner | Ngoài phạm vi | Microsoft Planner | L/microsoft-365/admin/manage/message-center |
| M-287 | Health > Windows release health — All versions tab / History tab (6 months) | Ngoài phạm vi | Windows release health (A-099) | L/windows/deployment/update/check-release-health |
| M-288 | Health > Windows release health — Preferences > Email | Ngoài phạm vi | Windows release health (A-099) | L/windows/deployment/update/check-release-health |
| M-289 | Health > Windows release health — Issue detail / View history | Ngoài phạm vi | Windows release health (A-099) | L/windows/deployment/update/check-release-health |
| M-290 | Health > Product feedback — NPS survey insights tab (date filter, sentiment per topic) | Một phần | Góp ý gộp mọi sản phẩm (A-103); bảng tổng hợp theo sản phẩm và khu vực (số góp ý, điểm trung bình, vấn đề/đề xuất/khen) trên các góp ý đã tải, ở thẻ Insights riêng; lọc theo thời gian, loại, sản phẩm; khung chi tiết; xuất CSV trọn kỳ (`feedback.export`; 2026-12-23); **điểm NPS** theo sản phẩm, tuần, chủ đề (2026-12-27, hợp đồng 10.5, `Survey_scores_are_added_up_and_too_few_answers_give_no_score`); BlueMail đã hỏi khảo sát, thử cùng BlueAdmin trên dev đạt (P-MAIL-28, 2026-12-27; bản thật từ 2026-12-28); còn chờ P-CHAT-25, P-DRIVE-25 (Hung quyết có hỏi mọi người dùng không) và P-OFFICE-19 | L/microsoft-365/admin/whats-new-in-preview |
| M-291 | Health > Network connectivity — Overview (network assessment, insights) | Có | `/health/network` › Tổng quan: tỉ lệ kết nối tốt 7/30 ngày, văn phòng xếp từ kém nhất, dải địa chỉ chưa thuộc văn phòng nào và nút thêm thành văn phòng (P-CHAT-17, BlueChat `9a8c8f6c`, 2026-12-24) — `Sessions_are_counted_per_office_and_the_rest_stays_visible`, E2E `Shows_connection_quality_per_office_and_makes_an_office_of_a_range`. Chưa xem với BlueChat thật | L/microsoft-365/enterprise/office-365-network-mac-perf-overview |
| M-292 | Health > Network connectivity — Locations tab (add, Import CSV, CQD TSV import, Manage multiple locations) | Có | `/health/network`: địa điểm văn phòng (tên, thành phố, quốc gia, subnet, địa chỉ ra Internet) lưu ở BlueAdmin, thêm/sửa/xoá và nhập CSV/TSV (`network.locations.update`) — `Office_locations_keep_valid_address_ranges_and_only_global_admins_change_them`; số đo chất lượng theo địa chỉ ra Internet: M-291 | L/microsoft-365/enterprise/office-365-network-mac-perf-overview |
| M-293 | Health > Network connectivity — Location detail page (details tab) | Có | Khung của văn phòng: chất lượng 30 ngày và từng ngày, cạnh thông tin văn phòng (2026-12-24) | L/microsoft-365/enterprise/office-365-network-mac-perf-overview |
| M-294 | Health > Network connectivity — Microsoft 365 network connectivity test tool | Có | `/health/network` › Đo kết nối: thời gian phản hồi, dao động, yêu cầu lỗi, tải xuống/lên từ trình duyệt tới BlueAdmin và văn phòng theo địa chỉ ra Internet (2026-12-22, E2E `Tests_the_connection_from_the_browser`); chưa đo tới từng sản phẩm | L/microsoft-365/enterprise/office-365-network-mac-perf-onboarding-tool |
| M-295 | Health > Software updates — Microsoft 365 Apps update status | Cố ý khác | A-099 (D16) | — |

## 16. Admin centers (Show all)

| # | Chức năng M365 (Area > Page — feature) | BlueAdmin | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| M-296 | Admin centers — Exchange | Có | `/admin-centers` (A-095): BlueMail | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-297 | Admin centers — Teams | Có | A-095: BlueChat | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-298 | Admin centers — SharePoint | Có | A-095: BlueDrive/BlueSite | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-299 | Admin centers — Viva Engage | Ngoài phạm vi | Viva Engage | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-300 | Admin centers — Microsoft Entra | Có | A-095: `BlueId:AdminUrl` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-301 | Admin centers — Security / Compliance (specialist workspaces) | Có | Trang **Bảo mật** (`/security`, 2026-12-21): phương thức đăng nhập của thành viên và ứng dụng được mở 30 ngày qua (B-50, BlueID 1.58, 2026-12-24); độ phủ MFA và bắt buộc hay chưa (báo cáo `mfaCoverage` của BlueID), đăng nhập thất bại 7 ngày (`failedSignIns`, theo cài đặt ẩn tên), thay đổi chính sách bảo mật 30 ngày (nhật ký `policy.*`), liên kết Cài đặt › Bảo mật; tuân thủ là nhật ký gộp (A-081). E2E `Security_page_gathers_mfa_failed_sign_ins_and_policy_changes` | L/microsoft-365/admin/admin-overview/admin-center-overview |
| M-302 | Admin centers — Microsoft 365 Apps admin center (inventory, servicing) | Ngoài phạm vi | Ứng dụng Microsoft 365 trên máy | L/microsoft-365-apps/admin-center/inventory |
| M-303 | Admin centers — Availability depends on plan and region | Có | A-095 (sản phẩm từ chối thì ẩn), A-001 (điều hướng theo vai trò) | L/microsoft-365/admin/admin-overview/admin-center-overview |

## Trạng thái phiên (2026-12-20)

Đã làm tiếp sau khi tạm dừng 2026-12-16.

- **Trước đó trên production** (`4a1a6bf`, admin.bluestar.com.vn): M-205, M-215, M-133/M-218, M-250, M-268, M-271, M-279, M-280,
  M-282, M-284, M-285, M-290, M-292; sao lưu `deploy/backups/truoc-4a1a6bf-20261216-074512.dump`. BlueMail đã nối (người dùng đồng ý):
  `deploy/products.env` trên VM (chỉ khối MAIL), kiểm tra sức khoẻ BlueMail trả 200.
- **Đã deploy** `185585e` (2026-12-20, người dùng đồng ý): M-005, M-011, M-012, M-013, M-018, Billing M-156, M-159, M-161; migration `AdminFeedback` đã chạy;
  sao lưu `deploy/backups/truoc-185585e-20261220-000330.dump`, image cũ gắn nhãn `truoc-185585e`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động lại.
- **Đã deploy** `03582d7` (2026-12-20, người dùng đồng ý): Billing M-162, M-166; không migration; sao lưu `deploy/backups/truoc-03582d7-20261220-005556.dump`, image cũ `truoc-03582d7`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động lại.
- **Đã deploy** `890112d` (2026-12-22, người dùng đồng ý): M-021, M-079, M-124, M-146; migration `PushSubscriptions` đã chạy (chỉ thêm bảng); sao lưu
  `deploy/backups/truoc-890112d-20261222-051834.dump`, image cũ `truoc-890112d` (quay lui: khôi phục CSDL hoặc `BA_ALLOWNEWERSCHEMA=true`). healthz OPERATIONAL,
  `/api/me` 401, 0 lần khởi động lại. Từ container `api` nối được cổng 443 của FCM, Mozilla, Apple, WNS (chưa thử gửi thông báo thật); BlueID production có
  `GET /admin/v1/me/admin-access` (1.42). Phép thử: vitest 109/109, Release 0 cảnh báo, integration 142/142, E2E 121/121, axe/bố cục 15/15.
- **Đã deploy** `f997efb` (2026-12-22, người dùng đồng ý): M-074, M-113, sửa lỗi thiếu nhóm riêng tư (D23); migration `PriorityAccounts` đã chạy (thêm một cột); sao lưu
  `deploy/backups/truoc-f997efb-20261222-064738.dump`, image cũ `truoc-f997efb`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động lại. Phép thử: vitest 109/109,
  Release 0 cảnh báo, integration 146/146, E2E 125/125, axe/bố cục 15/15 (một ca axe 375 px tối đỏ một lần, đạt 4 lần chạy lại và 10 lần liên tiếp sau đó; đỏ ở 1 phút 10 giây, trước bước xét vi phạm, nên là một trang không mở được. Chạy lại bắt được: `/roles` trả 500 `internal_error`. Nguyên nhân: Valkey có lúc không trả lời một lệnh trong 5 giây (`RedisTimeoutException`, bắt được trong nhật ký máy chủ của các lượt sau; tái hiện được bằng cách tạm dừng Valkey): trang HTML phải chờ kiểm phiên; đã sửa, D26, E2E `A_page_opens_while_the_session_store_does_not_answer`).
  **Chưa kiểm với BlueID thật**: nhóm qua `/admin/v1` mới thử với BlueID giả theo OpenAPI (BlueID dev đang tắt).
- **Đã deploy** `3b6b732` (2026-12-22, người dùng đồng ý): M-056 "còn hộp thư, không giấy phép"; không có migration; sao lưu
  `deploy/backups/truoc-3b6b732-20261222-085338.dump`, image cũ `truoc-3b6b732`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động lại, nhật ký không có exception.
  Chưa thử bộ lọc này với BlueMail thật khi đăng nhập.
- **Đã deploy** `a004951` (2026-12-22, người dùng đồng ý): M-133 thư nhắc hằng tuần (mặc định tắt), M-075 hiện và gỡ ảnh, D26 (Valkey khựng không làm hỏng trang); không có
  migration; sao lưu `deploy/backups/truoc-a004951-20261222-131224.dump`, image cũ `truoc-a004951`. healthz OPERATIONAL, `/api/me` 401, `/roles` 200, việc nền
  `ownerless-reminders` đã đăng ký, 0 lần khởi động lại, nhật ký không có cảnh báo. Chưa thử khi đăng nhập với BlueID thật.
- **Đã deploy** `8bffa04` (2026-12-23, người dùng đồng ý): giao diện theo Microsoft 365 admin center (`a0d0b23`…`8bffa04`), M-061, M-154, M-008, M-294; không có
  migration; sao lưu `deploy/backups/truoc-8bffa04-20261223-021742.dump`, image cũ `truoc-8bffa04`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động lại, log không có lỗi.
- **Đã deploy** `abd2c9e` (2026-12-28, người dùng đồng ý): mọi việc từ `8bffa04` (docs/12, các đợt làm cho giống); 12 migration chỉ thêm bảng, cột, index (29 tất cả);
  sao lưu `deploy/backups/blueadmin-20261227-221617.dump` (giờ máy chủ UTC, đã đọc lại hết), image cũ `truoc-abd2c9e`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động
  lại, log không có lỗi. Chưa đăng nhập thử ở bản thật. Quay lui phải khôi phục bản sao lưu: `rollback 20261227-221617` (docs/06 mục 6; đặt `BA_COMPOSE_FILES` có `docker-compose.vm.yml`).
- **Đã deploy** `b9d13c4` (2026-12-31, người dùng đồng ý): nối BlueID 1.90 (B-53, B-54, B-55, B-62), chạy được với BlueID 1.89 đang ở bản thật; không có migration;
  sao lưu `deploy/backups/blueadmin-20261231-035434.dump` (giờ máy chủ UTC, đã đọc lại hết), image cũ `truoc-b9d13c4`. healthz OPERATIONAL, `/api/me` 401, 0 lần khởi động
  lại, log không có lỗi. Chưa đăng nhập thử ở bản thật.
- **Việc tiếp theo:** M-301 (trang Bảo mật) qua đủ phép thử 2026-12-21 (vitest 102/102, Release 0 cảnh báo, integration 134/134, E2E 116/116, axe/bố cục 15/15). Đã triển khai 2026-12-21, mỗi lần sao lưu trước và giữ image cũ (tag `truoc-<sha>`), không migration, healthz OPERATIONAL, /api/me 401, 0 lần khởi động lại: a5f5d00 (M-123; `deploy/backups/truoc-a5f5d00-20261221-074252.dump`), b3f614a (M-244, M-245; `truoc-b3f614a-20261221-092043.dump`), b1f9773 (M-149 và sửa M-123 theo hợp đồng 8.6; `truoc-b1f9773-20261221-101700.dump`), a26a7fb (M-301; `truoc-a26a7fb-20261221-111800.dump`). Chờ BlueID: địa chỉ phụ của nhóm (B-36). M-063 coi như xong (khác biệt có chủ đích: không gửi mật khẩu qua email).
- M-265, M-291, M-292, M-293: BlueChat đã có số đo (2026-12-24), BlueAdmin đã nối.

## Việc tiếp theo của BlueAdmin

### Việc của BlueAdmin (theo mức dùng hằng ngày)

Thứ tự: Users → Teams & groups → Roles → Domains → Org settings → Reports → Health/Message center → phần còn lại. Dòng có cả phần của sản phẩm khác: BlueAdmin làm phần giao diện/gộp, phần còn lại ở danh sách dưới.

1. ~~**M-082**~~ (Users, Xong 2026-12-14) — User pane > Account tab — Groups > Manage groups > Assign memberships: Nút "Quản lý nhóm" trong khung người (thêm/gỡ thành viên qua API sẵn có).
2. ~~**M-083**~~ (Users, Xong 2026-12-14) — User pane > Account tab — Roles > Manage roles: Liên kết "Quản lý vai trò" mở hộp gán vai trò sẵn có cho đúng người.
3. ~~**M-071**~~ (Users, Xong 2026-12-14) — Users > Active users (multi-select) — Manage product licenses: Assign more / Replace / Remove: Thao tác hàng loạt "Thay" = gỡ SKU cũ + gán SKU mới trong một thao tác nền.
4. ~~**M-100**~~ (Users, Xong 2026-12-14) — Users > Deleted users — Restore user (single or multi): Chọn nhiều người đã xoá + tuỳ chọn đặt lại mật khẩu sau khôi phục (API sẵn có).
5. ~~**M-054**~~ (Users, Xong 2026-12-23) — Users > Active users — Filter set.
6. ~~**M-072**~~ (Users, Xong 2026-12-14) — Users > Active users (multi-select) — Change domains: Thao tác nền gọi đổi tên đăng nhập (A-013) cho từng người đã chọn.
7. ~~**M-063**~~ (Users, Một phần — phần còn lại cố ý khác) — Users > Add a user (done page) — Print credentials / email info / Save as template / Add another user: Trang Xong: nút In (trang in không lưu), Lưu thành mẫu (A-018), Thêm người khác.
8. ~~**M-055**~~ (Users, Xong 2026-12-14) — Users > Active users — Filter set > New filter (custom filter pane): Lưu bộ lọc theo tổ chức trong `prefs.org_prefs`; thêm lọc phòng ban/chức danh nếu `filter` của BlueID nhận.
9. ~~**M-057**~~ (Users, Xong 2026-12-14) — Users > Active users — Edit filter / ⋯ > Delete (custom view): Sửa/xoá chế độ xem tuỳ chỉnh (cùng việc lưu bộ lọc).
10. ~~**M-064**~~ (Users, Xong 2026-12-14) — Users > Add multiple users — Add users via rows on the page: Lưới nhập trực tiếp dùng chung bộ kiểm dòng của A-012.
11. ~~**M-066**~~ (Users, Xong 2026-12-14) — Users > Add multiple users — Licenses step + Review > Add users: Bước "Giấy phép cho mọi dòng" trước khi chạy nhập CSV.
12. ~~**M-056**~~ (Users, Xong 2026-12-23) — Users > Active users — Custom filter "Other conditions".
13. ~~**M-079**~~ (Users, Xong 2026-12-22) — User pane > Account tab — Manage username and email: Phần bí danh trong khung người khi BlueID có API.
14. ~~**M-101** (Users, Một phần) — Users > Deleted users — Username conflict handling~~ — chờ BlueID (B-33), 2026-12-21.
15. ~~**M-108**~~ (Teams & groups, Xong 2026-12-14) — Active teams & groups — Filter > Ownerless groups: Lọc "không có chủ" (đếm chủ từ BlueID; nếu BlueID không lọc được thì lọc phía BlueAdmin theo trang).
16. ~~**M-133**~~ (Teams & groups, Xong phần BlueAdmin 2026-12-16) — Settings > Org settings > Microsoft 365 Groups — Ownerless group policy (Configure policy wizard): Việc nền: tìm nhóm không chủ, thư mời thành viên làm chủ (người gửi A-068), cấu hình ở Nhóm › Chính sách.
17. ~~**M-109**~~ (Teams & groups, Xong 2026-12-14) — Add Microsoft 365 group (wizard) — Basics → Owners → Members → Settings → Review → Create group: Tách biểu mẫu tạo nhóm thành các bước Cơ bản → Chủ → Thành viên → Cài đặt → Xem lại.
18. ~~**M-123**~~ (Teams & groups, Xong 2026-12-20) — Shared mailbox pane — Basic information > Edit: Kiểm `PATCH` tài khoản tài nguyên của BlueID; thêm "Sửa tên" ở khung hộp thư dùng chung.
19. ~~**M-138**~~ (Roles, Cố ý khác 2026-12-24) — Roles > Role assignments — Role detail > Assigned tab > Add users / Add groups: Nối giao diện khi chủ dữ liệu có API (xem danh sách dưới).
20. ~~**M-139**~~ (Roles, Xong 2026-12-14) — Roles > Role assignments — Compare roles (up to 3): Hộp so sánh tối đa 3 vai trò từ danh mục quyền `roles.permission` sẵn có.
21. ~~**M-141**~~ (Roles, Xong 2026-12-14) — Roles > Role assignments — Search / Filter: Ô tìm trên trang Vai trò (lọc phía máy khách).
22. ~~**M-146**~~ (Roles, Xong 2026-12-22) — Roles > Administrative units — AU-scoped admin abilities.
23. ~~**M-205**~~ (Domains / Integrated apps, Xong 2026-12-16) — Settings > Integrated apps — Controls matrix (add-in, SPFx, web app, Teams app, agents): Bảng "điều khiển được gì" theo loại ứng dụng trong trang trợ giúp của Ứng dụng tích hợp.
24. ~~**M-215**~~ (Org settings, Xong phần BlueAdmin 2026-12-16) — Org settings > Services — Adoption Score: Công tắc "Điểm áp dụng" ở Cài đặt › Dịch vụ (lưu `org_prefs`, ẩn trang khi tắt).
25. ~~**M-218**~~ (Org settings, Xong phần BlueAdmin 2026-12-16) — Org settings > Services — Microsoft 365 Groups: Như chính sách nhóm không chủ.
26. ~~**M-231**~~ (Org settings, Xong 2026-12-23) — Org settings > Security & privacy — Customer Lockbox.
27. ~~**M-250**~~ (Reports, Xong 2026-12-16) — Reports > Usage — Choose columns; legend filters; table export: Chọn cột cho bảng báo cáo theo bộ mô tả cột (hợp đồng 10).
28. ~~**M-268**~~ (Reports, Xong 2026-12-16) — Reports > Usage — View usage for a specific user; licensing info: Tab "Sử dụng" trong khung người gộp báo cáo theo người của các sản phẩm.
29. ~~**M-271**~~ (Reports, Xong phần BlueAdmin 2026-12-16) — Reports > Adoption Score — Category detail pages, Group level aggregates, Microsoft 365 Apps health: Lọc Điểm áp dụng theo nhóm BlueID (đếm thành viên phía BlueAdmin).
30. ~~**M-273**~~ (Reports, Xong phần BlueAdmin 2026-12-24) — Reports > Organizational messages — Create a message (pre-made/custom), drafts, approve/reject, copy, urgent/delayed delivery: Soạn/duyệt thông điệp ở BlueAdmin; sản phẩm hiện (cần hợp đồng mới).
31. **M-274** (Reports, Một phần — phần BlueAdmin xong 2026-12-25, chờ BlueMail và BlueOffice) — Reports > Organizational messages — Review activity + export performance: Thống kê lượt xem/bấm khi sản phẩm báo về.
32. ~~**M-279**~~ (Health / Message center, Xong 2026-12-16) — Health > Service health — Customize > Custom view / Email: Chọn dịch vụ theo người trong `user_prefs`, áp cho trang và thư.
33. ~~**M-280**~~ (Health / Message center, Xong 2026-12-16) — Health > Service health — Issue detail page (feed, Manage notifications, translate): Nút "Báo tôi khi cập nhật" trên trang sự cố.
34. ~~**M-282**~~ (Health / Message center, Xong 2026-12-16) — Health > Message center — Message list (columns: title, Service, Platform, Last updated, Message ID, Act by, Relevance, Status for your org, Tag, Category, Timing of change): Thêm cột mã bài và nền tảng.
35. ~~**M-284**~~ (Health / Message center, Xong 2026-12-16) — Health > Message center — Choose columns, filters (Tags e.g. Major update, Message state): Chọn cột cho danh sách bài.
36. ~~**M-285**~~ (Health / Message center, Xong 2026-12-16) — Health > Message center — Favorites, Read/unread, Archive/restore, Share, Get a link, Give feedback: Nút "Hữu ích?" trên bài, kết quả cho người điều hành (A-101).
37. ~~**M-290**~~ (Health / Message center, Xong phần BlueAdmin 2026-12-16) — Health > Product feedback — NPS survey insights tab (date filter, sentiment per topic): Tổng hợp đánh giá theo sản phẩm/khu vực trên trang Góp ý.
38. ~~**M-291**~~ (Health / Message center, Xong 2026-12-24) — Health > Network connectivity — Overview (network assessment, insights): Nối giao diện khi chủ dữ liệu có API (xem danh sách dưới).
39. ~~**M-292**~~ (Health / Message center, Xong phần BlueAdmin 2026-12-16) — Health > Network connectivity — Locations tab (add, Import CSV, CQD TSV import, Manage multiple locations): Trang địa điểm (tên, subnet) lưu ở BlueAdmin; số đo theo subnet cần BlueChat.
40. ~~**M-005**~~ (Shell / Home, Xong 2026-12-16) — Home (simplified) — Teams tab: Thêm nút "tạo không gian" dẫn sang trang quản trị BlueChat (liên kết `links`) trong tab Nhóm.
41. ~~**M-011**~~ (Shell / Home, Xong 2026-12-16) — Home (dashboard) — Data location card: Thêm thẻ "Vùng dữ liệu" trên trang chủ đọc từ `GET /admin/v1/tenant`.
42. ~~**M-012**~~ (Shell / Home, Xong 2026-12-16) — Home — Experience insights (preview) dashboard: Trang "Trải nghiệm" gộp người hoạt động (A-080) và điểm góp ý (A-103) theo sản phẩm.
43. ~~**M-013**~~ (Shell / Home, Xong 2026-12-16) — Top bar — Search box: Thêm kết quả tên miền (danh sách BlueID) và bài trợ giúp vào `AdminSearch`.
44. ~~**M-018**~~ (Shell / Home, Xong 2026-12-16) — Footer — Give feedback: Nút "Góp ý" ở chân trang, lưu như góp ý hệ thống `ADMIN` và hiện ở A-103 cho người điều hành.
45. **M-020** (Shell / Home, Một phần) — Global — 40 UI languages: Thêm ngôn ngữ khi có nhu cầu thị trường (khung i18n đã sẵn).
46. ~~**M-021** (Shell / Home, Một phần) — Global — Microsoft 365 Admin mobile app: Web Push cho chuông thông báo (A-005) qua service worker sẵn có.~~ Xong 2026-12-22.
47. ~~**M-156**~~ (Billing, Xong 2026-12-16) — Subscription details — Buy licenses / Remove licenses: Thêm loại yêu cầu "Giảm ghế" vào biểu mẫu mua.
48. ~~**M-159**~~ (Billing, Xong 2026-12-16) — Subscription details — Change to a different subscription / View upgrades recommended for your org: Thêm loại yêu cầu "Đổi gói" (chọn SKU đích).
49. ~~**M-161**~~ (Billing, Xong 2026-12-16) — Subscription details — Cancel subscription: Thêm loại yêu cầu "Huỷ gói" (xác nhận hai lần).
50. ~~**M-162**~~ (Billing, Xong 2026-12-20) — Subscription details — Reactivate (Subscription status): Nút "Kích hoạt lại" trên gói đã treo mở sẵn yêu cầu gia hạn.
51. ~~**M-166**~~ (Billing, Xong 2026-12-20) — Billing > Licenses — Product list → Assign licenses (≤20 users/groups at once): Nút "Gán" trên từng SKU ở `/billing/licenses` (chọn ≤20 người/nhóm).
52. ~~**M-169**~~ (Billing, Xong 2026-12-23) — Billing > Licenses — Errors & Issues tab (retry, View errors and issues).
53. ~~**M-170**~~ (Billing, Xong 2026-12-14) — Billing > Licenses — Requests tab (approve/deny; Connect your request process): còn thiếu quy trình xin riêng của tổ chức; cần cổng tài khoản BlueID hiện nó.
54. **M-181** (Billing, Một phần) — Billing notifications — Get invoices in email attachments; Add account payable contact: Thư hoá đơn mới kèm PDF khi chọn xong nhà cung cấp thanh toán.
55. ~~**M-244** (Setup, Một phần) — Setup — Advanced deployment guides & assistance (Suggested guides, tags, export progress to Excel): Xuất CSV tiến độ các bước hướng dẫn.~~ Xong 2026-12-21.
56. ~~**M-245** (Setup, Một phần) — Setup — Setup page overview: Thêm bước "bật MFA" (A-061) vào hướng dẫn thiết lập.~~ Xong 2026-12-21.
57. ~~**M-149** (Resources, Một phần) — Rooms & equipment > Add resource — Fields: Room or Equipment, Name, Email, Capacity, Location, Phone number: Kiểm trường của `resource-accounts`; thêm điện thoại nếu BlueID nhận.~~ Xong 2026-12-21.
58. ~~**M-301** (Admin centers, Một phần) — Admin centers — Security / Compliance (specialist workspaces): Trang "Bảo mật" gộp đăng nhập thất bại, độ phủ MFA (A-080) và nhật ký (A-081).~~ Xong 2026-12-21.

### Cần sản phẩm khác

Mã `B-`/`P-` là yêu cầu đã có trong `docs/yeu-cau/`; "cần yêu cầu mới" là chưa có dòng nào — thêm vào tệp yêu cầu của sản phẩm đó (BlueID: từ B-34).

- **BlueMail**
  - M-273 — Reports > Organizational messages — Create a message (pre-made/custom), drafts, approve/reject, copy, urgent/delayed delivery (chờ P-MAIL-25)
- **BlueOffice**
  - M-203 — Settings > Integrated apps — Add-ins > Deploy Add-in (Marketplace, manifest file, manifest URL; Everyone/Specific users/Just me) (chờ P-OFFICE-15)
  - M-204 — Integrated apps > add-in pane — Overview (Remove) / Users (edit access) / Update (chờ P-OFFICE-15)
  - M-238 — Org settings > Organization profile — Custom tiles for Apps (P-OFFICE-14)
  - M-261 — Reports > Usage — Microsoft 365 Apps usage (chờ P-OFFICE-16)
  - M-273 — Reports > Organizational messages — Create a message (pre-made/custom), drafts, approve/reject, copy, urgent/delayed delivery (chờ P-OFFICE-17)
- **nhà cung cấp thanh toán (D17)**
  - M-181 — Billing notifications — Get invoices in email attachments; Add account payable contact (chờ chọn nhà cung cấp (D17))
