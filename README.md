# Hatch & Wipeout AutoCAD Tool

Tiện ích AutoCAD tạo Solid Hatch và Wipeout theo đường biên hình học của
Block Reference được chọn.

## Yêu cầu

- AutoCAD 2021–2024 64-bit (`R24.0`–`R24.3`).
- Windows và .NET Framework 4.8.

## Lệnh

- `TH` — thu thập các Curve hiển thị trong block và nested block, tìm đường
  biên ngoài rồi tạo Solid Hatch trên layer `TH_Hatch`.
- `TW` — dùng cùng Boundary Engine để tạo Wipeout trên layer `TH_Wipeout`.
- `O2W` — tạo Wipeout trực tiếp từ Circle, Ellipse hoặc LWPOLYLINE kín trong
  current space; giữ layer nguồn và có tùy chọn xóa nguồn.
- `XH` — chỉ xóa Hatch/Wipeout do plugin tạo trong block. Kết quả từ phiên bản
  cũ được nhận diện bằng các layer `TH_Hatch` và `TH_Wipeout`.

Mỗi block definition chỉ được xử lý một lần trong một lần chạy. Kết quả đã có
trên layer tương ứng sẽ được giữ nguyên để tránh tạo trùng.

Dynamic block và Xref được bỏ qua có thông báo vì không thể chỉnh sửa definition
của chúng một cách an toàn mà vẫn bảo toàn từng trạng thái stretch/visibility.

## Ribbon

Plugin tự động thêm tab **TH Tools** với các nút **Block Hatch**,
**Block Wipeout**, **Object to Wipeout** và **Xóa Hatch/Wipeout**.

## Chuyển DWG sang máy không cài plugin

Các kết quả được lưu trực tiếp trong DWG dưới dạng `HATCH` (pattern `SOLID`)
và `WIPEOUT` chuẩn của AutoCAD. Hatch không phụ thuộc đường biên tạm đã xóa;
Wipeout không tham chiếu tới file ảnh ngoài. Plugin không tạo custom entity,
proxy hoặc ghi đường dẫn DLL vào bản vẽ.

Máy nhận không cần cài HatchWipeout để mở, hiển thị, chỉnh sửa, lưu và in các
đối tượng này bằng AutoCAD hỗ trợ định dạng DWG tương ứng. Chỉ các lệnh tạo/xóa
`TH`, `TW`, `O2W`, `XH` và tab **TH Tools** cần plugin.

Nhãn `HATCHWIPEOUT` trong XData chỉ giúp nhận diện kết quả để tránh trùng và
xóa đúng đối tượng; AutoCAD giữ nhãn này ngay cả khi plugin không có mặt.
Không cần xóa nhãn trước khi gửi DWG. Xref, font hoặc ảnh ngoài vốn có của
bản vẽ vẫn cần được gửi kèm như khi chia sẻ bản vẽ thông thường.

## Build và đóng gói

```powershell
dotnet build HatchWipeout\HatchWipeout.csproj -c Release -p:Platform=x64
```

Sau khi build Release, biên dịch `setup.iss` bằng Inno Setup để tạo installer.
Installer lấy DLL từ `HatchWipeout\bin\x64\Release` theo lệnh build trên.
Build mặc định tự cập nhật DLL và `PackageContents.xml` vào
`%AppData%\Autodesk\ApplicationPlugins\HatchWipeout.bundle`, giống TPL.
AutoCAD tự nạp plugin khi khởi động, phát hiện bundle mới hoặc gọi các lệnh
`TH`, `TW`, `O2W`, `XH`; không cần thêm DLL vào Startup Suite.

Nếu chỉ muốn build để kiểm tra, truyền `-p:DeployBundle=false`.
Để xuất bundle sang thư mục khác, truyền `-p:BundleRoot=C:\duong-dan\HatchWipeout.bundle`.
Sau khi cập nhật DLL đã được AutoCAD nạp, khởi động lại AutoCAD để dùng bản mới.
Nếu AutoCAD không tự nạp cả các bundle khác, kiểm tra `APPAUTOLOAD` (mặc định `14`).

Kiểm tra hồi quy và benchmark phần fragmentation ngoài AutoCAD:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass `
  -File .\tools\Test-BoundaryEngine.ps1 -Configuration Release -Platform x64
```

Kiểm tra đường bao chạm đỉnh/nối bằng bridge, tọa độ xa gốc và polyline normal
`-Z` (bao gồm bulge):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Test-Geometry.ps1
```

Bộ kiểm tra này biên dịch trực tiếp các thuật toán production với kiểu hình học
giả lập cho test, chạy ngoài AutoCAD trên .NET Framework 4.8. Tạo entity,
transaction và hiển thị Hatch/Wipeout vẫn cần kiểm tra trong AutoCAD.

Kiểm tra DWG thật khi máy nhận không nạp plugin (cần AutoCAD Core Console):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Test-DwgPortability.ps1
```

Mặc định kiểm tra bằng AutoCAD 2023; dùng `-CoreConsole` để chọn đường dẫn
`accoreconsole.exe` của phiên bản khác tương thích với DLL. Bộ kiểm tra tạo
DWG mẫu bằng ba lệnh `TH`, `TW`, `O2W`, chỉ chép DWG sang thư mục nhận, rồi
mở/sửa/lưu và mở lại trong hai phiên AutoCAD tách biệt không `NETLOAD` DLL.
Các kiểm tra xác nhận đúng loại entity, pattern SOLID, XData, đường bao
Wipeout, không có proxy và không có đường dẫn ảnh ngoài. Đây là kiểm tra dữ
liệu DWG và thao tác native; không thay thế kiểm tra hình ảnh/PDF khi in.
Toàn bộ bản vẽ và profile kiểm thử nằm trong thư mục tạm, không dùng bản vẽ
đang mở của người dùng. Đường dẫn DWG mẫu và log được in sau khi kiểm tra.
