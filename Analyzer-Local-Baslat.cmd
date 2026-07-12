@echo off
setlocal

set "APP_PORT=8788"
set "APP_URL=http://127.0.0.1:%APP_PORT%"
set "PROJECT_DIR=%~dp0"

cd /d "%PROJECT_DIR%"

echo Analyzer baslatiliyor...
echo Adres: %APP_URL%
echo.

powershell -NoProfile -ExecutionPolicy Bypass -Command "$port = [int]$env:APP_PORT; $conn = Get-NetTCPConnection -LocalPort $port -ErrorAction SilentlyContinue | Select-Object -First 1; if ($conn) { $proc = Get-Process -Id $conn.OwningProcess -ErrorAction SilentlyContinue; Write-Host ($port.ToString() + ' portu su anda kullaniliyor.'); Write-Host ('Kullanan program: ' + $proc.ProcessName + ' PID: ' + $conn.OwningProcess); Write-Host 'Analyzer icin once bu programi kapatmalisin veya APP_PORT degerini degistirmelisin.'; exit 1 }"
if errorlevel 1 (
    echo.
    pause
    exit /b 1
)

start "" powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Sleep -Seconds 4; Start-Process '%APP_URL%'"

dotnet run --project "Analyzer\Analyzer.csproj" --launch-profile http

endlocal
