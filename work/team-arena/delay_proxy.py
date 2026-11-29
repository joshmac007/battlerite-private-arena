"""QA-only bidirectional TCP proxy with repeatable delay and jitter."""
import argparse,asyncio,json,random,sys,time
from pathlib import Path

async def serve(root):
    raw=json.loads((root/'host-invite.json').read_text())
    connections=0
    async def peer(client,up):
        nonlocal connections
        connections+=1
        seed=connections
        downstream,back=await asyncio.open_connection(raw['host'],raw['port'])
        async def forward(reader,writer,rng):
            while data:=await reader.read(65536):
                await asyncio.sleep(rng.uniform(.035,.065))
                writer.write(data)
                await writer.drain()
        jobs=[asyncio.create_task(forward(client,back,random.Random(seed))),asyncio.create_task(forward(downstream,up,random.Random(300+seed)))]
        try:
            await asyncio.wait(jobs,return_when=asyncio.FIRST_COMPLETED)
        finally:
            for j in jobs:j.cancel()
            await asyncio.gather(*jobs,return_exceptions=True)
            up.close();back.close()
    server=await asyncio.start_server(peer,'127.0.0.1',0)
    (root/'delayed-invite.json').write_text(json.dumps(dict(raw,port=server.sockets[0].getsockname()[1])))
    async with server:
        while not (root/'stop-net').exists():await asyncio.sleep(.2)
    print('Delayed connections:',connections,flush=True)

asyncio.run(serve(Path(sys.argv[1])))
