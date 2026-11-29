"""Build a searchable index of original champion casts and known equipped rites."""
import argparse
import json
from pathlib import Path
import sqlite3
import tempfile


def read(directory, name):
    return json.loads((directory/name).read_bytes())


def build(directory, output):
    definitions=read(directory, "Battlerite retail roster inventory.json")
    with tempfile.TemporaryDirectory(dir=output.parent) as temporary:
        pending=Path(temporary)/"casts.sqlite"
        db=sqlite3.connect(pending)
        try:
            db.executescript("""
                CREATE TABLE abilities (champion_id INTEGER, champion TEXT, ability_id INTEGER,
                    ability TEXT, definition_kind TEXT, PRIMARY KEY(champion_id, ability_id));
                CREATE TABLE battlerites (champion_id INTEGER, rite_id INTEGER, rite TEXT,
                    PRIMARY KEY(champion_id, rite_id));
                CREATE TABLE sightings (id INTEGER PRIMARY KEY, gameplay_version INTEGER,
                    champion_id INTEGER, ability_id INTEGER, recording TEXT, map TEXT,
                    actor INTEGER, generation INTEGER, tick INTEGER, event TEXT, loadout TEXT,
                    UNIQUE(gameplay_version, champion_id, ability_id, recording, actor, generation, tick, event));
                CREATE TABLE equipped (sighting_id INTEGER, rite_id INTEGER, PRIMARY KEY(sighting_id, rite_id));
                CREATE INDEX find_cast ON sightings(gameplay_version, champion_id, ability_id, loadout);
                CREATE INDEX find_rite ON equipped(rite_id, sighting_id);
                CREATE VIEW casts AS SELECT a.champion, a.ability, a.definition_kind, s.*
                    FROM sightings s JOIN abilities a USING(champion_id, ability_id);
            """)
            for champion in definitions["champions"]:
                cid=champion["id"]
                db.executemany("INSERT INTO battlerites VALUES (?,?,?)",
                               [(cid,r["id"],r["name"]) for r in champion["battlerites"]])
                for group in ("abilities","additionalAbilityDefinitions"):
                    db.executemany("INSERT INTO abilities VALUES (?,?,?,?,?)",
                                   [(cid,champion["name"],a["id"],a["name"],group) for a in champion[group]])

            def sighting(version,cid,ability,recording,map_id,owner,tick,event,rites):
                # NULL is unknown. An empty, recorded loadout is [].
                loadout=None if rites is None else json.dumps(sorted(rites),separators=(",",":"))
                row=db.execute("INSERT INTO sightings VALUES (NULL,?,?,?,?,?,?,?,?,?,?)",
                               (version,cid,ability,recording,map_id,*owner,tick,event,loadout))
                db.executemany("INSERT INTO equipped VALUES (?,?)",
                               [(row.lastrowid,rite) for rite in set(rites or [])])

            for filename in ("Battlerite roster parity ledger.json","Battlerite - alternate ability evidence.json"):
                for c in read(directory,filename)["champions"]:
                    for a in c["abilities"]:
                        for e in a["originalCastFlags"]:
                            sighting(e["gameplayVersion"],c["id"],a["id"],e["recording"],e["map"],e["owner"],
                                     e["tick"],"sampled cast flag",e["equippedBattlerites"])
            for filename in ("Bakko Shield Dash - original recording index.json",
                             "Bakko Raging Ram - original recording index.json"):
                for r in read(directory,filename):
                    for e in r.get("releases",[]):
                        if e["owner"] is not None:
                            sighting(r["gameplayVersion"],1422481252,r["abilityId"],r["recording"],r["map"],e["owner"],
                                     e["tick"],"travel release",e["equippedBattlerites"])
            for filename in ("Bakko leaps - original recording index.json",
                             "Bakko Heroic Charge - original recording index.json"):
                for r in read(directory,filename):
                    for cast in r["casts"]:
                        if cast["owner"] is not None:
                            sighting(r["gameplayVersion"],1422481252,cast["ability"],r["recording"],r["map"],
                                     cast["owner"],cast["release"],"travel release",cast["equippedBattlerites"])
            for report in sorted(directory.glob("Battlerite - v* attributed original releases.json")):
                for r in read(directory,report.name)["recordings"]:
                    # A single ability can create several objects in one tick.
                    # The detailed report retains every object identity.
                    seen=set()
                    for e in r["releases"]:
                        key=(tuple(e["owner"]),e["ability"],e["tick"])
                        if key in seen:continue
                        seen.add(key)
                        sighting(r["gameplayVersion"],e["champion"],e["ability"],r["recording"],r["map"],
                                 e["owner"],e["tick"],"attributed cast object",e["equippedBattlerites"])
            if db.execute("SELECT count(*) FROM sightings").fetchone()!=db.execute("SELECT count(*) FROM casts").fetchone():
                raise ValueError("Observed ability missing from definitions")
            db.commit()
        finally:
            db.close()
        pending.replace(output)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,help="Directory containing the retail inventory and evidence ledgers.")
    parser.add_argument("output",type=Path)
    args=parser.parse_args()
    build(args.directory,args.output)
