from pathlib import Path
from struct import unpack_from
from collections import Counter
from dataclasses import dataclass, field
import base64
import json
import subprocess


class Bits:
    def __init__(self, payload, length, offset=0):
        self.p = payload
        self.n = length
        self.b = offset

    def get(self, width):
        end = self.b + width
        if end > self.n:
            raise ValueError("Truncated world entry")
        word = int.from_bytes(self.p[self.b // 8:(end + 7) // 8], "little")
        value = (word >> (self.b % 8)) & ((1 << width) - 1)
        self.b = end
        return value

    def cut(self, length):
        size = (length + 7) // 8
        return Bits(self.get(8 * size).to_bytes(size, "little"), length)

    def align(self):
        self.get((-self.b) % 8)


def records(payload):
    if len(payload)<4:
        raise ValueError("Truncated replay header")
    header_bits=unpack_from("<i",payload)[0]
    offset=4+(header_bits+7)//8
    if header_bits<0 or offset>len(payload):
        raise ValueError("Invalid replay header length")
    while offset < len(payload):
        if len(payload)-offset<13:
            raise ValueError("Truncated replay record header")
        kind, timestamp, _, bits = unpack_from("<Bffi", payload, offset)
        offset += 13
        end = offset + (bits + 7) // 8
        if bits<0 or end>len(payload):
            raise ValueError("Invalid replay record length")
        if kind == 2 and bits>=8 and payload[offset] == 65:
            if bits<24:
                raise ValueError("Truncated world envelope")
            size=unpack_from("<H",payload,offset+1)[0]
            if size>bits-24:
                raise ValueError("Truncated world payload")
            yield timestamp, Bits(payload[offset + 3:end], size)
        offset = end


@dataclass
class Coverage:
    snapshots: int = 0
    decoded: int = 0
    removals: int = 0
    payloads: int = 0
    failures: Counter = field(default_factory=Counter)
    first_failed_ticks: dict = field(default_factory=dict)


class TypedRemovals:
    def __init__(self, registry):
        self.registry = registry
        self.reader = None

    def read(self, world, wire):
        if self.registry is None:
            raise ValueError(f"schema-bound removal requires registry for wire type {wire}")
        if self.reader is None:
            script = Path(__file__).with_name("ReadRemoval.ps1")
            self.reader = subprocess.Popen(
                ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                 str(script), str(self.registry)], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
        encoded = base64.b64encode(world.p)
        self.reader.stdin.write(f"{wire} {world.n} {world.b} ".encode() + encoded + b"\n")
        self.reader.stdin.flush()
        reply = self.reader.stdout.readline()
        if not reply:
            raise RuntimeError("Retail destruction-table reader stopped before returning a result")
        result = json.loads(reply)
        if "error" in result:
            raise ValueError(f"wire type {wire}: {result['error']}")
        if not world.b <= result["end"] <= world.n:
            raise ValueError("Invalid destruction-table boundary")
        world.b = result["end"]
        return {key: (kind, tuple(value) if isinstance(value, list) else value)
                for key, kind, value in result["fields"]}

    def close(self):
        if self.reader is not None:
            self.reader.stdin.close()
            self.reader.stdout.close()
            self.reader.wait()


def removal_fields(world, tables):
    if world.get(1):
        return tables.read(world, world.get(14))
    values = {}
    count = world.get(32)
    if count > (world.n - world.b) // 40:
        raise ValueError("Invalid removal field count")
    for _ in range(count):
        key = world.get(32)
        kind = world.get(8)
        if kind in (4, 5):
            world.align()
            value = tuple(unpack_from("<f", world.get(32).to_bytes(4, "little"))[0] for _ in range(kind - 3))
            if kind == 4:
                value = value[0]
        elif kind == 6:
            value = (world.get(10), world.get(8))
        elif kind in (1, 2, 8, 19, 31):
            value = world.get({1: 1, 2: 32, 8: 14, 19: 32, 31: 8}[kind])
            if kind == 2 and value >= 1 << 31:
                value -= 1 << 32
        else:
            raise ValueError(f"unknown removal value type {kind}")
        values[key if key < 1 << 31 else key - (1 << 32)] = (kind, value)
    return values


def snapshots(payload, coverage=None, registry=None):
    tables = TypedRemovals(registry)
    try:
        yield from _snapshots(payload, coverage, tables)
    finally:
        tables.close()


def resolved_snapshots(payload, coverage, registry):
    """Attach the active generation to deltas. Ordinary updates carry only the entity index."""
    generations = {}
    for timestamp, tick, millis, removed, changes in snapshots(payload, coverage, registry):
        for entity, generation, _ in removed:
            if generations.get(entity) == generation:
                del generations[entity]
        resolved = []
        for entity, generation, wire, bits in changes:
            if wire:
                generations[entity] = generation
            resolved.append((entity, generations.get(entity), wire, bits))
        yield timestamp, tick, millis, removed, resolved


def _snapshots(payload, coverage, tables):
    for timestamp, world in records(payload):
        if not world.get(1):
            continue
        tick = world.get(17)
        millis = world.get(22)
        if coverage is not None:
            coverage.snapshots += 1
        removed, changes = [], []
        try:
            for _ in range(world.get(6)):
                entity, generation = world.get(10), world.get(8)
                fields = removal_fields(world, tables) if world.get(1) else None
                removed.append((entity, generation, fields))
            for _ in range(world.get(10)):
                entry = world.cut(world.get(14))
                spawn = entry.get(1)
                entity = entry.get(10)
                generation = entry.get(8) if spawn else None
                wire = entry.get(14) if spawn else 0
                changes.append((entity, generation, wire, entry))
        except ValueError as exc:
            if coverage is None:
                raise ValueError(f"World tick {tick}: {exc}") from exc
            reason = str(exc)
            coverage.failures[reason] += 1
            coverage.first_failed_ticks.setdefault(reason, tick)
            continue
        if coverage is not None:
            coverage.decoded += 1
            coverage.removals += len(removed)
            coverage.payloads += sum(fields is not None for _, _, fields in removed)
        yield timestamp, tick, millis, removed, changes


def entries(payload, coverage=None, registry=None):
    for timestamp, tick, _, _, changes in snapshots(payload, coverage, registry):
        for change in changes:
            yield timestamp, tick, *change


def stock_types(registry):
    data = Path(registry).read_bytes()
    ids = []
    offset = 8
    for _ in range(unpack_from("<i", data, 4)[0]):
        bits, type_id = unpack_from("<ii", data, offset)
        ids.append(type_id)
        offset += 4 + (bits + 7) // 8
    # Private Arena preserves all retail wire IDs and appends its custom
    # records. Sorting the merged registry numerically shifts late retail IDs,
    # including Bakko's equipped rites. See ArenaFrames.ArenaWireTypes.
    return [0, *sorted(ids, key=lambda n: (1937802501 <= n <= 1937802531, n))]


def stock_wire(registry, stable_id):
    return stock_types(registry).index(stable_id)
