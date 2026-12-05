<#
.SYNOPSIS
  Đưa ngân hàng giả lập lên Azure App Service, chung gói với API (không thêm chi phí), và nối hoặc ngắt API với nó.

.DESCRIPTION
  Chạy từ thư mục gốc của repo, sau khi `az login`. Script không in giá trị bí mật nào ra màn hình.

    .\backend\tools\CrabShare.MockBank\azure-deploy.ps1 -PackageOnly    # chỉ build và đóng gói, không gọi Azure
    .\backend\tools\CrabShare.MockBank\azure-deploy.ps1                 # tạo app (nếu chưa có) và deploy ngân hàng giả; KHÔNG đổi gì ở API
    .\backend\tools\CrabShare.MockBank\azure-deploy.ps1 -ConnectApi     # như trên, rồi nối API với ngân hàng (API khởi động lại)
    .\backend\tools\CrabShare.MockBank\azure-deploy.ps1 -DisconnectApi  # trả API về cổng giả lập nằm trong API (API khởi động lại)

  Nối API chỉ có tác dụng khi API trên Azure đã chạy bản có MockBankPaymentGateway (nhánh này đã vào develop và deploy xong).
  Khoá ký dùng chung và mã vận hành của trang ngân hàng được sinh ngẫu nhiên ở lần chạy đầu và chỉ nằm trong cấu hình App Service.
  Xem mã vận hành: Azure Portal, App Service của ngân hàng, Environment variables, Bank__OperatorKey.
#>
param(
    [string]$ResourceGroup = 'crabshare-rg',
    [string]$Plan = 'crabshare-plan',
    [string]$BankApp = 'crabshare-mock-bank',
    [string]$ApiApp = 'crabshare-api',
    [switch]$PackageOnly,
    [switch]$ConnectApi,
    [switch]$DisconnectApi
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'CrabShare.MockBank.csproj'
$work = Join-Path ([IO.Path]::GetTempPath()) 'crabshare-mock-bank-deploy'
$publish = Join-Path $work 'publish'
$zip = Join-Path $work 'mock-bank.zip'
$bankUrl = "https://$BankApp.azurewebsites.net"
$apiUrl = "https://$ApiApp.azurewebsites.net"

function Invoke-Az {
    # az ghi cảnh báo ra stderr. Khi stderr bị chuyển hướng, Windows PowerShell 5.1 coi mỗi dòng là một lỗi và dừng script
    # nếu đang ở chế độ Stop, dù lệnh thành công. Vì vậy tạm hạ chế độ lỗi, gom stderr vào file và chỉ xét mã thoát.
    $stderr = Join-Path ([IO.Path]::GetTempPath()) "crabshare-mock-bank-az-$PID.err"
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = & az @args 2> $stderr }
    finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) {
        $detail = if (Test-Path $stderr) { (Get-Content $stderr -Raw) } else { '' }
        throw "Lệnh az $($args[0]) $($args[1]) $($args[2]) lỗi (mã $LASTEXITCODE). $detail"
    }
    return $output
}

