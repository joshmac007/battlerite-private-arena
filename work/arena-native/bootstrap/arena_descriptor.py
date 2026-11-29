"""Resolve private Arena maps and seat choices against the local retail files."""
import argparse
import hashlib
import json
import struct
import subprocess
import uuid
from pathlib import Path

HERE = Path(__file__).resolve().parent


def varint(data, offset):
    value = 0
    for shift in range(0, 70, 7):
        if offset >= len(data):
            raise ValueError("Truncated manifest varint")
        byte = data[offset]
        offset += 1
        value |= (byte & 127) << shift
        if byte < 128:
            return value, offset
    raise ValueError("Invalid manifest varint")


def fields(data):
    result, offset = {}, 0
    while offset < len(data):
        tag, offset = varint(data, offset)
        wire = tag & 7
        if wire == 0:
            value, offset = varint(data, offset)
        else:
            if wire == 2:
                n, offset = varint(data, offset)
            else:
                n = {1: 8, 5: 4}[wire]
            if n > len(data) - offset:
                raise ValueError("Truncated manifest value")
            value = data[offset:offset+n]
            offset += n
        result.setdefault(tag >> 3, []).append(value)
    return result


def describe(install, guid, header_file, roster=None):
    guid = uuid.UUID(guid)
    manifest = fields((install / "bundles/metadata").read_bytes())
    asset = next(fields(item) for item in manifest[3] if fields(item).get(1) == [guid.bytes_le])
    bundle = fields(manifest[4][asset[3][0]])[9][0].decode()
    map_dir = install / "Battlerite/Maps"
    sources = [map_dir / (guid.hex + ext) for ext in (".smo", ".clg", ".snm", ".mnm")]
    sources.append(install / "bundles" / bundle)
    digests = {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in sources}
    objects = json.loads(subprocess.check_output([str(HERE/"ArenaMap.exe"), str(install), guid.hex]))
    spawns = sorted((o for o in objects if o["group"] == "SpawnPoint"), key=lambda o: (o["team"],o["member"]))
    expected = {(t, m) for t in (1,2) for m in range(3)}
    if {(o["team"], o["member"]) for o in spawns} != expected or len(spawns) != 6:
        raise ValueError("Incomplete or duplicate native Arena spawns")
    logs = [json.loads(line) for line in header_file.read_text(encoding="utf-8-sig").splitlines()]
    refs = [r for r in logs if r.get("complete") and r["map"] == guid.hex and r["matchType"] == "PRIVATE"]
    if not refs:
        raise ValueError("No completed native PRIVATE header for this map")
    result = {"mapGuid": guid.hex, "asset": asset[4][0].decode(), "localFiles": digests,
              "spawns": spawns, "vortex": next(o for o in objects if o["group"] == "SuddenDeath"),
              "references": [{"record": Path(r["file"]).name, "gameplayVersion": r["version"],
                              "teamSize": r["teamSize"], "roundsToWin": r["roundsToWin"],
                              "recordedChampionTypes": r["championIds"]} for r in refs]}
    if roster is not None:
        by_seat = {(r["team"],r["member"]):r["championId"] for r in roster}
        if set(by_seat) != expected or len(roster) != 6:
            raise ValueError("Six distinct player slots are required")
        data = (install / "Battlerite/NetworkStructure.bin").read_bytes()
        version, count = struct.unpack_from("<ii", data)
        if version != 1 or not 0 < count < 16384:
            raise ValueError("Unexpected private schema")
        ids, off = set(), 8
        for _ in range(count):
            bits, native_id = struct.unpack_from("<ii", data, off)
            off += 4 + (bits+7)//8
            if bits < 32 or off > len(data):
                raise ValueError("Truncated private schema")
            ids.add(native_id)
        champions = set(json.loads(subprocess.check_output(
            [str(HERE/"ArenaMap.exe"), str(install), "--champions"]))) & ids
        invalid = set(by_seat.values()) - champions
        if invalid:
            raise ValueError(f"These types lack a native playable character definition or network record: {invalid}")
        result["roster"] = [dict(s, championId=by_seat[(s["team"],s["member"])]) for s in spawns]
    return result


if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("install", type=Path)
    parser.add_argument("map")
    parser.add_argument("--headers", type=Path, default=HERE/"headers.ndjson")
    parser.add_argument("--roster", type=Path, help="JSON with six team, member and championId rows")
    args=parser.parse_args()
    print(json.dumps(describe(args.install,args.map,args.headers,
                              json.loads(args.roster.read_text()) if args.roster else None),indent=2))
