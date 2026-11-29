"""Private arena roster. Each entry is an input slot, a cast and its host-side effects."""
from dataclasses import dataclass, replace
import json
from pathlib import Path

SLOTS = ("primary","secondary","travel","q","e","r","f","ex2","exe")
KEYS = ("1 / LMB","2 / RMB","Space","Q","E","R","F","3","4")

@dataclass(frozen=True)
class Spell:
    name: str
    kind: str
    cd: float
    reach: float = 0
    power: float = 0
    mark: bool = False
    shield: float = 0
    healing: float = 0
    slow: float = 0
    shove: float = 0
    description: str = ""
    windup: float = .24

VESPER = (
    Spell("Chime","bolt",.45,8,8,True,description="Aimed note. Hits grant Resonance."),
    Spell("Undertone","bolt",2.8,7,13,slow=1.7,description="A low note slows its target."),
    Spell("Echo Step","echo_dash",3.5,5.5,description="Dash and leave a recall anchor."),
    Spell("Backbeat","recall",0,power=12,mark=True,description="Return to the echo. Cross an enemy to damage and mark them."),
    Spell("Hush","ward",5,shield=16,description="Raise a three-second damage shield."),
    Spell("Canticle","mend",7,healing=12,description="Recover health without exceeding 100."),
    Spell("Death Knell","finish",0,9,36,description="Spend three Resonance to strike the opponent."),
    Spell("Discord","bolt",3.4,7,17,shove=1.8,description="EX Undertone. Knock the target back."),
    Spell("Sanctuary","ward",6,shield=22,healing=7,description="EX Hush. Restore health and raise a stronger shield."),
)
NACRE = (
    Spell("Glassfin","bolt",.5,7.5,7,True,description="A glass shard. Hits grant one Pearl."),
    Spell("Undertow","bolt",3,7,10,shove=-1.5,description="Hook an opponent and pull them closer."),
    Spell("Slipstream","dash",4,3.8,shield=5,description="Surge forward and gain a small shield."),
    Spell("Shellguard","ward",5,shield=18,description="Raise a three-second pearl shield."),
    Spell("Breaker","wave",3,3.8,12,True,shove=1.4,description="A close wave pushes the enemy away and grants a Pearl."),
    Spell("Rinse","cleanse",7,healing=11,description="Heal and clear a movement slow."),
    Spell("Spring Tide","finish",0,7,28,healing=12,description="Spend three Pearls to damage the enemy and recover health."),
    Spell("Riptide","bolt",4,8,14,slow=2,shove=-2.4,description="EX Undertow. Longer pull with a slowing undertow."),
    Spell("Sea Foam","wave",4,4.2,16,True,healing=7,description="EX Breaker. A wider wave heals its caster on contact."),
)
ROSTER={"vesper":dict(zip(SLOTS,VESPER)), "nacre":dict(zip(SLOTS,NACRE))}
RITES={
    "vesper":{
        "heavy_tongue":"Heavy Tongue — Chime deals 2 extra damage.",
        "long_memory":"Long Memory — Echo Step's anchor lasts 2 seconds longer.",
        "reverberation":"Reverberation — crossing an enemy with Backbeat grants 6 shield.",
        "silver_lining":"Silver Lining — Canticle restores 5 extra health.",
    },
    "nacre":{
        "barbed_glass":"Barbed Glass — Glassfin deals 2 extra damage.",
        "undercurrent":"Undercurrent — Undertow and Riptide pull an additional 0.9 units.",
        "thick_shell":"Thick Shell — Shellguard absorbs 6 extra damage.",
        "clear_water":"Clear Water — Rinse grants two seconds of 35% faster movement.",
    }
}

catalog=Path(__file__).resolve().parents[1]/"retail-roster.json"
if not catalog.is_file():
    catalog=Path(__file__).parent/"package/retail-roster.json"
RETAIL=json.loads(catalog.read_text(encoding="utf-8"))
for champion,profile in RETAIL.items():
    kit={}
    for slot,row in zip(SLOTS,profile["abilities"]):
        effect=row["effect"]
        kind={"freeze":"bolt","pull":"bolt","push":"bolt","melee":"bolt","drain":"bolt",
              "heal":"aid","evade":"dash"}.get(effect,effect)
        attack=kind in ("bolt","wave","finish")
        kit[slot]=Spell(row["name"],kind,row["cd"],min(2.7,row["reach"]) if effect=="melee" else row["reach"],
                        row["power"] if attack else 0,slot=="primary",
                        shield=15 if kind=="ward" else 0,healing=15 if kind=="aid" else 6 if effect=="drain" else 0,
                        slow=1.4 if effect=="freeze" else 0,shove={"pull":-1.8,"push":1.8}.get(effect,0),
                        windup=row["windup"],description={"bolt":"Aimed strike","aid":"Heal a teammate or yourself",
                        "dash":"Directional movement","ward":"Absorb damage","cleanse":"Clear movement slow",
                        "wave":"Area strike","finish":"Spend three marks on a finisher"}[kind])
    for slot,base in (("ex2","secondary"),("exe","e")):
        spell=kit[base]
        kit[slot]=replace(spell,name="EX "+spell.name,power=spell.power+5 if spell.power else 0,
                          healing=spell.healing+7 if spell.healing else 0,shield=spell.shield+7 if spell.shield else 0,
                          reach=spell.reach+1.4)
    ROSTER[champion]=kit
    RITES[champion]={"force":"Force — Primary hits deal 2 extra damage.","mobilize":"Mobilize — Travel recharges 20% sooner.",
                     "focus":"Focus — A regular hit grants 3 extra energy.","endurance":"Endurance — Start each round with 8 shield for 5 seconds."}

def loadout(champion, rites):
    if not isinstance(champion,str) or champion not in ROSTER:
        raise ValueError("Unknown champion")
    if not isinstance(rites,(tuple,list)) or len(rites)!=2 or not all(isinstance(r,str) and r in RITES[champion] for r in rites) or rites[0]==rites[1]:
        raise ValueError("Choose two distinct battlerites belonging to this champion")
    return tuple(rites)

def spells(champion, rites, tuning):
    kit=ROSTER[champion].copy()
    if champion=="vesper":
        kit["primary"]=replace(kit["primary"],power=tuning["ChimeDamage"],reach=tuning["ChimeRange"],cd=tuning["ChimeCooldown"])
        kit["travel"]=replace(kit["travel"],reach=tuning["StepDistance"],cd=tuning["StepCooldown"])
        kit["q"]=replace(kit["q"],power=tuning["RecallDamage"])
        kit["f"]=replace(kit["f"],power=tuning["KnellDamage"],reach=tuning["KnellRange"])
    if any(r in rites for r in ("heavy_tongue","barbed_glass","force")):
        kit["primary"]=replace(kit["primary"],power=kit["primary"].power+2)
    if "silver_lining" in rites:
        kit["r"]=replace(kit["r"],healing=kit["r"].healing+5)
    if "thick_shell" in rites:
        kit["q"]=replace(kit["q"],shield=kit["q"].shield+6)
    if "undercurrent" in rites:
        for slot in ("secondary","ex2"):
            kit[slot]=replace(kit[slot],shove=kit[slot].shove-.9)
    if "mobilize" in rites:
        kit["travel"]=replace(kit["travel"],cd=kit["travel"].cd*.8)
    return kit