function New-Secret {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Get-Setting([string]$App, [string]$Name) {
    return [string](Invoke-Az webapp config appsettings list -g $ResourceGroup -n $App --query "[?name=='$Name'].value" -o tsv)
}

function Wait-Http([string]$Url, [int[]]$Expected, [string]$What) {
    for ($i = 0; $i -lt 40; $i++) {
        $code = 0
        try { $code = [int](Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 15).StatusCode }
        catch { if ($_.Exception.Response) { $code = [int]$_.Exception.Response.StatusCode } }
        if ($Expected -contains $code) { Write-Host "$What : $code"; return }
        Start-Sleep -Seconds 8
    }
    throw "$What chưa sẵn sàng sau hơn 5 phút ($Url)."
}

if ($DisconnectApi) {
    Invoke-Az webapp config appsettings delete -g $ResourceGroup -n $ApiApp --setting-names Payments__Provider Payments__MockBank__BaseUrl --output none
    Wait-Http "$apiUrl/api/health/ready" @(200) 'API sau khi ngắt ngân hàng giả'
    Write-Host 'API đã trở về cổng giả lập nằm trong API.'
    return
}

# ---------- 1. Build và đóng gói ----------
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $publish | Out-Null
& dotnet publish $project -c Release -o $publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish lỗi.' }
Remove-Item -Force (Join-Path $publish 'appsettings.Development.json') -ErrorAction SilentlyContinue
# tar.exe của Windows ghi đường dẫn kiểu Linux; ZipFile của PowerShell 5.1 ghi dấu \ nên không dùng.
Push-Location $publish
try {
    $items = Get-ChildItem -Name
    & "$env:SystemRoot\System32\tar.exe" -a -c -f $zip @items
    if ($LASTEXITCODE -ne 0) { throw 'Đóng gói zip lỗi.' }
}
finally { Pop-Location }
Write-Host "Đã đóng gói: $zip ($([math]::Round((Get-Item $zip).Length / 1KB)) KB)"
if ($PackageOnly) { return }

# ---------- 2. App Service của ngân hàng giả ----------
$exists = [string](Invoke-Az webapp list -g $ResourceGroup --query "[?name=='$BankApp'].name" -o tsv)
if (-not $exists) {
    Write-Host "Tạo App Service $BankApp trong gói $Plan..."
    Invoke-Az webapp create -g $ResourceGroup -p $Plan -n $BankApp --runtime 'DOTNETCORE:10.0' --output none
}
Invoke-Az webapp update -g $ResourceGroup -n $BankApp --https-only true --output none
Invoke-Az webapp config set -g $ResourceGroup -n $BankApp --always-on true --ftps-state Disabled --min-tls-version 1.2 --startup-file 'dotnet CrabShare.MockBank.dll' --output none

# Khoá ký và mã vận hành: giữ giá trị đang có, chỉ sinh mới khi chưa có.
$secret = Get-Setting $BankApp 'Bank__WebhookSecret'
if (-not $secret) { $secret = New-Secret }
$operatorKey = Get-Setting $BankApp 'Bank__OperatorKey'
if (-not $operatorKey) { $operatorKey = New-Secret }
Invoke-Az webapp config appsettings set -g $ResourceGroup -n $BankApp --output none --settings `
    ASPNETCORE_ENVIRONMENT=Production "Bank__CrabShareBaseUrl=$apiUrl" "Bank__WebhookSecret=$secret" "Bank__OperatorKey=$operatorKey" `
    Bank__DataFile=/home/data/bank.json

# ---------- 3. Deploy ----------
# --track-status false: mặc định az ngồi theo dõi "Starting the site..." và có lúc treo hơn 10 phút dù gói đã lên xong.
# Script tự chờ lần deploy mới báo hoàn tất rồi mới kiểm tra /health.
$before = @(Invoke-Az webapp log deployment list -g $ResourceGroup -n $BankApp --query '[].id' -o tsv)
Invoke-Az webapp deploy -g $ResourceGroup -n $BankApp --src-path $zip --type zip --async true --track-status false --output none
$deployed = $false
for ($i = 0; $i -lt 60 -and -not $deployed; $i++) {
    Start-Sleep -Seconds 5
    foreach ($line in @(Invoke-Az webapp log deployment list -g $ResourceGroup -n $BankApp --query '[].[id,complete,status]' -o tsv)) {
        $id, $complete, $status = "$line" -split "`t"
        if ($id -and ($before -notcontains $id) -and $complete -eq 'True') {
            if ($status -ne '4') { throw "Lần deploy $id kết thúc với trạng thái $status (4 là thành công)." }
            $deployed = $true
        }
    }
}
if (-not $deployed) { throw 'Chưa thấy lần deploy mới hoàn tất sau 5 phút.' }
Wait-Http "$bankUrl/health" @(200) 'Ngân hàng giả'
Wait-Http "$bankUrl/api/bank/state" @(401) 'Trang ngân hàng đòi mã vận hành'
Write-Host "Ngân hàng giả đã chạy: $bankUrl"

# ---------- 4. Nối API (tuỳ chọn) ----------
if ($ConnectApi) {
    Invoke-Az webapp config appsettings set -g $ResourceGroup -n $ApiApp --output none --settings `
        Payments__Provider=MockBank "Payments__MockBank__BaseUrl=$bankUrl" "Payments__WebhookSecret=$secret"
    # Đổi cấu hình xong App Service còn mất vài phút mới khởi động lại; trong lúc đó tiến trình cũ vẫn trả lời.
    # Bản API có cổng ngân hàng giả và đã nhận cấu hình mới thì endpoint kết quả lệnh chi đòi chữ ký (401).
    # Tiến trình cũ, hoặc bản API chưa có cổng này, trả 404. Chờ tối đa khoảng 6 phút cho tới khi thấy 401.
    $code = 0
    for ($i = 0; $i -lt 45 -and $code -ne 401; $i++) {
        if ($i -gt 0) { Start-Sleep -Seconds 8 }
        $code = 0
        try { $code = [int](Invoke-WebRequest -Uri "$apiUrl/api/webhooks/payout-result" -Method Post -Body '{}' -ContentType 'application/json' -UseBasicParsing -TimeoutSec 15).StatusCode }
        catch { if ($_.Exception.Response) { $code = [int]$_.Exception.Response.StatusCode } }
    }
    if ($code -eq 401) { Wait-Http "$apiUrl/api/health/ready" @(200) 'API sau khi nối ngân hàng giả' }
    if ($code -ne 401) {
        Write-Warning "API trả $code thay vì 401 sau khi chờ: bản API trên Azure chưa có cổng ngân hàng giả. Đang trả cấu hình về như cũ."
        Invoke-Az webapp config appsettings delete -g $ResourceGroup -n $ApiApp --setting-names Payments__Provider Payments__MockBank__BaseUrl --output none
        throw 'Chưa nối được API. Merge nhánh vào develop, chờ deploy xong rồi chạy lại với -ConnectApi.'
    }
    Write-Host 'API đã nối với ngân hàng giả.'
}
