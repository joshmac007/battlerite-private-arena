"""Launch one local reference session from the verified recording on this PC."""
from pathlib import Path
import subprocess
import time
import uuid

root = Path(__file__).resolve().parent
server = root.parent / "training-lab/skynet/Battlerite Server Emulator/bin/Debug/TrainingReferenceHost.exe"
client = root / "client/Battlerite.exe"
replay = root / "qa-client/Battlerite/ClientReplays/261126-032744.clientreplay"
running = subprocess.check_output(["tasklist", "/fi", "imagename eq Battlerite.exe", "/fo", "csv", "/nh"],
                                  encoding="mbcs", errors="replace", creationflags=subprocess.CREATE_NO_WINDOW)
if '"battlerite.exe"' in running.lower():
    raise SystemExit("Close the running Battlerite window before opening the local Training reference.")
run = root / ("loopback-" + uuid.uuid4().hex)
run.mkdir()
with (run / "host.log").open("wb") as out, (run / "host.err").open("wb") as err:
    host = subprocess.Popen([str(server), str(replay)], cwd=server.parent, stdout=out, stderr=err,
                            creationflags=subprocess.CREATE_NO_WINDOW)
try:
    timeout = time.monotonic() + 12
    while b"Waiting on loopback" not in (run / "host.log").read_bytes():
        if host.poll() is not None or time.monotonic() >= timeout:
            raise RuntimeError("The reference host could not start. Details in " + str(run / "host.err"))
        time.sleep(.2)
    game = subprocess.Popen([str(client), "-autoConn", "-gameIp", "127.0.0.1", "-gamePort", "54322",
                             "-logFile", str(run / "client.log")], cwd=client.parent)
    print("Retail client", game.pid, "logs in", run)
except BaseException:
    if host.poll() is None:
        host.terminate()
    raise
