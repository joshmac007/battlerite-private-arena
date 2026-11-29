"""Private arena host. One invitation is valid for the lifetime of this process."""
import argparse
import asyncio
import datetime
import hmac
import ipaddress
import json
from pathlib import Path
import secrets
import ssl
import tempfile

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.x509.oid import NameOID

from match import Match, unit
from roster import SLOTS
from bots import SparringPartners

PROTOCOL = 3


def tls_context(directory, address):
    key = ec.generate_private_key(ec.SECP256R1())
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME,"Private Battlerite Arena")])
    now = datetime.datetime.now(datetime.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(key.public_key())
            .serial_number(x509.random_serial_number()).not_valid_before(now-datetime.timedelta(minutes=5))
            .not_valid_after(now+datetime.timedelta(days=7))
            .add_extension(x509.SubjectAlternativeName([x509.IPAddress(address)]), critical=False)
            .sign(key,hashes.SHA256()))
    pem = cert.public_bytes(serialization.Encoding.PEM).decode("ascii")
    keyfile, certfile = directory/"key.pem", directory/"server.pem"
    keyfile.write_bytes(key.private_bytes(serialization.Encoding.PEM,serialization.PrivateFormat.PKCS8,
                                         serialization.NoEncryption()))
    certfile.write_text(pem,encoding="ascii")
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(certfile,keyfile)
    return context,pem


def packet(value):
    return (json.dumps(value,separators=(",",":"),allow_nan=False)+"\n").encode()


async def run(args):
    address = ipaddress.IPv4Address(args.bind)
    room_key = secrets.token_urlsafe(24)
    def record(event):
        print(json.dumps(event,separators=(",",":")),flush=True)
    game = Match(json.loads(args.kit.read_text(encoding="utf-8-sig")),record,args.team_size)
    if not 0<=args.bots<args.team_size*2:raise ValueError("Leave at least one seat for a player")
    bots=SparringPartners(args.bots)
    loop = asyncio.get_running_loop()
    async def peer(reader,writer):
        player = None
        try:
            async def read(timeout):
                raw = await asyncio.wait_for(reader.readline(),timeout)
                if not raw:
                    raise EOFError
                obj = json.loads(raw)
                if not isinstance(obj,dict):
                    raise ValueError("Expected a message")
                return obj
            hello = await read(5)
            if hello.get("version") != PROTOCOL or not hmac.compare_digest(str(hello.get("key","")),room_key):
                raise ValueError("Invalid invitation or protocol")
            name = hello.get("name")
            if not isinstance(name,str) or not name.strip() or len(name)>24 or not name.isprintable():
                raise ValueError("Invalid player name")
            player=game.join(name,hello.get("champion"),hello.get("rites"))
            bots.fill(game)
            joined_at=game.serial
            writer.write(packet({"seat":player.seat,"version":PROTOCOL}))
            await writer.drain()
            previous = loop.time()
            while True:
                cmd=await read(6)
                now=loop.time()
                # One request per simulation sample. Bound work from a peer sending excess input.
                if now-previous < .018:
                    await asyncio.sleep(.018-(now-previous))
                    now=loop.time()
                previous=now
                values=[cmd.get(k,0) for k in ("mx","mz","ax","az")]
                if any(type(v) not in (float,int) or not -1.001<=v<=1.001 for v in values):
                    raise ValueError("Invalid direction")
                after = cmd.get("after",0)
                if type(after) is not int or not 0<=after<=game.serial:
                    raise ValueError("Invalid receipt")
                if cmd.get("ready") is True and cmd.get("lobbyId")==game.lobby_id and not player.ready and game.phase=="lobby":
                    game.choose(player,cmd.get("champion"),cmd.get("rites"))
                if game.phase=="finished" and cmd.get("rematch") is True:
                    player.rematch=True
                player.move=unit(*values[:2])
                player.input_at=now
                action=cmd.get("cast","")
                if action:
                    if action not in SLOTS:
                        raise ValueError("Unknown ability")
                    game.request_cast(player,action,values[2:],now)
                writer.write(packet(game.snapshot(player.seat,max(after,joined_at),now)))
                await asyncio.wait_for(writer.drain(),3)
        except (ValueError,TypeError,UnicodeError,TimeoutError,EOFError,ConnectionError,OSError) as exc:
            if player is None:
                try:
                    writer.write(packet({"error":str(exc)[:96]}))
                    await asyncio.wait_for(writer.drain(),1)
                except (OSError,TimeoutError):
                    pass
        finally:
            if player is not None:
                game.leave(player)
            writer.close()
    with tempfile.TemporaryDirectory() as temp:
        context,cert=tls_context(Path(temp),address)
        server=await asyncio.start_server(peer,str(address),args.port,ssl=context,limit=2048,ssl_handshake_timeout=5)
        port=server.sockets[0].getsockname()[1]
        invite=dict(version=PROTOCOL,host=str(address),port=port,certificate=cert,key=room_key)
        args.invite.parent.mkdir(parents=True,exist_ok=True)
        args.invite.write_text(json.dumps(invite,indent=2)+"\n",encoding="utf-8")
        print(f"Listening on {address}:{port}. Invitation saved to {args.invite}",flush=True)
        async with server:
            previous=loop.time()
            while not args.stop_file or not args.stop_file.exists():
                await asyncio.sleep(.035)
                now=loop.time()
                bots.tick(game,now)
                game.tick(now,now-previous)
                previous=now


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--bind",default="127.0.0.1")
    parser.add_argument("--port",type=int,default=25495)
    parser.add_argument("--team-size",type=int,choices=(1,2,3),default=1)
    parser.add_argument("--bots",type=int,default=0)
    parser.add_argument("--invite",type=Path,required=True)
    parser.add_argument("--kit",type=Path,required=True)
    parser.add_argument("--stop-file",type=Path)
    try:
        asyncio.run(run(parser.parse_args()))
    except KeyboardInterrupt:
        pass
