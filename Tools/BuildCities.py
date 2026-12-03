"""Build CtrlDesk's offline place picker from the GeoNames cities15000 dump (CC BY 4.0)."""
import gzip
import sys
from pathlib import Path
from zipfile import ZipFile

names = {
    "1591449": "박닌", "1581130": "하노이", "1566083": "호찌민", "1583992": "다낭",
    "1835848": "서울", "1838524": "부산", "1850147": "도쿄",
}
with ZipFile(sys.argv[1]) as source:
    rows = [line.split("\t") for line in source.read("cities15000.txt").decode().splitlines()]
result = []
for row in sorted(rows, key=lambda r: -int(r[14] or 0)):
    if not row[17]:
        continue
    aliases = [s for s in row[3].split(",") if any("가" <= c <= "힣" for c in s)]
    if row[0] in names:
        aliases.insert(0, names[row[0]])
    result.append("\t".join([row[0], row[1], row[2], ",".join(dict.fromkeys(aliases)),
                             row[8], f"{float(row[4]):.2f}", f"{float(row[5]):.2f}", row[17]]))
target = Path(__file__).resolve().parents[1] / "Source" / "Cities.tsv.gz"
target.write_bytes(gzip.compress(("\n".join(result) + "\n").encode(), compresslevel=9, mtime=0))
print(f"{len(result)} places, {target.stat().st_size:,} bytes")
