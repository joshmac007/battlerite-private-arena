"""Launch a private loopback host and a Unity player, then close the host on exit."""
from pathlib import Path
import subprocess
import sys
import tempfile
import time

root=Path(__file__).resolve().parent
if not (root/"client/arena-installed.json").is_file():raise SystemExit("Run Setup first.")
size=int(input("Players per team [3]: ").strip() or "3")
delay=int(input("Simulated round-trip delay in milliseconds [100]: ").strip() or "100")
if size not in (1,2,3) or not 0<=delay<=500:raise SystemExit("Use team size 1–3 and delay 0–500.")
with tempfile.TemporaryDirectory(dir=root) as temp:
    room=Path(temp)/"room.json"
    stop=Path(temp)/"stop"
    host=subprocess.Popen([sys.executable,str(root/"multiplayer/host.py"),"--bind","127.0.0.1","--port","0",
                           "--team-size",str(size),"--bots",str(2*size-1),"--kit",str(root/"Vesper.json"),
                           "--invite",str(room),"--stop-file",str(stop)])
    try:
        deadline=time.monotonic()+12
        while not room.is_file():
            if host.poll() is not None or time.monotonic()>deadline:raise RuntimeError("Practice host failed to start")
            time.sleep(.1)
        result=subprocess.call([sys.executable,str(root/"multiplayer/join.py"),"--invite",str(room),
                                "--name","Player","--simulate-rtt",str(delay)])
    finally:
        stop.touch()
        host.wait(timeout=10)
    raise SystemExit(result)
