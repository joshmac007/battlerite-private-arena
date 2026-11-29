"""Play a local 2v2 with one human client and three simulated players."""
import argparse
import shutil
import socket
import subprocess
import time
import uuid
from pathlib import Path

from build_observer import OUTPUT, link_dir


def prepare_client(image, data, dest):
    dest.mkdir()
    shutil.copytree(data, dest / "Battlerite", ignore=shutil.ignore_patterns("cache", "ClientReplays"))
    for item in image.iterdir():
        if item.name == "Battlerite":
            continue
        if item.is_dir():
            link_dir(dest / item.name, item)
        else:
            shutil.copy2(item, dest / item.name)


def wait_for(log, marker, processes):
    deadline = time.monotonic() + 90
    while marker not in log.read_text(errors="replace"):
        if any(p.poll() is not None for p in processes) or time.monotonic() >= deadline:
            raise RuntimeError(f"Could not reach {marker!r}. See {log.parent}")
        time.sleep(.2)


def run(champion):
    lab = OUTPUT.parent
    observer = lab / "flash-freeze-observer"
    host = lab / "flash-freeze-host/MixedArenaHost.exe"
    source = Path((observer / "source-root.txt").read_text().strip())
    stock = Path("D:/Steam/steamapps/common/Battlerite")
    seat = "Alysia+CrystallineLattice+FigureSkating+Snowstorm+ArcticCloak" if champion == "Alysia" else champion
    session = OUTPUT / ("play-" + uuid.uuid4().hex[:8])
    session.mkdir()
    print(session, flush=True)
    clients = [session / ("human" if i == 0 else f"bot-{i}") for i in range(4)]
    for i, dest in enumerate(clients):
        prepare_client(source if i == 0 else observer / "owner-client", source / "Battlerite", dest)
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind(("127.0.0.1", 0))
        port = str(sock.getsockname()[1])
    log = session / "host.log"
    processes = []
    try:
        with log.open("w") as out, (session / "host.err").open("w") as err:
            server = subprocess.Popen([str(host), str(source), str(stock), "--local-opening", "4",
                "127.0.0.1", port, f"{seat},Bakko,Thorn,Ashka"], cwd=host.parent,
                stdout=out, stderr=err, creationflags=subprocess.CREATE_NO_WINDOW)
            processes.append(server)
            wait_for(log, "Waiting for 4 private clients", processes)
            for i, dest in enumerate(clients):
                args = [str(dest / "Battlerite.exe"), "-autoConn", "-gameIp", "127.0.0.1", "-gamePort", port,
                    "-gamedatapath", str(dest / "Battlerite"), "-vesperTrainingProfile", "-logFile", str(dest / "client.log")]
                if i:
                    args.extend(["-mixedSeats", "4", "-profileTrainingWire", "-wireResultDir", str(dest), "-batchmode", "-nographics"])
                else:
                    args.extend(["-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900"])
                player = subprocess.Popen(args, cwd=dest, creationflags=subprocess.CREATE_NO_WINDOW)
                processes.append(player)
                wait_for(log, f"Seat {i+1}/4 joined", processes)
            human = processes[1]
            while human.poll() is None and server.poll() is None:
                time.sleep(1)
            if human.poll() is None and server.returncode == 0:
                human.wait()
    finally:
        for p in reversed(processes):
            if p.poll() is None:
                p.terminate()
        for p in processes:
            p.wait()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("champion", choices=["Alysia", "Illaoi", "Thorn", "Bakko"], default="Alysia", nargs="?")
    run(parser.parse_args().champion)
