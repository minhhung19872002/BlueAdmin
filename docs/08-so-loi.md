# 08 — Sổ lỗi (Bug log)

Mỗi lỗi: ngày, phase, triệu chứng, cách tái hiện, nguyên nhân, cách sửa, phép thử đỏ trước/xanh sau. Bắt đầu từ đợt rà theo đặc tả
2026-12-13 (các lỗi trước đó nằm trong lịch sử commit và bảng đối chiếu).

| Mã | Ngày | Phase | Triệu chứng | Tái hiện | Nguyên nhân | Sửa | Phép thử |
|---|---|---|---|---|---|---|---|
| BUG-001 | 2026-12-13 | 11 | Cấu hình `Downstream:DefaultCacheSeconds` (mặc định 30) không có tác dụng — công tắc chết (đặc tả, bài học 6) | Đặt `BA_DOWNSTREAM__DEFAULTCACHESECONDS=0`: đệm không đổi | Mỗi lời gọi tự khai `CacheFor` (BlueID 20 s/1–5 phút, `summary` 60 s, `health` 30 s, `reports`/`links` 10 phút); lời gọi không khai thì cố ý không đệm, nên không có "mặc định" nào để đọc | Gỡ thuộc tính (không gắn vào đâu: gắn sẽ đổi hành vi đệm của mọi lời gọi chưa khai); không tài liệu nào nhắc biến này | `ConfigurationTests.Every_configuration_property_has_a_reader` (đỏ: `DownstreamSettings.DefaultCacheSeconds` → xanh) |
