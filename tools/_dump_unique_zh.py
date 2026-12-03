import json
from pathlib import Path

miss = json.loads(
    Path(r"F:\Transub Player\tools\_polish_miss_keys.json").read_text(encoding="utf-8")
)
seen = []
for x in miss:
    if x["zh"] not in seen:
        seen.append(x["zh"])
Path(r"F:\Transub Player\tools\_unique_zh.txt").write_text(
    "\n".join(seen), encoding="utf-8"
)
print(len(seen))