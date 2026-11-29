from pathlib import Path
import ctypes as c
from ctypes import wintypes as w
import sys
from PIL import Image
u,g=c.windll.user32,c.windll.gdi32
u.SetProcessDPIAware()
h=int(sys.argv[1]); r=w.RECT()
assert u.GetClientRect(h,c.byref(r))
width,height=r.right,r.bottom
dc=u.GetDC(h); mem=g.CreateCompatibleDC(dc); bmp=g.CreateCompatibleBitmap(dc,width,height)
old=g.SelectObject(mem,bmp)
try:
 assert u.PrintWindow(h,mem,3)
 header=(c.c_uint32*10)(40,width,height,1|(32<<16),0,0,0,0,0,0)
 data=c.create_string_buffer(width*height*4)
 assert g.GetDIBits(mem,bmp,0,height,data,c.byref(header),0)
 img=Image.frombytes('RGB',(width,height),data.raw,'raw','BGRX',0,-1)
 if img.getextrema()[0][1]<30:raise ValueError('Empty capture')
 img.save(sys.argv[2])
finally:
 g.SelectObject(mem,old);g.DeleteObject(bmp);g.DeleteDC(mem);u.ReleaseDC(h,dc)
