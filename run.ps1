# Executive Desk – chạy toàn bộ môi trường local bằng một lệnh:  .\run.ps1
# Tùy chọn:  .\run.ps1 -Mobile   (mở thêm Expo cho app mobile)
param([switch]$Mobile)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

# 1. MongoDB / Redis: dùng service có sẵn, nếu không có thì bật bằng Docker.
$redis = ""
$mongoService = Get-Service MongoDB -ErrorAction SilentlyContinue
if ($mongoService -and $mongoService.Status -ne "Running") { Start-Service MongoDB }
if (Get-Command docker -ErrorAction SilentlyContinue) {
    $services = @("redis")
    if (-not $mongoService) { $services += "mongodb" }
    docker compose -f "$root\docker-compose.yml" up -d @services
    if ($LASTEXITCODE -eq 0) { $redis = "localhost:6379" }
} elseif (-not $mongoService) {
    Write-Warning "Không thấy MongoDB service lẫn Docker. Hãy cài MongoDB hoặc Docker Desktop."
}

# 2. Khóa JWT cố định cho máy này (lưu ở file local, đã nằm trong .gitignore) để khởi động lại không bị đăng xuất.
$keyFile = "$root\.env.local-jwt"
if (-not (Test-Path $keyFile)) {
    $bytes = New-Object byte[] 48
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($bytes); $rng.Dispose()
    [Convert]::ToBase64String($bytes) | Set-Content $keyFile -NoNewline
}
$jwt = Get-Content $keyFile -Raw

# 3. Kiểm tra build trước để báo lỗi ngay tại cửa sổ này.
dotnet build "$root\backend\ExecutiveDesk.Api.csproj" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build backend thất bại – xem lỗi ở trên." }

# 4. Mở API, web (và mobile) trong các cửa sổ riêng.
$apiCmd = "`$env:ASPNETCORE_ENVIRONMENT='Development'; `$env:Jwt__SigningKey='$jwt'; `$env:Redis__ConnectionString='$redis'; dotnet run --no-build --project '$root\backend\ExecutiveDesk.Api.csproj' --urls http://localhost:5000"
Start-Process powershell -ArgumentList "-NoExit", "-Command", "`$host.UI.RawUI.WindowTitle='Executive Desk API'; $apiCmd"

$webCmd = "Set-Location '$root\web'; if (-not (Test-Path node_modules)) { npm install }; `$env:NEXT_PUBLIC_API_URL='http://localhost:5000'; npm run dev"
Start-Process powershell -ArgumentList "-NoExit", "-Command", "`$host.UI.RawUI.WindowTitle='Executive Desk Web'; $webCmd"

if ($Mobile) {
    $mobileCmd = "Set-Location '$root\mobile'; if (-not (Test-Path node_modules)) { npm install }; `$env:EXPO_PUBLIC_API_URL='http://10.0.2.2:5000'; npm start"
    Start-Process powershell -ArgumentList "-NoExit", "-Command", "`$host.UI.RawUI.WindowTitle='Executive Desk Mobile'; $mobileCmd"
}

Write-Host ""
Write-Host "Đang khởi động… Sau khoảng 15 giây mở http://localhost:3000" -ForegroundColor Green
Write-Host "Tài khoản demo: chọn trên màn hình đăng nhập, mật khẩu DemoDesk2026!"
Write-Host "Dừng: đóng các cửa sổ API / Web (hoặc Ctrl+C trong từng cửa sổ)."
Start-Sleep -Seconds 12
Start-Process "http://localhost:3000"
