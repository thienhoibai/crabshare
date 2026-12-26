# Kiểm tra Claude và Antigravity có đọc/hiểu việc của nhau không.
# Chạy: powershell -File .ai-memory/check.ps1
$dir = $PSScriptRoot
$root = Split-Path $dir -Parent
$log = Join-Path $dir 'sync-log.md'
$rx = '^- (\d{4}-\d\d-\d\d \d\d:\d\d) \| (claude|antigravity) \| (READ|WRITE) \| (?:ack )?W(\d+) \| (.*)$'
$rows = Get-Content $log -Encoding UTF8 | ForEach-Object {
  if ($_ -match $rx) { [pscustomobject]@{ Time=$Matches[1]; Agent=$Matches[2]; Kind=$Matches[3]; N=[int]$Matches[4]; Text=$Matches[5] } }
}
$head = (git -C $root rev-parse --short HEAD) 2>$null
$branch = (git -C $root rev-parse --abbrev-ref HEAD) 2>$null
Write-Host "Repo: $branch @ $head" -ForegroundColor Cyan
foreach ($f in 'MEMORY.md','handoff.md','decisions.md') {
  $i = Get-Item (Join-Path $dir $f); Write-Host ("  {0,-13} sửa lần cuối {1:yyyy-MM-dd HH:mm}" -f $f, $i.LastWriteTime)
}
Write-Host ''
$agents = 'claude','antigravity'
$ok = $true
foreach ($a in $agents) {
  $other = $agents | Where-Object { $_ -ne $a }
  $lastW = $rows | Where-Object { $_.Agent -eq $a -and $_.Kind -eq 'WRITE' } | Sort-Object N | Select-Object -Last 1
  $lastR = $rows | Where-Object { $_.Agent -eq $a -and $_.Kind -eq 'READ' } | Sort-Object N, Time | Select-Object -Last 1
  $otherW = $rows | Where-Object { $_.Agent -eq $other -and $_.Kind -eq 'WRITE' } | Sort-Object N | Select-Object -Last 1
  Write-Host "== $a ==" -ForegroundColor Yellow
  if ($lastW) { Write-Host "  Ghi gần nhất : W$($lastW.N) lúc $($lastW.Time)" } else { Write-Host '  Ghi gần nhất : (chưa có)' }
  if ($lastR) { Write-Host "  Đọc gần nhất : ack W$($lastR.N) lúc $($lastR.Time)" } else { Write-Host '  Đọc gần nhất : (chưa có)' }
  if ($otherW) {
    if ($lastR -and $lastR.N -ge $otherW.N) { Write-Host "  => ĐÃ đọc bản mới nhất của $other (W$($otherW.N))." -ForegroundColor Green; Write-Host "     Hiểu là: $($lastR.Text)" }
    else { Write-Host "  => CHƯA xác nhận đọc W$($otherW.N) của $other." -ForegroundColor Red; $ok = $false }
  }
}
Write-Host ''
Write-Host $(if ($ok) { 'KẾT LUẬN: hai bên đã đọc việc của nhau.' } else { 'KẾT LUẬN: còn bên chưa xác nhận. Bảo agent đó: "đọc .ai-memory và ghi dòng READ vào sync-log.md".' }) -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
Write-Host 'Kiểm chứng sâu: hỏi mỗi agent "việc gần nhất của agent kia là gì?" rồi đối chiếu dòng "Hiểu là" ở trên.'
