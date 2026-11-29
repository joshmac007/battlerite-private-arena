"""Capture one native match window and timestamp each capture against its client ticks."""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import ctypes
import argparse
import json
import re
import subprocess
import sys
import time
from ctypes import wintypes

root=Path(__file__).resolve().parents[1]/"native-retail"
u=ctypes.windll.user32
callback=ctypes.WINFUNCTYPE(wintypes.BOOL,wintypes.HWND,wintypes.LPARAM)

def game_window(pid):
    found=[]
    @callback
    def visit(hwnd,unused):
        owner=wintypes.DWORD()
        u.GetWindowThreadProcessId(hwnd,ctypes.byref(owner))
        if owner.value==pid and u.IsWindowVisible(hwnd):
            title=ctypes.create_unicode_buffer(256)
            u.GetWindowTextW(hwnd,title,256)
            if title.value=="Battlerite": found.append(hwnd)
        return True
    u.EnumWindows(visit,0)
    return found[0] if found else None

def capture_window(match, folder, client, hwnd, actor, duration, high_rate):
    folder.mkdir(parents=True,exist_ok=True)
    samples=client/"champion-positions.csv"
    progress=folder/"progress.txt"
    progress.unlink(missing_ok=True)
    rate=60 if high_rate else 30
    encoder=(["-c:v","h264_nvenc","-preset","p2","-rc","constqp","-qp","18"] if high_rate else
             ["-c:v","libx264","-threads","4","-preset","ultrafast","-tune","zerolatency","-crf","15"])
    vf=(f"gfxcapture=hwnd={hwnd}:capture_cursor=0:display_border=0:max_framerate={rate},"
        f"hwdownload,format=bgra,setpts=PTS-STARTPTS,fps={rate},scale=w='min(1720,iw)':h=-2,format=yuv420p")
    with (folder/"encoder.log").open("w") as err:
        capture=subprocess.Popen(["ffmpeg","-y","-hide_banner","-loglevel","warning","-stats_period","0.15",
              "-progress",str(progress),"-filter_complex",vf,*encoder,"-t",str(duration),str(folder/"native.mp4")],
              stderr=err,stdout=subprocess.DEVNULL,stdin=subprocess.PIPE)
        ticks=[]
        try:
            while match.poll() is None and capture.poll() is None:
                lines=samples.read_text().splitlines()
                valid=[line for line in lines[-8:] if re.fullmatch(fr"\d+,{actor},\d+,[^,]+,[^,]+",line)]
                pts=re.findall(r"out_time_us=(\d+)",progress.read_text(errors="ignore")) if progress.exists() else []
                if valid and pts:
                    pair=[int(valid[-1].split(",")[0]),int(pts[-1])/1e6]
                    if not ticks or ticks[-1][1]!=pair[1]:ticks.append(pair)
                time.sleep(.08)
        finally:
            if capture.poll() is None:
                try:
                    capture.stdin.write(b'q\n')
                    capture.stdin.flush()
                except BrokenPipeError:
                    pass
                try:
                    capture.wait(timeout=35)
                except subprocess.TimeoutExpired:
                    capture.kill()
                    capture.wait(timeout=10)
    if capture.returncode or not ticks:raise RuntimeError((folder/"encoder.log").read_text() or "No synchronized video frames")
    (folder/"sync.json").write_text(json.dumps({"client":str(client),"samples":ticks}))
    print(folder.name,client.name,"recorded",len(ticks),"clock samples",flush=True)


def record(mode,stage,installed,duration,catalog,extra=(),actor=200,both=False,high_rate=False):
    folder=stage/mode
    folder.mkdir(parents=True,exist_ok=True)
    with (folder/"match.log").open("w") as output:
        match=subprocess.Popen([sys.executable,str(root/"run_health_check.py"),"--installed",installed,
            "--evidence-dir",str(folder),"--check-"+mode]+(["--catalog"] if catalog else [])+list(extra),stdout=output,stderr=subprocess.STDOUT)
        seats={200,202} if both else {actor}
        try:
            while match.poll() is None:
                log=(folder/"match.log").read_text(errors="replace")
                pids=re.findall(r"Client (\d+) PID (\d+)",log)
                if len(pids)==2:
                    run=Path(log.splitlines()[0])
                    if mode.startswith("illaoi-") and not (run/"walk-start.txt").exists():
                        time.sleep(.10)
                        continue
                    windows={}
                    for seat,pid in pids:
                        client=run/("client-"+seat)
                        samples=client/"champion-positions.csv"
                        if not samples.is_file():continue
                        rows=samples.read_text().splitlines()
                        if len(rows)<2:continue
                        controlled=int(rows[1].split(",")[1])
                        hwnd=game_window(int(pid))
                        if hwnd and controlled in seats:windows[controlled]=(client,hwnd)
                    if set(windows)==seats:
                        with ThreadPoolExecutor(max_workers=len(seats)) as pool:
                            jobs=[pool.submit(capture_window,match,folder if i==actor else folder/"opposite-seat",
                                           client,hwnd,i,duration,high_rate) for i,(client,hwnd) in windows.items()]
                            for job in jobs:job.result()
                        if match.wait(timeout=125):raise RuntimeError((folder/"match.log").read_text()[-1200:])
                        return
                time.sleep(.12)
            raise RuntimeError("No window captured: "+(folder/"match.log").read_text()[-900:])
        finally:
            if match.poll() is None:match.wait(timeout=155)

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("modes",nargs="+")
    parser.add_argument("--installed",default="D:/Vesper Bellkeeper")
    parser.add_argument("--stage",type=Path,default=Path("D:/Vesper Private Training/verification/ability-film"))
    parser.add_argument("--duration",type=int,default=28)
    parser.add_argument("--catalog",action="store_true")
    parser.add_argument("--address")
    parser.add_argument("--join-install")
    parser.add_argument("--client-install")
    parser.add_argument("--simulate-friend-link", action="store_true")
    parser.add_argument("--simulate-both-links", action="store_true")
    parser.add_argument("--both-views", action="store_true")
    parser.add_argument("--high-rate", action="store_true",help="Use the local hardware encoder at 60 fps")
    parser.add_argument("--defender", action="store_true")
    parser.add_argument("--hide-labels", action="store_true")
    args=parser.parse_args()
    extra=[]
    if args.address: extra+=["--address",args.address]
    if args.join_install: extra+=["--join-install",args.join_install]
    if args.client_install: extra+=["--client-install",args.client_install]
    if args.simulate_friend_link: extra.append("--simulate-friend-link")
    if args.simulate_both_links: extra.append("--simulate-both-links")
    if args.hide_labels: extra.append("--hide-labels")
    for mode in args.modes:
        record(mode,args.stage,args.installed,args.duration,args.catalog,extra,202 if args.defender else 200,args.both_views,args.high_rate)
