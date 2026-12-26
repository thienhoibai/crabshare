"""Đọc lại Phiếu, Business Rule và các TL (.docx) thành chữ thuần để bong bóng chat tra được.

Chạy khi tài liệu gốc thay đổi:  python -X utf8 tools/team-chat/cap-nhat-tai-lieu.py [thư mục tài liệu]
Chỉ đọc tài liệu gốc, không sửa.
"""
import html
import re
import sys
import zipfile
from pathlib import Path

nguon = Path(sys.argv[1] if len(sys.argv) > 1 else "D:/Crabshare_TaiLieu")
dich = Path(__file__).parent / "tai-lieu"


def chu(xml: str) -> str:
    xml = re.sub(r"<w:tab/>|<w:br/>", " ", xml)
    return html.unescape("".join(re.findall(r"<w:t(?: [^>]*)?>([^<]*)</w:t>", xml))).strip()


def doc_file(path: Path) -> str:
    xml = zipfile.ZipFile(path).read("word/document.xml").decode("utf-8")
    dong = []
    # Mỗi dòng bảng thành một dòng chữ, để mã quy tắc và nội dung nằm cạnh nhau.
    for khoi in re.findall(r"<w:tr[ >].*?</w:tr>|<w:p[ >].*?</w:p>", xml, re.S):
        if khoi.startswith("<w:tr"):
            o = [" ".join(filter(None, map(chu, re.findall(r"<w:p[ >].*?</w:p>", c, re.S)))) for c in re.findall(r"<w:tc[ >].*?</w:tc>", khoi, re.S)]
            dong.append(" | ".join(o))
        else:
            dong.append(chu(khoi))
    return "\n".join(d for d in dong if d.strip(" |"))


files = sorted(p for p in nguon.glob("*.docx") if not p.name.startswith("~$"))
if not files:
    sys.exit(f"Không thấy tệp .docx trong {nguon}")
dich.mkdir(exist_ok=True)
for p in files:
    text = doc_file(p)
    (dich / f"{p.stem}.md").write_text(f"# {p.stem}\n\n{text}\n", encoding="utf-8")
    print(f"{len(text):>7} chữ  {p.name}")
