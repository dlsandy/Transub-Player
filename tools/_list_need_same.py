import json
import re
from pathlib import Path


def parse(p: Path):
    t = p.read_text(encoding="utf-8")
    pat = re.compile(r'x:Key="(Str\.[^"]+)"[^>]*>(.*?)</sys:String>', re.S)
    return {m.group(1): m.group(2).strip() for m in pat.finditer(t)}


en = parse(Path(r"F:\Transub Player\src\TransubPlayer\Localization\Strings.en.xaml"))
es = parse(Path(r"F:\Transub Player\src\TransubPlayer\Localization\Strings.es.xaml"))
need = json.loads(Path(r"F:\Transub Player\tools\_polish_need.json").read_text(encoding="utf-8"))
for x in need:
    if es.get(x["key"]) == x["en"]:
        print(x["key"], "=>", x["en"][:80])