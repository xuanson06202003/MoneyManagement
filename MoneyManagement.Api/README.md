# MoneyManagement API

API lưu một sổ thu chi cho mỗi tài khoản trong MySQL. Sau khi đăng nhập, app tự gửi thay đổi và kiểm tra cập nhật khi quay lại app, kết nối lại hoặc định kỳ trong lúc app đang mở. Đăng nhập cùng tài khoản trên Android hay iOS ở một thiết bị mới sẽ tải sổ từ cùng máy chủ. Sổ sử dụng lúc chưa đăng nhập chỉ được đưa lên tài khoản khi người dùng chọn chép sổ. Các giao dịch khác nhau được gộp khi đồng bộ. Nếu hai thiết bị sửa cùng giao dịch theo hai cách khác nhau, hoặc bản cũ thiếu dữ liệu để đối chiếu, chủ tài khoản được yêu cầu xem xung đột.

## Chạy trên giả lập

1. Chọn schema `moneymanagement_db` trong Workbench và chạy [schema.sql](Database/schema.sql) bằng tài khoản quản trị. Với schema có bảng `ledgers` cũ, script thêm khóa ngoại. Nếu có sổ chưa gắn với tài khoản, MySQL báo lỗi và giữ lại các dòng hiện có.
2. Cấp `SELECT`, `INSERT`, `DELETE` trên `accounts` và `account_sessions`, `SELECT`, `INSERT`, `UPDATE` trên `ledgers`, và `SELECT`, `INSERT`, `UPDATE`, `DELETE` trên `spending_profiles` cho tài khoản MySQL của API. Với môi trường đã có database, chạy lại script schema để thêm bảng hồ sơ. Đặt chuỗi kết nối trong .NET User Secrets với tên `ConnectionStrings:MySql`. User Secrets chỉ được đọc trong môi trường `Development`.
3. Chạy API từ thư mục gốc.

```sh
dotnet run --project MoneyManagement.Api/MoneyManagement.Api.csproj
curl -f http://localhost:5183/health
```

Bản Debug dùng `http://10.0.2.2:5183/` trên Android Emulator và `http://localhost:5183/` trên iOS Simulator. App chỉ cho phép HTTP ở các địa chỉ thử nghiệm local trong bản Debug.

Tài khoản dùng tên đăng nhập và mật khẩu. Tên đăng nhập có thể dùng lại trên thiết bị khác. Hãy lưu mật khẩu vì bản này chưa có luồng khôi phục tài khoản.

## Sổ gia đình

Chủ tài khoản mở **Cài đặt → Đồng bộ sổ → Thiết bị dùng chung** để tạo mã mời. Mã dùng một lần trong 15 phút. Tạo mã mới thay thế mã đang chờ. Thiết bị phụ chọn **Tham gia sổ gia đình** và nhập mã, rồi có thể xem sổ và thêm giao dịch thu hoặc chi. Phiên thiết bị phụ có hạn 90 ngày hoặc hết hiệu lực khi chủ tài khoản thu hồi. Giao dịch đã lưu vẫn ở sổ sau khi thu hồi. App trên máy phụ rời sổ và xóa bộ nhớ đệm của phiên khi nhận được trạng thái thu hồi từ máy chủ. Máy ngoại tuyến nhận trạng thái này khi kết nối lại.

Chủ tài khoản giữ mật khẩu riêng và cấp mã mời cho người cùng ghi sổ. Nếu từng chia sẻ mật khẩu, dùng **Đổi mật khẩu chính** từ thiết bị của chủ tài khoản. Đổi mật khẩu thu hồi các phiên chủ tài khoản khác và mã mời đang chờ. Thiết bị được mời quản lý riêng qua danh sách thiết bị.

Chạy lại [schema.sql](Database/schema.sql) trước khi cập nhật API để thêm `household_invites` và `household_devices`. Cấp `SELECT, INSERT, UPDATE, DELETE` trên `household_invites`, `SELECT, INSERT, DELETE` trên `household_devices`, và `UPDATE (password_hash)` trên `accounts` cho tài khoản MySQL của API.

