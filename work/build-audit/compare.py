from pathlib import Path
import hashlib
import shutil
import struct
import sys

steam = Path("C:/Program Files (x86)/Steam")
workspace = Path(__file__).resolve().parent

def varint(data, offset):
    value = 0
    shift = 0
    while True:
        byte = data[offset]
        offset += 1
        value |= (byte & 127) << shift
        if byte < 128:
            return value, offset
        shift += 7

def fields(data):
    offset = 0
    while offset < len(data):
        tag, offset = varint(data, offset)
        wire = tag & 7
        if wire == 0:
            value, offset = varint(data, offset)
        elif wire == 2:
            length, offset = varint(data, offset)
            value = data[offset:offset + length]
            offset += length
        else:
            length = {1: 8, 5: 4}[wire]
            value = data[offset:offset + length]
            offset += length
        yield tag >> 3, value

def entries(path):
    blob = path.read_bytes()
    magic, length = struct.unpack_from('<II', blob)
    assert magic == 0x71F617D0
    for key, record in fields(blob[8:8+length]):
        if key == 1:
            f = dict(fields(record))
            yield f[1].decode().replace('\\', '/'), f.get(5), f.get(2,0)

app, depot, manifest = sys.argv[1:4]
cache = steam/'depotcache'/f'{depot}_{manifest}.manifest'
items = list(entries(cache))
src = steam/'steamapps'/'content'/f'app_{app}'/f'depot_{depot}'
bundle = workspace/'binaries'/manifest
bundle.mkdir(exist_ok=True, parents=True)
found = 0
missing = []
for name, digest, length in items:
    parts = name.split('/')
    if len(parts) != 3 or parts[1].lower() != 'managed' or not name.lower().endswith('.dll'):
        continue
    dest = bundle/parts[-1]
    choices = [dest, src/name, Path('D:/Steam/steamapps/common/Battlerite')/name, *(workspace/'binaries').glob('*/'+parts[-1])]
    for file in choices:
        try:
            with file.open('rb') as handle:
                content = handle.read(length)
        except OSError:
            continue
        if hashlib.sha1(content).digest() == digest:
            if dest != file:
                dest.write_bytes(content)
            found += 1
            break
    else:
        missing.append(parts[-1])
names = [n for n, _, _size in items if n.lower().endswith(('.exe','.so','.x86_64')) and not n.startswith('Old/')]
print(manifest, 'managed verified:', found, 'missing:', missing, 'executables:', names[:12])
if not found or missing:
    sys.exit(1)
