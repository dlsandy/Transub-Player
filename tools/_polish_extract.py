# -*- coding: utf-8 -*-
import json
import re
from pathlib import Path

def parse(path: Path):
    text = path.read_text(encoding="utf-8")
    pat = re.compile(r'x:Key="(Str\.[^"]+)"(?:[^>]*xml:space="preserve")?[^>]*>(.*?)</sys:String>', re.S)
    return {m.group(1): m.group(2) for m in pat.finditer(text)}

root = Path(r"F:\Transub Player\src\TransubPlayer\Localization")
en = parse(root / "Strings.en.xaml")
es = parse(root / "Strings.es.xaml")
zh = parse(root / "Strings.zh-Hans.xaml")
need = []
for k in en:
    if es.get(k) == en[k] and len(en[k].strip()) > 12:
        need.append({"key": k, "en": en[k], "zh": zh.get(k, "")})
Path(r"F:\Transub Player\tools\_polish_need.json").write_text(
    json.dumps(need, ensure_ascii=False, indent=2), encoding="utf-8"
)
print(len(need))