## Dataset mẫu trên MySQL local

Dataset mô phỏng gồm 48 tài khoản (`mm_demo_001` đến `mm_demo_048`) với hồ sơ tỉnh/thành, nhóm tuổi, sổ thu chi, hóa đơn định kỳ, ngân sách và mục tiêu tiết kiệm. Sổ dùng VND, USD, JPY, KRW, TWD hoặc CNY. Dữ liệu gồm các tháng 7–11/2026 và một phần tháng 12, với mốc chốt dữ liệu 17/12/2026.

Để khởi tạo trên một máy khác, chạy lại [schema.sql](Database/schema.sql) và cấp thêm `SELECT`, `INSERT` trên `demo_accounts` cho tài khoản MySQL dùng để nạp mẫu. Đặt `DemoDataset:Password` trong .NET User Secrets hoặc đặt biến môi trường `DemoDataset__Password` bằng mật khẩu thử nghiệm dài 15–128 ký tự. Các tài khoản mẫu dùng chung mật khẩu này.

```sh
dotnet run --project MoneyManagement.Api/MoneyManagement.Api.csproj -- --seed-demo
```

Lệnh chỉ chạy trong môi trường `Development` với `moneymanagement_db` trên loopback. Chạy lại lệnh sẽ bổ sung tài khoản mẫu còn thiếu và giữ dữ liệu của các tài khoản đã có. Trong app thử nghiệm, mở **Cài đặt → Đồng bộ sổ → Đăng nhập** để xem một tài khoản mẫu. Lệnh nạp mẫu chạy riêng với tiến trình API.

## Triển khai bản phát hành

1. Chạy `dotnet publish MoneyManagement.Api/MoneyManagement.Api.csproj -c Release` và đưa bản publish lên máy chủ có HTTPS. Ví dụ với HTTPS trực tiếp ở Kestrel, đặt `ASPNETCORE_URLS=https://0.0.0.0:443` và cấu hình chứng chỉ TLS của tên miền qua `ASPNETCORE_Kestrel__Certificates__Default__Path` cùng mật khẩu chứng chỉ trong cấu hình bí mật của máy chủ. API từ chối HTTP ngoài môi trường `Development`.
2. Khởi tạo schema một lần trên MySQL của máy chủ. Đặt `ConnectionStrings__MySql` trong kho bí mật của máy chủ, giới hạn cổng MySQL cho API và dùng TLS có xác minh máy chủ nếu nối MySQL qua mạng. Giữ riêng database phát hành và database thử nghiệm.
3. Build MAUI với `MONEYMANAGEMENT_API_URL` là địa chỉ HTTPS gốc, ví dụ `https://api.example.com/`. Chỉ địa chỉ này được đưa vào app. Đồng bộ xuất hiện trong bản Release khi địa chỉ hợp lệ. Chọn mã ứng dụng riêng và cấu hình ký bản phát hành trước khi gửi lên kho ứng dụng.

```sh
MONEYMANAGEMENT_API_URL=https://api.example.com/ dotnet publish MoneyManagement.csproj -c Release -f net10.0-android
MONEYMANAGEMENT_API_URL=https://api.example.com/ dotnet publish MoneyManagement.csproj -c Release -f net10.0-ios -r ios-arm64 -p:ArchiveOnBuild=true
```

Trang `/account/delete` trên tên miền API là đường dẫn xóa tài khoản ngoài app. Xóa thành công sẽ xóa sổ lưu trên MySQL và thu hồi mọi phiên của tài khoản. Bản sổ ngoại tuyến và bản sao trên các thiết bị khác được quản lý trên từng thiết bị. Khi gửi lên cửa hàng, cung cấp URL xóa tài khoản và chính sách riêng tư với thông tin liên hệ và chính sách lưu giữ thực tế của dịch vụ.

