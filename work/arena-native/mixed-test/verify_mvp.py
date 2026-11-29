import argparse
import hashlib
from pathlib import Path
import re

from PIL import Image
from verify_mixed import require, verify


def checks(run,host):
    require(hashlib.sha256(host.read_bytes()).hexdigest()=="b3f43a5a8e36676ec13b7c32edf622cff3bafe3e2ce9f7d4a1bc5547186f3342","Wrong release binary")
    for line in verify(run):
        print(line)
    photograph_dirs=[p for p in run.glob("client-*") if (p/"mvp-round-1-84.png").exists()]
    require(len(photograph_dirs)==1,"Missing/ambiguous scored-round spectator capture")
    camera=photograph_dirs[0]
    print("MVP captures",camera)
    for rnd in (1,2,3):
        pics=sorted(camera.glob(f"mvp-round-{rnd}-*.png"))
        require(len(pics)>=4,f"Missing cinematic capture series for round {rnd}")
        for p in pics:
            with Image.open(p) as im:
                im.verify()
    require(len(list(camera.glob("mvp-finish-*.png")))>=1,"Missing post-match camera capture")
    for file in sorted(run.glob("client-*/client.log")):
        log=file.read_text(errors="replace")
        failures=[s for s in log.splitlines() if re.search(r"exception.*MvpCharacterModel|MvpCharacterModel.*Exception",s,re.I)]
        print(f"{file.parent.name}: {len(failures)} MVP exceptions")
        require(not failures,f"{file.parent.name} still has MVP exceptions")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("run",type=Path)
    parser.add_argument("host",type=Path)
    args=parser.parse_args()
    checks(args.run,args.host)
