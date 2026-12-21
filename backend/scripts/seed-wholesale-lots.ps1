# Thêm 3 Lô mua sỉ mẫu (CS-2612-WF5, WF6, WF7) vào CSDL dev hoặc CSDL test để thử trang /customer/direct-sales.
# Từ thư mục gốc repo:
#   powershell -ExecutionPolicy Bypass -File backend/scripts/seed-wholesale-lots.ps1
#   powershell -ExecutionPolicy Bypass -File backend/scripts/seed-wholesale-lots.ps1 -Database CrabShareWholesaleTest
# Cần DbMigrator đã chạy tới V096. Chỉ nhận CrabShareDev hoặc tên dạng CrabShare*Test*.
param([string]$Database = 'CrabShareDev', [string]$Server = '(localdb)\MSSQLLocalDB')
$ErrorActionPreference = 'Stop'
if ($Database -ne 'CrabShareDev' -and $Database -notlike 'CrabShare*Test*') { throw "Từ chối: $Database không phải CSDL dev hoặc test." }
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$seedPath = Join-Path $repoRoot 'database/seed/WS01__wholesale_demo_lots.sql'
$connection = New-Object System.Data.SqlClient.SqlConnection "Server=$Server;Database=$Database;Trusted_Connection=True;TrustServerCertificate=True"
try {
    $connection.Open()
    $command = $connection.CreateCommand()
    $command.CommandTimeout = 120
    $command.CommandText = Get-Content -LiteralPath $seedPath -Raw -Encoding UTF8
    $table = New-Object System.Data.DataTable
    $adapter = New-Object System.Data.SqlClient.SqlDataAdapter $command
    [void]$adapter.Fill($table)
    $table | Format-Table -AutoSize
} finally {
    $connection.Dispose()
}
