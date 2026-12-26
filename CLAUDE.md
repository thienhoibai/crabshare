# Cross-agent memory (Claude <-> Antigravity)
Đầu phiên: dùng skill `ai-memory`, đọc `.ai-memory/MEMORY.md`, `handoff.md`, dòng WRITE mới nhất của Antigravity trong `.ai-memory/sync-log.md`, rồi ghi dòng READ (ack + tóm tắt bằng lời mình). Cuối phiên/sau mốc lớn: cập nhật memory và ghi dòng WRITE. Kiểm tra: `powershell -File .ai-memory/check.ps1`.
