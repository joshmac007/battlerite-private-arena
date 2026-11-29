import argparse
import datetime
import re
import subprocess
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'vesper-art'))
from record_matches import game_window

parser = argparse.ArgumentParser()
parser.add_argument('folder', type=Path)
parser.add_argument('pid', type=int)
parser.add_argument('start', type=int)
parser.add_argument('seconds', type=int)
args = parser.parse_args()
deadline = time.monotonic() + 175
clock = args.folder / 'clock.txt'
while time.monotonic() < deadline:
    rows = re.findall(r'^(\d+) (\S+) (\d+)$', clock.read_text(errors='ignore') if clock.exists() else '', re.M)
    if rows and int(rows[-1][0]) >= args.start and game_window(args.pid):
        break
    time.sleep(.22)
else:
    raise RuntimeError('No connected recorded game and capture window in time')

handle = game_window(args.pid)
print('Starting capture at replay clock',rows[-1],flush=True)
(args.folder/'capture-clock.txt').write_text(f'{rows[-1]} {datetime.datetime.now(datetime.timezone.utc).isoformat()}')
vf = (f'gfxcapture=hwnd={handle}:capture_cursor=0:display_border=0:max_framerate=30,'
      "hwdownload,format=bgra,setpts=PTS-STARTPTS,fps=30,scale=w='min(1720,iw)':h=-2,format=yuv420p")
subprocess.run(['ffmpeg','-hide_banner','-loglevel','error','-y','-filter_complex',vf,
                '-c:v','h264_nvenc','-preset','p2','-rc','constqp','-qp','19','-t',str(args.seconds),
                str(args.folder/'stock-combat.mp4')],check=True, timeout=args.seconds+60)
