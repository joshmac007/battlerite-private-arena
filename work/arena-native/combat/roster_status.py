"""Summarize the retail ability ledgers and tested rosters for a private Arena release."""
import argparse
import json
from pathlib import Path


def build(primary,alternate,matches):
    hashes={m["zipSha256"] for m in matches}
    sizes={len(m["clients"]) for m in matches if m["completeMatch"]}
    if len(hashes)!=1 or sizes!={4,6}:raise ValueError("Expected 2v2 and 3v3 evidence from the same release")
    guests={seat.split("+")[0] for m in matches for seat in m["roster"][1:]}
    other={c["id"]:c for c in alternate["champions"]}
    if set(other)!={c["id"] for c in primary["champions"]}:raise ValueError("Roster ledgers disagree")
    complete_count=sum(bool(c["wholeKitVerified"] and other[c["id"]]["wholeKitVerified"]) for c in primary["champions"])
    lines=["# Battlerite private Arena roster", "",
           f"{complete_count} of {len(other)} original champion kits have verified 1:1 parity on Steam build 25058153, gameplay v410. The host plays custom Illaoi. The guest column identifies the original champions used in the verified private 2v2 and 3v3 matches.", "",
           "The ability counts include tested development changes. The ZIP hash identifies the release used for the guest and match checks. Primary includes base, chain and EX definitions. Alternate includes conditional and mode-specific definitions. Each count reflects abilities with evidence for some private behavior.", "",
           "| Champion | Tested as guest | Primary with private evidence | Alternate with private evidence | Primary observed in original v410 matches | Whole kit verified |",
           "| --- | --- | ---: | ---: | ---: | --- |"]
    for champ in primary["champions"]:
        extra=other[champ["id"]]
        a,b=champ["abilities"],extra["abilities"]
        def private(rows):
            return sum(x["reproducedPrivately"] in ("partial",True) or x["matchedAgainstRetail"] is True for x in rows)
        observed=sum(410 in x.get("originalMatchVersions",[]) for x in a)
        complete=champ["wholeKitVerified"] and extra["wholeKitVerified"]
        name=champ["champion"]
        lines.append(f"| {name} | {'Yes' if name in guests else '—'} | {private(a)}/{len(a)} | {private(b)}/{len(b)} | {observed}/{len(a)} | {'Yes' if complete else 'Pending'} |")
    lines.extend(["",f"Release ZIP SHA-256 `{next(iter(hashes))}`."])
    return "\n".join(lines)+"\n"


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ("primary","alternate","output"):p.add_argument(key,type=Path)
    p.add_argument("matches",type=Path,nargs="+")
    a=p.parse_args()
    read=lambda f:json.loads(f.read_bytes())
    a.output.write_text(build(read(a.primary),read(a.alternate),[read(f) for f in a.matches]),encoding="utf8")
