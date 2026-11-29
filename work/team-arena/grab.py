import ctypes as C,sys
from ctypes import wintypes as W
from PIL import ImageGrab
u=C.windll.user32; u.SetProcessDPIAware()
g=int(sys.argv[1]); h=u.GetForegroundWindow(); pid=W.DWORD();u.GetWindowThreadProcessId(h,C.byref(pid))
if pid.value!=g: raise SystemExit("Wrong foreground window")
r=W.RECT();u.GetClientRect(h,C.byref(r));p=W.POINT(0,0);u.ClientToScreen(h,C.byref(p))
ImageGrab.grab((p.x,p.y,p.x+r.right,p.y+r.bottom),all_screens=True).save(sys.argv[2])
