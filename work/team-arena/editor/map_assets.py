from collections import defaultdict
from pathlib import Path
from struct import unpack_from
from uuid import UUID

lab = Path(__file__).resolve().parent
bundles = lab / "client/bundles"

def varint(data, offset):
    n = shift = 0
    while True:
        b = data[offset]
        offset += 1
        n |= (b & 127) << shift
        if b < 128:
            return n, offset
        shift += 7

def parse(data):
    record = defaultdict(list)
    offset = 0
    while offset < len(data):
        tag, offset = varint(data, offset)
        wire = tag & 7
        if wire == 0:
            value, offset = varint(data, offset)
        else:
            if wire == 2:
                length, offset = varint(data, offset)
            else:
                length = {1:8, 5:4}[wire]
            value = data[offset:offset+length]
            offset += length
        record[tag >> 3].append(value)
    return record

manifest = parse((bundles / "metadata").read_bytes())
assets = [parse(r) for r in manifest[3]]
content = [parse(r) for r in manifest[4]]
if __name__ == "__main__":
    import sys,re
    for asset in assets:
        names = [n.decode() for n in asset[4]]
        if any(re.search(sys.argv[1], n, re.I) for n in names) or any(t == 2048 for t in asset[5]):
            print(asset[1][0].hex(), asset.get(3,[0])[0], names[:4],asset[5][:4])
