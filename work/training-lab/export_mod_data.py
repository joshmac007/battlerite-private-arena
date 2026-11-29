import hashlib
import json
import re
import sqlite3
from pathlib import Path
from uuid import UUID

from map_assets import assets, content, lab

output = lab.parents[1] / "outputs"
source = lab / "client/Battlerite"
objects = json.loads((lab / "export/gameplay.json").read_bytes())["GameObjects"]
by_id = {int(obj["Id"]): obj for obj in objects}
assert len(by_id) == len(objects)
english = {}
for line in (source / "Localization/English.ini").read_text(encoding="utf-8-sig").splitlines():
    key, sep, value = line.partition("=")
    if sep and re.fullmatch("[0-9a-fA-F]{32}", key):
        english[key.lower()] = value

def constants(obj):
    return {p["Name"]:p["Value"] for p in obj.get("Constants", [])}

def summary(obj):
    values = constants(obj)
    return {"id": int(obj["Id"]), "internal_name": obj["Name"],
            "english_name": english.get(values.get("Name", "")), "path": obj["Path"]}

dbfile = lab / "export/gameplay-temp.sqlite"
dbfile.unlink(missing_ok=True)
db = sqlite3.connect(dbfile)
db.executescript("""
CREATE TABLE objects (id INTEGER PRIMARY KEY, name TEXT, path TEXT, definition_json TEXT NOT NULL);
CREATE INDEX objects_name ON objects(name COLLATE NOCASE);
CREATE INDEX objects_path ON objects(path COLLATE NOCASE);
CREATE TABLE constants (object_id INTEGER, name TEXT, type TEXT, value TEXT);
CREATE INDEX constants_object ON constants(object_id,name);
CREATE TABLE asset_entries (guid TEXT, name TEXT, type_code INTEGER, asset_index INTEGER, bundle TEXT);
CREATE INDEX asset_guids ON asset_entries(guid);
CREATE INDEX asset_names ON asset_entries(name COLLATE NOCASE);
CREATE TABLE english (guid TEXT PRIMARY KEY, text TEXT);
CREATE TABLE sources (file TEXT PRIMARY KEY, sha256 TEXT);
""")
db.executemany("INSERT INTO objects VALUES (?,?,?,?)",
    ((int(o["Id"]),o["Name"],o["Path"],json.dumps(o,separators=(",",":"),ensure_ascii=False)) for o in objects))
db.executemany("INSERT INTO constants VALUES (?,?,?,?)",
    ((int(o["Id"]),c["Name"],c["ValueType"],c.get("Value")) for o in objects for c in o.get("Constants", [])))
db.executemany("INSERT INTO english VALUES (?,?)",english.items())
for asset in assets:
    guid = UUID(bytes_le=asset[1][0]).hex
    bundle = content[asset.get(3,[0])[0]][9][0].decode().replace("\\","/")
    assert len(asset[4]) == len(asset[5]) == len(asset[6])
    db.executemany("INSERT INTO asset_entries VALUES (?,?,?,?,?)",
        ((guid,n.decode(),t,i,bundle) for n,t,i in zip(asset[4],asset[5],asset[6])))
for file in (source/"Gameplay.go.bin",source/"Localization/English.ini",lab/"client/bundles/metadata"):
    db.execute("INSERT INTO sources VALUES (?,?)",(file.relative_to(lab/"client").as_posix(),
        hashlib.sha256(file.read_bytes()).hexdigest()))
db.commit()
assert db.execute("pragma integrity_check").fetchone()[0]=="ok"
print({table:db.execute("select count(*) from "+table).fetchone()[0]
       for table in ("objects","constants","asset_entries","english")})
db.close()
dbfile.replace(output/"Battlerite-gameplay.sqlite")

kits = []
for obj in objects:
    values = constants(obj)
    if not (re.fullmatch(r"Characters\\[^\\]+",obj["Path"]) and "Ability1" in values
            and {"Released","Playable"}.issubset(obj.get("Tags",[]))):
        continue
    champion = summary(obj)
    champion["slots"] = {}
    for slot, target in values.items():
        if not re.fullmatch(r"Ability\d+|LimitBreakAbility",slot) or int(target) not in by_id:
            continue
        ability = by_id[int(target)]
        entry = summary(ability)
        params = constants(ability)
        entry["ability_values"] = {k:params[k] for k in ("CastTime","Cooldown","GlobalCooldown") if k in params}
        cast = by_id.get(int(params.get("CastObject",0)))
        if cast:
            entry["cast_object"] = summary(cast)
            entry["cast_object"]["values"] = {k:v for k,v in constants(cast).items() if k in ("Damage","Range","Speed")}
        champion["slots"][slot] = entry
    if champion["english_name"] and champion["slots"]:
        kits.append(champion)
kits.sort(key=lambda k:k["english_name"] or k["internal_name"])
(output/"Champion-abilities.json").write_text(json.dumps(kits,indent=2,ensure_ascii=False)+"\n",encoding="utf-8")
print("Kits:",len(kits),[k["english_name"] for k in kits])
