# Dựng lại hai Lô demo WF-04 trên CrabShareDev (chỉ dùng ở máy). XOÁ mọi Lô đang có trong CrabShareDev.
$sql = Join-Path $PSScriptRoot 'WF04__two_demo_lots.sql'
sqlcmd -S '(localdb)\MSSQLLocalDB' -d CrabShareDev -b -I -f 65001 -W -i $sql
if ($LASTEXITCODE -ne 0) { Write-Error 'Failed: nothing was changed (transaction rolled back).'; exit 1 }
