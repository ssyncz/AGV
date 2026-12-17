param(
    [string]$BackendUrl = 'http://127.0.0.1:8000',
    [string]$ExePath = '',
    [string[]]$ExeArgs = @()
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $ExePath) { $ExePath = Join-Path $root 'unity_twin_build\AGVTwin.exe' }
if (-not (Test-Path -LiteralPath $ExePath)) {
    Write-Host "未找到 exe：$ExePath"
    Write-Host '请先用 Unity 打开 unity_twin 项目，再执行菜单 AGV Twin -> Build Windows EXE。'
    exit 1
}

function Test-TwinApi {
    try {
        $uri = $BackendUrl.TrimEnd('/') + '/api/v1/map/'
        $response = Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 2
        return $response.StatusCode -eq 200
    } catch {
        return $false
    }
}

$backendProcess = $null
if (-not (Test-TwinApi)) {
    $candidates = @()
    if ($env:AGV_PYTHON) { $candidates += $env:AGV_PYTHON }
    $candidates += 'C:\Users\ssync\miniconda3\envs\pmp\python.exe'
    $candidates += 'python'

    $python = $null
    foreach ($candidate in $candidates) {
        try {
            & $candidate -c "import django" 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) { $python = $candidate; break }
        } catch {
        }
    }

    if (-not $python) {
        Write-Host '未找到安装了 Django 的 Python。请先激活 pmp 环境，或手动运行 python manage.py runserver 127.0.0.1:8000。'
        exit 1
    }

    Write-Host "正在启动 Django 后端：$python manage.py runserver 127.0.0.1:8000"
    $backendProcess = Start-Process -FilePath $python `
        -ArgumentList @('manage.py', 'runserver', '127.0.0.1:8000', '--noreload') `
        -WorkingDirectory $root -PassThru -WindowStyle Hidden

    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        if (Test-TwinApi) { $ready = $true; break }
        if ($backendProcess.HasExited) { break }
    }

    if (-not $ready) {
        Write-Host '后端未能在 15 秒内就绪，请检查 MySQL 是否启动、数据库是否已初始化。'
        if ($backendProcess -and -not $backendProcess.HasExited) {
            Stop-Process -Id $backendProcess.Id -ErrorAction SilentlyContinue
        }
        exit 1
    }
}

Write-Host '后端已就绪，正在启动 Unity 三维孪生...'
if ($ExeArgs -and $ExeArgs.Count -gt 0) {
    $app = Start-Process -FilePath $ExePath -ArgumentList $ExeArgs -PassThru
} else {
    $app = Start-Process -FilePath $ExePath -WorkingDirectory (Split-Path -Parent $ExePath) -PassThru
}
Wait-Process -Id $app.Id

if ($backendProcess -and -not $backendProcess.HasExited) {
    Stop-Process -Id $backendProcess.Id -ErrorAction SilentlyContinue
}
Write-Host 'Unity 三维孪生已退出。'
