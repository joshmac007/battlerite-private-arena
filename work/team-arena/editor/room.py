import ipaddress
from pathlib import Path
import socket
import subprocess
import sys

root=Path(__file__).resolve().parent
if sys.argv[1]=="host":
    addresses=sorted({a[4][0] for a in socket.getaddrinfo(socket.gethostname(),None,socket.AF_INET)})
    print("This PC's IPv4 addresses: "+", ".join(addresses))
    host=input("Address for friends to reach on your LAN or private VPN [127.0.0.1 for this PC]: ").strip() or "127.0.0.1"
    ip=ipaddress.IPv4Address(host)
    if ip.is_unspecified or ip.is_multicast:
        raise ValueError("Choose one specific interface address")
    size=input("Players per team (1, 2 or 3) [1]: ").strip() or "1"
    if size not in ("1","2","3"): raise ValueError("Choose a team size from 1 to 3")
    out=root/"room-invite.json"
    raise SystemExit(subprocess.call([sys.executable,str(root/"multiplayer/host.py"),"--bind",host,
        "--team-size",size,"--invite",str(out),"--kit",str(root/"Vesper.json")]))
else:
    default=root/"room-invite.json"
    invite=input("Path to your friend's invitation [room-invite.json]: ").strip().strip('"')
    name=input("Player name: ").strip()
    if not (root/"client/arena-installed.json").is_file():
        raise SystemExit("Run Setup first to create this PC's modded game copy.")
    raise SystemExit(subprocess.call([sys.executable,str(root/"multiplayer/join.py"),"--invite",
        str(Path(invite).resolve() if invite else default),"--name",name]))
