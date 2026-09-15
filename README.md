# Hatch & Wipeout AutoCAD Tool

Tiện ích AutoCAD tạo Solid Hatch và Wipeout theo đường biên hình học của
Block Reference được chọn.

## Yêu cầu

- AutoCAD 2024 64-bit (`R24.3`).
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

## Build và đóng gói

```powershell
dotnet build HatchWipeout\HatchWipeout.csproj -c Release -p:Platform=x64
```

Sau khi build Release, biên dịch `setup.iss` bằng Inno Setup để tạo installer.
Build thông thường không tự triển khai. Khi cần deploy bundle vào
`%AppData%\Autodesk\ApplicationPlugins`, truyền `-p:DeployBundle=true`.

Kiểm tra hồi quy và benchmark phần fragmentation ngoài AutoCAD:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass `
  -File .\tools\Test-BoundaryEngine.ps1 -Configuration Release -Platform x64
```
