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
- `XH` — xóa toàn bộ Hatch/Wipeout trong block, bao gồm cả kết quả của plugin
  và Hatch/Wipeout có sẵn của người dùng.

Mỗi block definition chỉ được xử lý một lần trong một lần chạy. Kết quả đã có
trên layer tương ứng sẽ được giữ nguyên để tránh tạo trùng.

Dynamic block và Xref được bỏ qua có thông báo vì không thể chỉnh sửa definition
của chúng một cách an toàn mà vẫn bảo toàn từng trạng thái stretch/visibility.

## Ribbon

Plugin tự động thêm tab **TH Tools** với ba nút **Block Hatch**,
**Block Wipeout** và **Xóa Hatch/Wipeout**.

## Build và đóng gói

```powershell
dotnet build HatchWipeout\HatchWipeout.csproj -c Release
```

Sau khi build Release, biên dịch `setup.iss` bằng Inno Setup để tạo installer.
Build thông thường cũng triển khai bundle vào thư mục
`%AppData%\Autodesk\ApplicationPlugins\HatchWipeout.bundle`.

Kiểm tra hồi quy và benchmark phần fragmentation ngoài AutoCAD:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass `
  -File .\tools\Test-BoundaryEngine.ps1 -Configuration Release
```
