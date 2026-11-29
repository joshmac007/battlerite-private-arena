from pathlib import Path
from hashlib import sha256
from run_mixed import run
from verify_mixed import verify
from verify_defense import checks
base=Path("D:/Vesper Private Training/verification/arena-native")
host=Path("D:/Battlerite Private Team Arena/private/server/MixedArenaHost.exe")
assert sha256(host.read_bytes()).hexdigest()=="4f5e6e3cce4e1257838729b4475d21465ae7bc982b54467f6fd9ae3c9bf66ef0"
for seats in (6,4):
    roster="Illaoi,Bakko,Thorn,Bakko"+(",Thorn,Thorn" if seats==6 else "")
    result=run(seats,475,base/"mixed-test/final-installed-observer",host,False,False,"192.168.1.188",roster,False,seats==4,False)
    if seats==4:
        checks(result)
    else:
        for message in verify(result): print(message)
    print("PASS shipping match",seats,result,flush=True)
