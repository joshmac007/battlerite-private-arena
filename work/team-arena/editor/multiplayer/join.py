"""Bridge a network-isolated Unity player to one explicitly selected private host."""
import argparse
from collections import deque
import json
from pathlib import Path
import socket
import ssl
import sys
import threading
import time
import uuid

lab=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(lab))
from offline_trial import ArenaLoadTimeout,run
from roster import ROSTER, RITES, loadout


def relay(invite_path, name, champion, rites, session, done, delay_ms):
    invite=json.loads(invite_path.read_text(encoding="utf-8-sig"))
    if invite["version"]!=3:
        raise ValueError("Incompatible invitation")
    context=ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.minimum_version=ssl.TLSVersion.TLSv1_2
    context.load_verify_locations(cadata=invite["certificate"])
    host=invite["host"]
    with (socket.create_connection((host,invite["port"]),timeout=5) as raw,
          context.wrap_socket(raw,server_hostname=host) as sock, sock.makefile("rb") as responses):
        def exchange(data):
            if delay_ms:done.wait(delay_ms/2000)
            sock.sendall((json.dumps(data,separators=(",",":"))+"\n").encode())
            line=responses.readline(96*1024)
            if not line or not line.endswith(b"\n"):
                raise ConnectionError("Host closed the room")
            result=json.loads(line)
            if delay_ms:done.wait(delay_ms/2000)
            if "error" in result:
                raise ValueError(result["error"])
            return result
        greeting=exchange(dict(version=3,key=invite["key"],name=name,champion=champion,rites=rites))
        print(f"Joined private arena in seat {greeting['seat']+1}",flush=True)
        with (session/"controls.ndjson").open("rb") as inputs:
            pending=deque()
            state=dict(ready=False,mx=0,mz=0,ax=0,az=0,after=0,champion=champion,rites=rites,rematch=False,lobbyId=0)
            partial=b""
            last_input=time.monotonic()
            while not done.is_set():
                start=time.monotonic()
                partial+=inputs.read(32768)
                lines=partial.split(b"\n")
                partial=lines.pop()
                for line in lines:
                    item=json.loads(line)
                    last_input=start
                    for k in state:
                        state[k]=item[k]
                    if item["cast"]:
                        pending.append((item["cast"],item["ax"],item["az"]))
                msg=dict(state)
                if start-last_input>.35:
                    msg.update(mx=0,mz=0)
                if pending:
                    msg["cast"],msg["ax"],msg["az"]=pending.popleft()
                sent=time.monotonic()
                result=exchange(msg)
                result["ping"]=round((time.monotonic()-sent)*1000)
                tmp=session/"state.pending"
                tmp.write_text(json.dumps(result,separators=(",",":")),encoding="utf-8")
                try:
                    tmp.replace(session/"state.json")
                except PermissionError:
                    # Legacy Unity Mono may briefly open the current frame without delete sharing.
                    # Keep that frame visible. Events are resent until Unity acknowledges them.
                    pass
                done.wait(max(0,.035-(time.monotonic()-start)))


def join(invite,name,champion,rites,delay_ms=0):
    try:
        join_once(invite,name,champion,rites,delay_ms)
    except ArenaLoadTimeout as exc:
        print(str(exc)+" Retrying with a fresh game process.",flush=True)
        time.sleep(.5)
        join_once(invite,name,champion,rites,delay_ms)


def join_once(invite,name,champion,rites,delay_ms):
    rites=loadout(champion,rites)
    session=lab/"multiplayer-runs"/uuid.uuid4().hex
    session.mkdir(parents=True)
    (session/"controls.ndjson").touch()
    (session/"arena-mode").touch()
    options=[dict(id=c,name=c.replace("_"," ").title(),rites=list(RITES[c]),details=list(RITES[c].values()),
                  abilities=[s.name for s in kit.values()]) for c,kit in ROSTER.items()]
    (session/"selection.json").write_text(json.dumps(dict(champions=options,initial=champion,rites=rites)),encoding="utf-8")
    done=threading.Event()
    errors=[]
    def network():
        try:
            relay(invite,name,champion,rites,session,done,delay_ms)
        except (OSError,ValueError,KeyError) as e:
            errors.append(str(e))
            (session/"error.txt").write_text(str(e),encoding="utf-8")
            print("Arena connection ended:",e,flush=True)
    worker=threading.Thread(target=network,daemon=True)
    worker.start()
    try:
        deadline=time.monotonic()+10
        while not (session/"state.json").exists():
            if errors or time.monotonic()>deadline:
                raise RuntimeError(errors[0] if errors else "Host did not answer")
            time.sleep(.05)
        run(arena=session)
    finally:
        done.set()
        worker.join(6)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--invite",required=True,type=Path)
    parser.add_argument("--name",required=True)
    parser.add_argument("--champion",choices=tuple(ROSTER),default="vesper")
    parser.add_argument("--rites",nargs=2)
    parser.add_argument("--simulate-rtt",type=int,choices=range(0,501),metavar="0..500",default=0)
    args=parser.parse_args()
    join(args.invite,args.name,args.champion,args.rites or list(RITES[args.champion])[:2],args.simulate_rtt)
