$ErrorActionPreference = 'Stop'
$port = 5080
if ($env:STUDIO_PORT) {
    if (-not [int]::TryParse($env:STUDIO_PORT, [ref]$port) -or $port -lt 1 -or $port -gt 65535) { throw 'STUDIO_PORT must be between 1 and 65535.' }
}
foreach ($tool in @('ffmpeg', 'ffprobe')) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        Write-Host 'Khong tim thay FFmpeg/ffprobe trong PATH.' -ForegroundColor Yellow
        Write-Host 'Cai FFmpeg: winget install --id Gyan.FFmpeg --exact'
        Write-Host 'Sau do mo lai cua so nay. Xem HUONG-DAN.md.'
        exit 1
    }
}
if (-not $env:STUDIO_DATA) { $env:STUDIO_DATA = Join-Path $env:LOCALAPPDATA 'FlowVideoStudio' }
$url = "http://127.0.0.1:$port"
# Do not accidentally open an unrelated service already using this port.
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $port)
try { $listener.Start() } catch { throw "Cong $port dang duoc su dung. Dong ban FlowVideo cu hoac doi STUDIO_PORT." } finally { $listener.Stop() }
$app = $null
try {
    Write-Host "FlowVideo Studio: $url"
    Write-Host "Du lieu: $env:STUDIO_DATA"
    Write-Host 'Giu cua so nay mo khi su dung. Ctrl+C de dung.'
    $app = Start-Process -FilePath (Join-Path $PSScriptRoot 'Studio.Api.exe') -ArgumentList @('--urls', $url) -WorkingDirectory $PSScriptRoot -PassThru -NoNewWindow
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($app.HasExited) { throw "FlowVideo dung som (exit $($app.ExitCode))." }
        try {
            $response = Invoke-WebRequest -Uri "$url/api/health" -UseBasicParsing -TimeoutSec 1
            if ($response.StatusCode -eq 200) { $ready = $true; break }
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'Chua khoi dong duoc trong thoi gian cho.' }
    if ($env:FLOWVIDEO_NO_BROWSER -ne '1') { Start-Process $url }
    $app.WaitForExit()
    exit $app.ExitCode
} finally {
    if ($app -and -not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