## Báo cáo chi tiêu theo quý

Trong **Tổng quan → Báo cáo quý và năm**, người dùng có thể xem tổng thu, tổng chi, chênh lệch và nhóm chi lớn nhất, cũng như đặt mục tiêu thu và giới hạn chi riêng cho từng kỳ. Mục tiêu được lưu cùng sổ và theo loại tiền của sổ.

So sánh cộng đồng thống kê tài khoản đồng ý đóng góp có giao dịch đã đồng bộ trong cùng kỳ và cùng loại tiền. Nhóm tổng hợp và từng danh mục cần ít nhất 10 tài khoản. Tài khoản mẫu được loại khỏi số liệu. Trung bình và trung vị tính trên tổng thu hoặc tổng chi từng tài khoản, kể cả giá trị 0 nếu tài khoản chỉ ghi một loại giao dịch trong kỳ. Các nhóm phổ biến xếp theo số tài khoản có ghi nhận giao dịch trong nhóm. Thay đổi quyền đóng góp được áp dụng sau khi đồng bộ. Cấp `SELECT` trên bảng `demo_accounts` cho tài khoản MySQL chạy API.

Sau khi đăng ký, người dùng có thể chọn nhóm tuổi và tỉnh/thành đang sinh sống hoặc bỏ qua. Họ có thể sửa hay xóa lựa chọn trong **Cài đặt → Đồng bộ sổ → Thông tin tùy chọn**. Hồ sơ được xóa cùng tài khoản. [Danh mục tỉnh, thành của Chính phủ](https://cms.baochinhphu.vn/bang-danh-muc-va-ma-so-cua-34-tinh-thanh-moi-3321-don-vi-hanh-chinh-cap-xa-moi-102250704153652947.htm)

Mở [quarterly-spending.sql](Database/quarterly-spending.sql) trong Workbench và đặt `@quarter_start` thành ngày đầu quý cần xem. Đặt `@dataset = 'demo'` để xem dữ liệu mẫu. Mặc định `@dataset = 'real'` để thống kê tài khoản thực. Báo cáo tính các khoản chi đã đồng bộ theo từng tháng, tỉnh/thành và loại tiền, gồm số tài khoản có khoản chi, tổng chi và chi trung bình trên các tài khoản đó. Bật `@split_by_age` nếu cần xem theo nhóm tuổi. Theo mặc định, báo cáo chỉ hiện nhóm có ít nhất 5 tài khoản. Các mức tổng hợp không chứa tên đăng nhập hay giao dịch riêng lẻ.

Báo cáo dùng tỉnh/thành và nhóm tuổi đã khai tại thời điểm chạy. Nếu người dùng sửa hồ sơ hoặc đồng bộ thêm giao dịch cũ, kết quả của quý trước có thể thay đổi khi chạy lại.

## Giao thức đồng bộ

- `POST /api/accounts/register` và `POST /api/accounts/login` nhận `username` và `password`. Phiên trả về gồm `user_id`, `username`, `token` và `expires_at`.
- Gửi `Authorization: Bearer <token>` cho `GET /api/ledger`, `PUT /api/ledger`, `POST /api/accounts/logout` và `POST /api/accounts/delete`. Xóa tài khoản yêu cầu nhập lại mật khẩu.
- `GET /api/profile` và `PUT /api/profile` cần cùng mã phiên. Hồ sơ chỉ gồm `age_band` và `province`. Gửi `null` để bỏ một câu trả lời hoặc gửi cả hai giá trị `null` để xóa hồ sơ.
- `GET /api/ledger` trả `404` khi tài khoản chưa có sổ. `PUT /api/ledger` nhận `revision`, `expected_revision` và `ledger`. Dùng `expected_revision` bằng `null` ở lần ghi đầu và dùng phiên bản đọc gần nhất ở các lần sau. `409` báo phiên bản đã thay đổi.
