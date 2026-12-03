import json
from pathlib import Path

miss = json.loads(
    Path(r"F:\Transub Player\tools\_polish_miss_keys.json").read_text(encoding="utf-8")
)
lines = ["TRANSLATIONS = ["]
for x in miss:
    k = x["key"]
    en = x["en"][:70].replace('"', "'")
    lines.append(f'    ({json.dumps(k, ensure_ascii=False)}, None),  # {en}')
lines.append("]")
Path(r"F:\Transub Player\tools\_trans_skeleton.py").write_text(
    "\n".join(lines), encoding="utf-8"
)
print("wrote", len(miss))