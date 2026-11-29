"""Build original tide-priestess geometry, pose clips and a portrait from the same rig.

Run with Blender 4.2 in background mode. Model source is in engine coordinates: Y up, +Z forward.
"""
from pathlib import Path
import math, struct, sys
import bpy
from mathutils import Vector, Quaternion, Matrix

base=Path(__file__).resolve().parent
dest=Path(sys.argv[sys.argv.index("--")+1]).resolve() if "--" in sys.argv and len(sys.argv)>sys.argv.index("--")+1 else base.parent/"native-retail/qa-client/VesperArt/illaoi"
dest.mkdir(parents=True,exist_ok=True)
pi=math.pi
def vec(v):return Vector(v)
palette={
    "Skin umber":"764633","Skin lit":"985F46","Skin shadow":"52363A","Lip terracotta":"9E584C","Braid highlight":"432A27",
    "Black brown hair":"261B1C","Tide ink":"254B42","Linen":"DEC99B",
    "Crimson wrap":"9B312C","Purple weave":"6F3040","Deep indigo":"203C36",
    "Oxide jade":"164C40","Verdigris":"6B9B68","Brass aged":"96602B",
    "Gold edge":"DEA94E","Lumen seafoam":"13DE50","Obsidian":"193339",
}
bones=[];bi={};world={};geometry={}
def bone(name,parent,pos):
    bi[name]=len(bones);world[name]=vec(pos);bones.append((name,parent,vec(pos)-(world[parent] if parent else vec((0,0,0)))))
bone("Root",None,(0,0,0));bone("Hips","Root",(0,.86,0));bone("Chest","Hips",(0,1.37,0))
bone("Head","Chest",(0,1.88,.025));bone("Braids","Head",(0,2.02,-.16))
for side,s in (("R",1),("L",-1)):
    bone("Thigh."+side,"Hips",(.22*s,.93,0));bone("Shin."+side,"Thigh."+side,(.29*s,.52,.035))
    bone("Foot."+side,"Shin."+side,(.31*s,.16,.025))
    bone("Upper."+side,"Chest",(.42*s,1.68,.005));bone("Fore."+side,"Upper."+side,(.61*s,1.35,.04))
    bone("Hand."+side,"Fore."+side,(.69*s,1.10,.17))
bone("Idol","Hand.R",(.79,.95,.14));bone("Sash","Hips",(-.12,.87,-.14))

def surface(b,m,vs,fs):
    data=geometry.setdefault((b,m),[[],[]]);start=len(data[0]);data[0].extend(vec(v) for v in vs)
    data[1].extend(tuple(start+i for i in f) for f in fs)
def rings(b,m,rows,n=16):
    vs=[];fs=[]
    for x,y,z,rx,rz in rows:
        for i in range(n):
            a=2*pi*i/n;vs.append((x+rx*math.cos(a),y,z+rz*math.sin(a)))
    for j in range(len(rows)-1):
        for i in range(n):
            a=j*n+i;c=j*n+(i+1)%n;fs.extend([(a,a+n,c),(c,a+n,c+n)])
    for i in range(1,n-1):fs.extend([(0,i,i+1),((len(rows)-1)*n,(len(rows)-1)*n+i+1,(len(rows)-1)*n+i)])
    surface(b,m,vs,fs)
def ell(b,m,p,r,n=16,k=9):
    rows=[]
    for j in range(k+1):
        a=-pi/2+pi*j/k;s=max(.016,math.cos(a))
        rows.append((p[0],p[1]+r[1]*math.sin(a),p[2],r[0]*s,r[2]*s))
    rings(b,m,rows,n)
def tube(b,m,pts,rads,n=9):
    pts=[vec(p) for p in pts];vs=[];fs=[]
    for j,p in enumerate(pts):
        axis=(pts[min(j+1,len(pts)-1)]-pts[max(j-1,0)]).normalized()
        u=axis.cross(vec((0,0,1)) if abs(axis.z)<.91 else vec((0,1,0))).normalized()
        v=axis.cross(u).normalized()
        for i in range(n):
            a=2*pi*i/n;vs.append(p+rads[j]*(math.cos(a)*u+math.sin(a)*v))
    for j in range(len(pts)-1):
        for i in range(n):
            a=j*n+i;c=j*n+(i+1)%n;fs.extend([(a,c,a+n),(c,c+n,a+n)])
    for i in range(1,n-1):fs.extend([(0,i+1,i),((len(pts)-1)*n,(len(pts)-1)*n+i,(len(pts)-1)*n+i+1)])
    surface(b,m,vs,fs)
def line(b,m,pts,r=.024):tube(b,m,pts,[r]*len(pts),8)
def band(b,m,p,rx,rz,w):
    x,y,z=p;rings(b,m,[(x,y-w,z,rx,rz),(x,y+w,z,rx,rz)],20)

# Curved rows give the fitted armor and cloth their own silhouette. The central
# ridge follows the chest and throws a small highlight down the long panels.
def front_surface(b,mat,points,triangles):
    faces=[]
    for a,c,d in triangles:
        n=(vec(points[c])-vec(points[a])).cross(vec(points[d])-vec(points[a]))
        faces.append((a,c,d) if n.z>=0 else (a,d,c))
    surface(b,mat,points,faces)

def drape(b,mat,rows):
    vs=[];fs=[]
    for a,c in rows:
        a,c=vec(a),vec(c)
        vs.extend([a,(a+c)*.5+vec((0,0,.014)),c])
    for j in range(len(rows)-1):
        for col in range(2):
            a=j*3+col
            fs.extend([(a,a+3,a+1),(a+1,a+3,a+4)])
    surface(b,mat,vs,fs)
    surface(b,mat,[p-vec((0,0,.011)) for p in vs],[tuple(reversed(f)) for f in fs])

def front_of(rows,x,y):
    if y<=rows[0][1]: row=rows[0]
    elif y>=rows[-1][1]: row=rows[-1]
    else:
        for a,c in zip(rows,rows[1:]):
            if a[1]<=y<=c[1]:
                q=(y-a[1])/(c[1]-a[1])
                row=[v+(w-v)*q for v,w in zip(a,c)]
                break
    return row[2]+row[4]*math.sqrt(max(.025,1-((x-row[0])/row[3])**2))

def skin_mark(b,rows,coords,width,depth=None):
    vertices=[];faces=[]
    samples=[]
    for a,c in zip(coords,coords[1:]):
        for j in range(4):
            samples.append(tuple(v+(w-v)*j/4 for v,w in zip(a,c)))
    samples.append(coords[-1])
    for j,(x,y) in enumerate(samples):
        px,py=samples[max(0,j-1)];qx,qy=samples[min(j+1,len(samples)-1)]
        length=math.hypot(qx-px,qy-py)
        for side in (-1,0,1):
            xx=x-side*(qy-py)*width/length; yy=y+side*(qx-px)*width/length
            vertices.append((xx,yy,(depth(xx,yy) if depth else front_of(rows,xx,yy))+.004))
    for j in range(len(samples)-1):
        for side in (0,1):
            k=j*3+side;faces.extend([(k,k+1,k+4),(k,k+4,k+3)])
    front_surface(b,"Tide ink",vertices,faces)

def cuirass(b,mat,rows):
    vs=[];fs=[];n=11
    for a,c in rows:
        for j in range(n):
            u=j/(n-1);x=a[0]*(1-u)+c[0]*u;y=a[1]*(1-u)+c[1]*u
            z=front_of(torso,x,y)+.015+.021*math.sin(pi*u)
            vs.append((x,y,z))
    for row in range(len(rows)-1):
        for j in range(n-1):
            k=row*n+j;fs.extend([(k,k+n,k+1),(k+1,k+n,k+n+1)])
    front_surface(b,mat,vs,fs)
def relief(b,mat,points,depth=.018):
    # Closed, subtly convex chased plate with a bevel around its outline.
    ps=[vec(p) for p in points];mid=sum(ps,vec((0,0,0)))/len(ps)
    if (ps[1]-ps[0]).cross(ps[2]-ps[1]).z<0: ps.reverse()
    front=[mid+(p-mid)*.83+vec((0,0,depth)) for p in ps]
    vs=ps+front+[mid+vec((0,0,depth*1.18))];n=len(ps);faces=[]
    for i in range(n):
        j=(i+1)%n
        faces.extend([(i,j,n+i),(j,n+j,n+i),(n+i,n+j,2*n)])
    surface(b,mat,vs,faces)

# Bare shoulders and trapezius above a fitted, green cuirass. Both are visible
# from the overhead camera; the red undercloth shows beneath the side panels.
torso=[(0,1.08,0,.29,.205),(0,1.26,0,.345,.23),(0,1.48,0,.431,.258),(0,1.64,-.015,.472,.245),(0,1.72,-.005,.423,.20),(0,1.78,.0,.28,.155),(0,1.825,.012,.138,.125)]
rings("Chest","Skin umber",torso,28)
rings("Chest","Crimson wrap",[(0,1.07,0,.294,.213),(0,1.22,0,.352,.24),(0,1.46,0,.43,.255),(0,1.59,-.01,.45,.24)],24)
for s in (-1,1):
    cuirass("Chest","Oxide jade",[
        ((s*.011,1.722,.143),(s*.24,1.74,.15)),((s*.016,1.65,.235),(s*.404,1.615,.122)),
        ((s*.018,1.49,.267),(s*.419,1.48,.123)),((s*.003,1.415,.256),(s*.355,1.38,.149))])
    line("Chest","Brass aged",[(s*.238,1.748,.151),(s*.368,1.684,.137),(s*.409,1.612,.125),(s*.418,1.49,.126),(s*.363,1.382,.155)],.014)
    line("Chest","Verdigris",[(s*.023,1.675,.246),(s*.043,1.53,.274),(s*.034,1.46,.266),(s*.12,1.422,.254)],.009)
cuirass("Chest","Oxide jade",[((-.36,1.43,.14),(.36,1.43,.14)),((-.31,1.33,.195),(.31,1.33,.195)),((-.276,1.14,.18),(.276,1.14,.18))])
for y,w in [(1.36,.195),(1.289,.174),(1.22,.139)]:
    outline=[(-w,y+.019),(-w*.60,y+.023),(w*.8,y+.016),(w,y-.004),(w*.38,y-.026),(-w*.7,y-.019)]
    relief("Chest","Brass aged",[(x,h,front_of(torso,x,h)+.047) for x,h in outline],.009)
# Rectangular collar tablets carry a second indented border.
line("Chest","Oxide jade",[(-.235,1.754,.145),(-.166,1.728,.186),(-.08,1.707,.207),(0,1.698,.213),(.08,1.707,.207),(.166,1.728,.186),(.235,1.754,.145)],.023)
for j in range(-2,3):
    x=.087*j;y=1.712+.043*(abs(j)/2)**1.4;z=.205-.036*(abs(j)/2)
    relief("Chest","Brass aged",[(x-.044,y+.036,z),(x+.041,y+.034,z),(x+.035,y-.037,z+.012),(x-.032,y-.043,z+.012)],.02)
    line("Chest","Gold edge",[(x-.024,y+.019,z+.023),(x+.019,y+.018,z+.023),(x+.016,y-.014,z+.036)],.006)
rings("Hips","Crimson wrap",[(0,.68,-.03,.386,.25),(0,.82,-.02,.399,.261),(0,.98,0,.36,.236),(0,1.095,0,.304,.211)],24)
for s in (-1,1):
    edge=.03 if s<0 else .14
    drape("Hips","Crimson wrap",[((s*.045,.95,.251),(s*.352,.962,.12)),((s*.068,.73,.277),(s*.38,.716,.164)),
                                ((s*.079,.56+edge,.260),(s*.353,.535+edge,.177))])
    drape("Hips","Oxide jade",[((s*.234,.997,.19),(s*.366,.984,.096)),((s*.253,.771,.223),(s*.402,.777,.120)),
                               ((s*.28,.582+edge,.220),(s*.373,.536+edge,.147))])
    line("Hips","Brass aged",[(s*.23,.983,.201),(s*.248,.787,.229),(s*.278,.591+edge,.227),(s*.37,.542+edge,.154)],.012)
# Three interwoven strands rather than a smooth ring.
for strand,mat in enumerate(("Brass aged","Linen","Brass aged")):
    pts=[]
    for k in range(89):
        a=2*pi*k/88;b=12*a+2*pi*strand/3
        pts.append(((.367+.016*math.cos(b))*math.cos(a),1.015+.065*math.cos(a)+.017*math.sin(b),(.249+.014*math.cos(b))*math.sin(a)))
    line("Hips",mat,pts,.022)
relief("Hips","Gold edge",[(-.223,1.018,.217),(-.124,1.04,.249),(-.076,.99,.259),(-.148,.942,.248),(-.226,.969,.216)],.019)
for s in (-1,1):
    drape("Sash","Crimson wrap",[((s*.13,.90,-.218),(s*.26,.891,-.211)),((s*.17,.685,-.276),(s*.34,.647,-.27)),((s*.175,.372,-.29),(s*.30,.427,-.31))])
for side,s in (("R",1),("L",-1)):
    th,sh,ft="Thigh."+side,"Shin."+side,"Foot."+side
    tube(th,"Deep indigo",[(s*.195,.98,-.012),(s*.238,.805,-.019),(s*.268,.665,-.003),(s*.29,.524,.034)],[.198,.212,.196,.146],18)
    tube(sh,"Deep indigo",[(s*.29,.53,.043),(s*.303,.40,.023),(s*.31,.27,0),(s*.31,.14,.026)],[.15,.159,.141,.109],16)
    drape(sh,"Oxide jade",[((s*.19,.512,.103),(s*.383,.506,.116)),((s*.204,.405,.118),(s*.409,.399,.127)),((s*.24,.185,.126),(s*.35,.152,.135))])
    line(sh,"Brass aged",[(s*.194,.506,.115),(s*.211,.39,.142),(s*.25,.19,.145)],.011)
    band(sh,"Brass aged",(s*.307,.217,.017),.139,.142,.016)
    ell(ft,"Obsidian",(s*.31,.105,.095),(.153,.108,.22),16);ell(ft,"Brass aged",(s*.31,.09,.245),(.12,.056,.08),12)
    up,fore,hand="Upper."+side,"Fore."+side,"Hand."+side
    # One continuous profile through the deltoid, triceps, elbow and biceps.
    arm_profile=[(s*.61,1.33,.035,.126,.135),(s*.585,1.406,.018,.155,.174),(s*.554,1.478,.013,.173,.182),
                 (s*.548,1.526,.005,.157,.166),(s*.514,1.582,-.015,.185,.207),
                 (s*.477,1.643,-.022,.204,.208),(s*.435,1.71,-.025,.194,.19),
                 (s*.407,1.752,-.025,.161,.158),(s*.383,1.779,-.023,.099,.106)]
    rings(up,"Skin lit",arm_profile,24)
    rings(fore,"Skin umber",[(s*.690,1.10,.17,.109,.109),(s*.672,1.175,.127,.14,.138),(s*.646,1.262,.082,.168,.163),(s*.614,1.331,.046,.157,.15),(s*.608,1.374,.042,.119,.119)],18)
    # A squared Buhru maze wraps the exposed deltoid, with separate skin islands.
    ink=[[(.32,1.715,.174),(.365,1.73,.204),(.388,1.702,.218),(.427,1.716,.219)],
         [(.36,1.681,.206),(.409,1.699,.229),(.44,1.666,.228),(.496,1.689,.212)],
         [(.486,1.645,.231),(.538,1.661,.211),(.552,1.627,.201),(.58,1.633,.183)],
         [(.481,1.543,.190),(.518,1.562,.207),(.544,1.53,.199),(.582,1.542,.183)]]
    for j,path in enumerate(ink):skin_mark(up,arm_profile,[(s*x,y) for x,y,z in path],.010 if j==0 else .014)
    tube(up,"Brass aged",[(s*.564,1.48,.0),(s*.571,1.461,.005)],[.192,.190],20)
    metal="Brass aged" if s>0 else "Oxide jade"
    tube(fore,metal,[(s*.645,1.284,.076),(s*.655,1.245,.094),(s*.683,1.137,.154)],[.167,.171,.128],18)
    for k in range(2):
        yy=1.246-.072*k
        tube(fore,"Gold edge",[(s*(.657+.019*k),yy,.091+.044*k),(s*(.66+.02*k),yy-.016,.1+.044*k)],[.173-.03*k,.17-.03*k],18)
    ell(hand,"Skin umber",(s*.69,1.063,.177),(.127,.12,.115),16)
    for j in range(4):
        x=s*(.614+j*.051);drop=.035*(1-abs(j-1.5)/2)
        tube(hand,"Skin lit",[(x,1.067,.237),(x+s*.014,1.007-drop,.265),(x+s*.025,.983-drop,.234)],[.031,.032,.022],8)
    tube(hand,"Skin lit",[(s*.608,1.085,.18),(s*.582,1.043,.218),(s*.593,1.022,.246)],[.052,.045,.030],9)
# The off-hand shoulder stays bare, exposing the patterned skin at game scale.
ell("Chest","Skin umber",(0,1.788,.01),(.159,.148,.15))

# Sculpt the brow shelf, orbital hollows, cheeks, nose and chin into one surface.
# Small ornaments and the eyelids can then follow the same carved planes.
face_profile=[(0,1.792,.07,.082,.09),(0,1.817,.068,.127,.126),(0,1.85,.056,.156,.148),
              (0,1.889,.049,.174,.156),(0,1.941,.041,.192,.161),(0,1.979,.038,.200,.168),
              (0,2.019,.03,.198,.171),(0,2.064,.021,.199,.178),(0,2.117,.01,.182,.155),(0,2.169,0,.14,.121)]
def sculpt_face(x,y):
    def mass(cx,cy,rx,ry,depth):
        return depth*math.exp(-((x-cx)/rx)**2-((y-cy)/ry)**2)
    z=mass(0,1.996,.027,.075,.039)+mass(0,1.966,.037,.020,.048)
    z+=mass(0,1.831,.076,.027,.017)+mass(0,1.903,.081,.037,.011)
    for side in (-1,1):
        z+=mass(side*.037,1.956,.021,.014,.038)+mass(side*.125,1.974,.045,.027,.019)
        z+=mass(side*.079,2.041,.058,.020,.019)+mass(side*.083,2.013,.052,.016,-.019)
    return z
def face_depth(x,y):
    return front_of(face_profile,x,y)+sculpt_face(x,y)
face_points=[];face_tris=[];segments=72
face_rows=[face_profile[0]]
for a,b in zip(face_profile,face_profile[1:]):
    for k in range(1,6):
        face_rows.append(tuple(v+(w-v)*k/5 for v,w in zip(a,b)))
for j,(_,y,z,rx,rz) in enumerate(face_rows):
    for k in range(segments):
        az=2*pi*k/segments;x=rx*math.cos(az);front=math.sin(az)
        face_points.append((x,y,z+rz*front+sculpt_face(x,y)*max(0,min(1,3*front))))
        if j:
            a=(j-1)*segments+k;b=(j-1)*segments+(k+1)%segments
            face_tris.extend([(a,a+segments,b),(b,a+segments,b+segments)])
surface("Head","Skin lit",face_points,face_tris)
def facial_line(material,coords,radii):
    tube("Head",material,[(x,y,face_depth(x,y)+d) for x,y,d in coords],radii,9)
for s in (-1,1):
    facial_line("Skin shadow",[(s*.025,1.949,.002),(s*.036,1.951,.004),(s*.044,1.954,.002)],[.001,.004,.001])
    ell("Head","Skin lit",(s*.186,1.979,.021),(.043,.064,.037),12,7)
    line("Head","Gold edge",[(s*.20,1.936,.044),(s*.215,1.915,.056),(s*.209,1.902,.058)],.009)
    e=[(s*.195,1.904,.054),(s*.231,1.904,.049),(s*.231,1.835,.049),(s*.195,1.835,.054),(s*.195,1.904,.054)]
    line("Head","Brass aged",e,.009)
    line("Head","Gold edge",[(s*.213,1.886,.064),(s*.219,1.87,.064),(s*.212,1.853,.064)],.005)
    eye=[];eye_faces=[];upper=[];lower=[]
    for col in range(17):
        u=col/16;x=s*(.039+.094*u); arch=math.sin(pi*u)
        low=2.010+.009*u-.007*arch;high=2.010+.009*u+.012*arch
        upper.append((x,high,.005));lower.append((x,low,.003))
        for row in range(3):
            y=low+(high-low)*row/2
            eye.append((x,y,face_depth(x,y)+.004+.003*arch*(row==1)))
        if col:
            for row in (0,1):
                a=(col-1)*3+row;eye_faces.extend([(a,a+1,a+3),(a+1,a+4,a+3)])
    front_surface("Head","Linen",eye,eye_faces)
    ex=s*.086;ey=2.0155
    for material,rx,ry,offset,dx,dy in [("Oxide jade",.015,.011,.008,0,0),
                                        ("Verdigris",.012,.009,.009,0,0),
                                        ("Obsidian",.0068,.008,.010,0,0),
                                        ("Linen",.0032,.0024,.011,-.004,.003)]:
        rim=[]
        for k in range(20):
            a=2*pi*k/20;xx=ex+rx*math.cos(a)+dx;yy=ey+ry*math.sin(a)+dy
            u=(s*xx-.039)/.094
            yy=max(2.010+.009*u-.007*math.sin(pi*u),min(yy,2.010+.009*u+.012*math.sin(pi*u)))
            rim.append((xx,yy,face_depth(xx,yy)+offset))
        front_surface("Head",material,rim+[(ex+dx,ey+dy,face_depth(ex+dx,ey+dy)+offset+.001)],[(k,(k+1)%20,20) for k in range(20)])
    facial_line("Black brown hair",upper,[.001+.003*math.sin(pi*j/16) for j in range(17)])
    facial_line("Skin umber",lower,[.001+.002*math.sin(pi*j/16) for j in range(17)])
    facial_line("Black brown hair",[(s*.034,2.033,.005),(s*.063,2.038,.007),(s*.098,2.046,.005),
                (s*.128,2.048,.004),(s*.153,2.040,.001)],[.004,.010,.009,.006,.001])
    for j,path in enumerate([
        [(.048,2.089,.191),(.073,2.072,.198),(.111,2.083,.183),(.13,2.074,.175)],
        [(.133,2.002,.179),(.151,1.989,.155),(.139,1.969,.168),(.107,1.964,.186)],
        [(.106,1.951,.19),(.132,1.941,.176),(.156,1.954,.155),(.17,1.941,.141)]]):
        skin_mark("Head",face_profile,[(s*x,y) for x,y,z in path],.0045 if j==0 else .006,face_depth)
facial_line("Lip terracotta",[(-.069,1.899,.001),(-.039,1.902,.003),(-.016,1.906,.004),(0,1.903,.003),
                             (.018,1.906,.004),(.043,1.904,.003),(.069,1.903,.001)],[.001,.004,.006,.004,.006,.004,.001])
facial_line("Lip terracotta",[(-.066,1.898,.002),(-.034,1.893,.004),(.006,1.891,.006),(.041,1.896,.004),(.067,1.902,.001)],[.001,.006,.007,.004,.001])
facial_line("Skin shadow",[(-.066,1.899,.003),(-.026,1.899,.007),(.015,1.899,.008),(.067,1.903,.003)],[.001,.0025,.0025,.001])
# Slicked-back crown with interlocking ridges and a substantial loose, curling
# fall of hair. The largest locks frame the back without hiding the cheekbones.
# The hairline is shaved higher above one temple. The swept strands merge
# into the scalp and taper before it meets the forehead.
def crown_point(a,t):
    h=math.sin(a);side=math.cos(a)
    base_y=2.016+.117*max(0,h)**1.8+.045*side
    if t<.31:
        q=t/.31
        rx=.204+.005*q;rz=.199+.009*q;cy=base_y+(2.166-base_y)*q;cz=-.019-.025*q;cx=-.012*q
    else:
        q=(t-.31)/.69
        rx=.209*math.cos(q*pi*.49);rz=.208*math.cos(q*pi*.49)
        cy=2.166+.115*math.sin(q*pi/2);cz=-.044-.068*q;cx=-.012-.043*q
    return vec((cx+rx*side,cy,cz+rz*h))
scalp=[];facets=[];rn=32
for k in range(10):
    for j in range(rn):
        scalp.append(crown_point(2*pi*j/rn,k/9))
for k in range(9):
    for j in range(rn):
        a=k*rn+j;c=k*rn+(j+1)%rn;facets.extend([(a,a+rn,c),(c,a+rn,c+rn)])
surface("Head","Black brown hair",scalp,facets)
for index,theta in enumerate([.06,.43,.90,1.37,1.81,2.29,2.80,3.13]):
    lock=[];faces=[];crest=[]
    for k in range(18):
        u=k/17;t=.012+.965*u;turn=theta+.82*math.sin(u*pi*.82)-.12*u
        taper=.17+.83*math.sin(pi*u)**.70
        for j in range(7):
            v=(j-3)/3;a=turn+v*(.20+.035*math.sin(index*2))*taper
            outer=vec((math.cos(a),1.55*t,math.sin(a))).normalized()
            p=crown_point(a,t)+outer*((.003+.026*(1-v*v))*taper)
            lock.append(p)
            if j==4:crest.append(p)
            if k and j:
                b=k*7+j;faces.extend([(b-8,b-1,b),(b-8,b,b-7)])
    surface("Head","Black brown hair",lock,faces)
    if index in (1,3,4,6):
        tube("Head","Braid highlight",crest,[.001+.004*math.sin(k*pi/17)**.8 for k in range(18)],7)
# A single broad temple lock turns behind the ear rather than crossing the eye.
tube("Head","Black brown hair",[(-.164,2.075,.097),(-.190,2.067,.076),(-.207,2.036,.044),(-.209,2.014,-.004),(-.203,2.015,-.057)],
     [.014,.023,.025,.019,.005],9)
for index,(x,endx,bottom) in enumerate([(-.14,-.35,1.66),(-.09,-.18,1.41),(-.022,.11,1.34),(.072,.31,1.50),(.135,.43,1.66)]):
    sway=endx-x
    # Each lock fans away from the nape, then swings inward and curls to a point.
    path=[(x,2.18,-.105),(x+.02*sway,2.105,-.215),(x+.12*sway,1.973,-.30),
          (x+.65*sway,1.85,-.366),(endx-.012,bottom+.152,-.411),
          (endx+.038,bottom+.064,-.463),(endx+.031,bottom+.006,-.516),
          (endx-.013,bottom-.006,-.538),(endx-.054,bottom+.034,-.529)]
    tube("Braids","Black brown hair",path,[.060,.074,.081,.072,.059,.041,.024,.013,.003],12)
    crest=[(xx+.013,yy+.007,zz-.064) for xx,yy,zz in path]
    tube("Braids","Braid highlight",crest,[.006,.009,.011,.010,.007,.005,.003,.002,.001],7)
    if index in (1,3):
        a,b=vec(path[3]),vec(path[4])
        p=a.lerp(b,.54);axis=(b-a).normalized()
        tube("Braids","Brass aged",[p-axis*.031,p-axis*.022,p+axis*.022,p+axis*.031],[.066,.071,.067,.060],14)
# A split rear baldric crosses the tunic; it is visible when the player moves away.
for sgn in (-1,1):
    route=[(sgn*.245,1.728,-.103),(sgn*.28,1.603,-.201),(sgn*.17,1.46,-.238),(sgn*.068,1.325,-.222)]
    tube("Chest","Oxide jade",route,[.038,.045,.043,.024],8)
    line("Chest","Brass aged",[(x+sgn*.027,y,z-.012) for x,y,z in route],.009)
band("Hips","Brass aged",(-.005,.954,-.008),.352,.242,.012)
# One broken crescent of overlapping shell plates protects the collar on the
# free-hand side. The brass bevels face the overhead camera. Leave exposed
# skin between the collar and the marked outer deltoid.
def shell_plate(b,outline,normal,depth,alloy="Oxide jade"):
    normal=vec(normal).normalized()
    base_ring=[vec(p) for p in outline]
    mid=sum(base_ring,vec((0,0,0)))/len(base_ring)
    if (base_ring[1]-base_ring[0]).cross(base_ring[2]-base_ring[0]).dot(normal)<0:
        base_ring.reverse()
    count=len(base_ring)
    inner=[mid+(p-mid)*.90+normal*(depth*.44) for p in base_ring]
    ridge=mid+normal*depth
    for lo,hi,mat in (([p-normal*.011 for p in base_ring],base_ring,"Obsidian"),
                       (base_ring,inner,"Brass aged")):
        fs=[]
        for j in range(count):
            k=(j+1)%count;fs.extend([(j,k,count+k),(j,count+k,count+j)])
        surface(b,mat,lo+hi,fs)
    surface(b,alloy,inner+[ridge],[(j,(j+1)%count,count) for j in range(count)])
for j in range(3):
    x=-.178-.072*j;y=1.769-.008*j
    shell_plate("Chest",[(x+.043,y,-.120),(x+.021,y+.020,.035),(x-.021,y+.006,.125),
                         (x-.09,y-.018,.068),(x-.12,y-.016,-.045),(x-.057,y-.018,-.157)],
                (-.30,.95,.10),.037,"Oxide jade" if j!=1 else "Verdigris")
# The open, free-hand pauldron follows the upper arm when she raises her guard.
# Three curved shells overlap at the rear and leave the forward tattoo exposed.
for j in range(3):
    x=-.39-.077*j;y=1.74-.031*j;z=-.035-.009*j
    pts=[(x+.063,y+.014,z+.132),(x+.024,y+.043,z+.046),
         (x+.018,y+.033,z-.107),(x-.045,y+.012,z-.166),
         (x-.132,y-.014,z-.111),(x-.115,y-.002,z-.019),(x-.085,y+.003,z+.081)]
    shell_plate("Upper.L",pts,(-.28,.90,-.26),.050-.006*j)
    line("Upper.L","Gold edge",[pts[2],pts[3],pts[4]],.012)
    a=vec(pts[1]).lerp(vec(pts[5]),.49)
    ell("Upper.L","Brass aged",a+vec((0,.037,0)),(.021,.014,.02),10,4)
for s in (-1,1):
    # A stepped sea-serpent on the cuirass converges at the sternum. Place
    # its ridge above the curved armor even at intermediate points.
    xy=[(.329,1.622),(.268,1.607),(.241,1.554),(.173,1.569),
        (.142,1.525),(.072,1.507),(.10,1.464),(.18,1.473),(.239,1.516),(.301,1.523)]
    shell_plate("Chest",[(s*x,y,front_of(torso,s*x,y)+.064) for x,y in xy],(s*.22,.31,.92),.011,"Verdigris")
    path=[(s*.338,1.662),(s*.25,1.650),(s*.225,1.607),(s*.174,1.61)]
    line("Chest","Brass aged",[(x,y,front_of(torso,x,y)+.060) for x,y in path],.011)
# A chest harness crosses behind the loose locks. A wide woven strap, dark
# edge and raised fittings give the back the same construction as the front.
back_path=[(.29,1.71,-.125),(.22,1.60,-.224),(.105,1.48,-.259),(-.02,1.36,-.258),(-.17,1.19,-.214)]
for a,b in zip(back_path,back_path[1:]):
    x,y,z=a;xx,yy,zz=b
    panel=[(x-.040,y+.022,z),(x+.041,y-.022,z),(xx+.041,yy-.022,zz),(xx-.040,yy+.022,zz)]
    shell_plate("Chest",panel,(0,.2,-1),.009,"Crimson wrap")
shell_plate("Chest",[(.145,1.57,-.253),(.214,1.527,-.251),(.137,1.453,-.275),(.072,1.50,-.273)],(0,.1,-1),.019)
# Overlapping chased greaves and a single broad free-hand vambrace can still
# be distinguished when she turns her back or brings the guard up.
for side,s in (("L",-1),("R",1)):
    for j in range(2):
        y=.47-.098*j;x=s*(.289+.008*j);w=.092-.014*j
        shell_plate("Shin."+side,[(x-w,y,.161),(x-.017,y+.034,.196),(x+w,y+.012,.154),
                     (x+w*.71,y-.064,.174),(x,y-.1,.199),(x-w*.72,y-.057,.171)],
                     (s*.06,.36,.93),.012)
    if side=="L":
        for j in range(2):
            y=1.254-.067*j;x=-.66-.015*j;z=.208+.044*j
            shell_plate("Fore.L",[(x-.114,y+.01,z),(x-.043,y+.067,z+.025),(x+.072,y+.044,z+.024),
                        (x+.092,y-.008,z+.035),(x+.015,y-.060,z+.044),(x-.086,y-.052,z+.019)],
                        (-.18,.39,.90),.025)
    # Dark undercut around a raised toe plate and a pair of leather instep wraps.
    foot="Foot."+side;x=.31*s
    shell_plate(foot,[(x-.115,.161,.103),(x-.079,.190,.138),(x+.094,.18,.136),
                      (x+.128,.142,.206),(x+.082,.129,.267),(x-.079,.133,.276),(x-.129,.148,.212)],
                (0,.92,.38),.028,"Oxide jade")
    line(foot,"Brass aged",[(x-.114,.168,.13),(x-.046,.197,.175),(x+.05,.194,.178),(x+.115,.158,.157)],.014)
    legx=.28*s
    shell_plate("Shin."+side,[(legx-.095,.491,.179),(legx,.553,.204),(legx+.096,.49,.180),
               (legx+.069,.412,.203),(legx,.358,.224),(legx-.064,.418,.209)],(0,.24,.97),.026)
# Weighted, folded hem on each skirt panel. The face changes value over each
# pleat and the inner fabric shows through the staggered openings.
for s in (-1,1):
    drop=.064 if s<0 else .0
    panel=[]
    for row,(y,extent,z) in enumerate([(.99,.26,.249),(.84,.28,.273),(.67,.29,.277),(.54+drop,.30,.269)]):
        for j in range(9):
            u=j/8;xx=s*(.056+extent*u)
            yy=y-(.07*math.sin(pi*u)+.022*u if row==3 else .01*u)
            zz=z-.39*(abs(xx)-.056)+.028*math.cos(u*4*pi)*(row+1)/4
            panel.append((xx,yy,zz+.037))
    faces=[]
    for j in range(3):
        for k in range(8):
            a=j*9+k;faces.extend([(a,a+1,a+9),(a+1,a+10,a+9)])
    front_surface("Hips","Crimson wrap",panel,faces)
    line("Hips","Brass aged",panel[-9:],.009)
    for k in (2,6):
        route=[panel[9*j+k] for j in range(1,4)]
        tube("Hips","Linen",[(x,y,z+.004) for x,y,z in route],[.006,.009,.012],7)
# Chased idol of Nagakabouros. Broad eye sockets, inward teeth and solid
# ochre brow ridges remain readable when viewed from above or behind.
idol="Idol";cx=.946;cz=.20
line(idol,"Obsidian",[(.69,1.07,.177),(.77,1.080,.183),(.872,1.068,.195)],.059)
for s in (-1,1):
    tube(idol,"Brass aged",[(.779,1.077,.181),(.80,1.146,cz+s*.078),(.918,1.167,cz+s*.105),(1.00,1.10,cz+s*.092)],
         [.040,.048,.046,.048],11)
rings(idol,"Brass aged",[(cx,.482,cz,.232,.178),(cx,.525,cz,.363,.251),(cx,.615,cz,.414,.286),
                         (cx,.761,cz,.438,.311),(cx,.914,cz,.406,.306),(cx,1.023,cz,.337,.257),
                         (cx,1.074,cz,.229,.198),(cx,1.087,cz,.125,.112)],28)
def idol_face(mat,pts,depth=.019):
    relief(idol,mat,[(cx+x,y,cz+z) for x,y,z in pts],depth)
for s in (-1,1):
    # The deep patina under the luminous eye silhouettes the thick carved lid.
    # A stepped octagonal socket has a raised bronze rim, green patina on the
    # inside bevel and a smaller, inset emerald with a pointed glint.
    outline=[(-.101,.022),(-.060,.080),(.025,.084),(.094,.049),(.121,.006),(.081,-.063),(.005,-.091),(-.077,-.052)]
    cx_eye=.202;ey=.85;verts=[];loops=[]
    for width,depth in ((1.16,.306),(.98,.350),(.76,.348),(.66,.319),(.52,.317)):
        ring=[]
        for xx,yy in outline:
            u=cx_eye+xx*width
            ring.append((cx+s*u,ey+yy*width,cz+depth-.45*(u-cx_eye)))
        loops.append(ring)
    for k,mat in enumerate(("Brass aged","Oxide jade","Verdigris","Obsidian")):
        n=len(outline);vp=loops[k]+loops[k+1];ff=[]
        for j in range(n):
            a=j;b=(j+1)%n
            ff.extend([(a,b,n+a),(b,n+b,n+a)])
        front_surface(idol,mat,vp,ff)
    core=loops[-1]
    center=(cx+s*.2,.851,cz+.338)
    front_surface(idol,"Obsidian",core+[center],[(j,(j+1)%len(core),len(core)) for j in range(len(core))])
    pupil=[vec(center)+(vec(pt)-vec(center))*.53+vec((0,0,.008)) for pt in core]
    front_surface(idol,"Lumen seafoam",pupil+[vec(center)+vec((0,0,.015))],[(j,(j+1)%len(core),len(core)) for j in range(len(core))])
    idol_face("Gold edge",[(s*.07,.922,.285),(s*.127,1.01,.265),(s*.272,1.041,.191),(s*.397,.932,.115),
                         (s*.415,.862,.125),(s*.307,.897,.215),(s*.196,.925,.286),(s*.127,.89,.316)],.039)
    # The large curls grow from the mask itself and wrap around both cheeks.
    tube(idol,"Gold edge",[(cx+s*.274,.895,cz+.22),(cx+s*.361,.814,cz+.17),(cx+s*.382,.714,cz+.091),
                           (cx+s*.379,.593,cz+.077),(cx+s*.321,.534,cz+.17),(cx+s*.253,.562,cz+.229)],
         [.083,.089,.083,.067,.045,.017],12)
    tube(idol,"Oxide jade",[(cx+s*.333,.824,cz+.219),(cx+s*.394,.718,cz+.134),(cx+s*.391,.615,cz+.122),(cx+s*.332,.55,cz+.2)],
         [.020,.023,.020,.010],8)
    tube(idol,"Brass aged",[(cx+s*.074,.852,cz+.30),(cx+s*.145,.796,cz+.32),(cx+s*.188,.684,cz+.284),(cx+s*.207,.603,cz+.245)],
         [.069,.071,.057,.027],10)
    idol_face("Gold edge",[(s*.047,.778,.319),(s*.101,.808,.316),(s*.145,.749,.316),(s*.13,.681,.304),(s*.089,.723,.327)],.015)
    # Deep fluting and continuous golden spirals on rear hemisphere for the player-facing camera.
    tube(idol,"Oxide jade",[(cx+s*.08,1.045,cz-.181),(cx+s*.218,.987,cz-.225),(cx+s*.31,.864,cz-.208),(cx+s*.302,.702,cz-.226),
                            (cx+s*.19,.60,cz-.242),(cx+s*.117,.668,cz-.282)],[.024,.039,.045,.042,.037,.016],9)
    tube(idol,"Gold edge",[(cx+s*.061,1.056,cz-.187),(cx+s*.19,1.004,cz-.224),(cx+s*.279,.866,cz-.253),
                            (cx+s*.275,.736,cz-.25),(cx+s*.194,.657,cz-.265),(cx+s*.146,.696,cz-.289)],[.026,.031,.034,.035,.026,.011],9)
idol_face("Gold edge",[(-.12,.908,.293),(0,.972,.307),(.12,.908,.293),(.103,.81,.319),(0,.761,.325),(-.103,.81,.319)],.039)
idol_face("Oxide jade",[(-.071,.86,.349),(0,.908,.355),(.071,.86,.349),(0,.807,.353)],.011)
idol_face("Obsidian",[(-.22,.704,.263),(-.113,.741,.313),(0,.714,.34),(.108,.742,.314),(.219,.704,.262),(.143,.589,.265),
                      (.052,.539,.278),(-.109,.55,.273),(-.176,.611,.274)],.014)
# An inset lower jaw and two blocky, inward-hooked fangs frame a narrow jade flame.
for s in (-1,1):
    idol_face("Gold edge",[(s*.178,.737,.298),(s*.119,.759,.333),(s*.078,.729,.348),
                          (s*.088,.642,.344),(s*.12,.680,.348),(s*.156,.681,.329)],.022)
    tube(idol,"Brass aged",[(cx+s*.20,.59,cz+.227),(cx+s*.132,.55,cz+.251),(cx+s*.057,.532,cz+.275)],
         [.036,.033,.021],10)

idol_face("Lumen seafoam",[(-.020,.611,.324),(-.035,.654,.321),(-.008,.695,.331),(.027,.669,.323),(.020,.628,.323)],.008)

# A second, upward-facing seal is visible to the player holding the idol.
# Build the lip, sloping inner wall, dark stone bed and small cabochon in
# separate rings so the eye survives direct arena lighting.
def seal_point(x,z,level):
    return vec((cx+x+.12,1.098+level-.36*z,cz+z+.09))
outline=[(-.208,-.045),(-.139,-.118),(.035,-.156),(.198,-.087),(.225,-.018),
         (.128,.061),(-.025,.096),(-.169,.054)]
seal_rings=[[seal_point(x*scale,z*scale-.032,height) for x,z in outline]
            for scale,height in [(1.20,-.032),(1.02,.043),(.77,.041),(.68,.009)]]
for lo,hi,mat in zip(seal_rings,seal_rings[1:],["Brass aged","Gold edge","Oxide jade"]):
    count=len(lo);fs=[]
    for j in range(count):
        k=(j+1)%count;fs.extend([(j,count+j,k),(k,count+j,count+k)])
    surface(idol,mat,lo+hi,fs)
surface(idol,"Obsidian",seal_rings[-1]+[seal_point(0,-.032,.007)],[(j,8,(j+1)%8) for j in range(8)])
ell(idol,"Lumen seafoam",seal_point(.01,-.033,.016),(.040,.013,.047),13,5)
for s in (-1,1):
    shell_plate(idol,[(cx+s*.170,1.055,cz-.156),(cx+s*.242,1.092,cz-.091),
                      (cx+s*.373,1.035,cz-.043),(cx+s*.421,.958,cz-.144),
                      (cx+s*.292,.987,cz-.240)],(s*.42,.86,-.28),.044)
    # The lower scallop projects sideways and stops short of the ground-contact face.
    shell_plate(idol,[(cx+s*.303,.875,cz+.101),(cx+s*.406,.887,cz+.118),
                      (cx+s*.502,.829,cz+.101),(cx+s*.538,.718,cz+.065),(cx+s*.473,.746,cz+.118),
                      (cx+s*.434,.692,cz+.156),(cx+s*.405,.766,cz+.18)],(s*.77,.16,.61),.027)
    tube(idol,"Brass aged",[(cx+s*.327,.652,cz+.07),(cx+s*.423,.625,cz+.105),
                            (cx+s*.499,.650,cz+.113),(cx+s*.512,.705,cz+.117)],
         [.047,.046,.036,.009],11)

# The extended cheek curls must clear the floor through the downward strokes;
# fit the body to the handle, keeping the wider crown while beveling its profile.
for (bone_name,_),(vs,fs) in geometry.items():
    if bone_name=="Idol":
        for p in vs:
            p.x=.78+(p.x-.78)*.935
            p.y=1.17+(p.y-1.17)*.795

order=list(world);materials=[m for m in palette if any(mat==m for _,mat in geometry)]
def rot(x=0,y=0,z=0):
    return Quaternion((0,1,0),math.radians(y))@Quaternion((1,0,0),math.radians(x))@Quaternion((0,0,1),math.radians(z))
# Attack samples correspond to host ticks. The named strike, throw and landing
# accents are keyed on their resolution tick, while wrists and cloth overlap them.
# Fields: frame, pelvis rise, trunk pitch/yaw, right lift/sweep/elbow,
# left lift/sweep/elbow, lateral weight transfer (metres).
rest=(0,0,-3,-5,-12,-7,-19,-20,10,-31,0)
def key(frame,*values):
    return (frame,)+tuple(values or rest[1:])

cast_keys={
    # M1 sweeps through the target at waist height. The shoulders keep
    # turning while the open hand goes back to counterbalance the idol.
    "Idol Strike":[key(0),key(2,-.059,4,20,-38,-27,-46,-36,20,-42,.055),
        key(5,-.100,-2,37,-67,-42,-55,-49,35,-50,.10),
        key(7,-.106,-3,41,-72,-44,-52,-50,38,-50,.105),
        key(8,-.090,3,27,-73,-34,-47,-41,23,-50,.075),
        key(10,-.082,17,-47,-48,17,-18,-16,-41,-55,-.074),
        key(12,-.100,16,-76,-54,10,-21,-27,-59,-42,-.106),
        key(13,-.086,12,-61,-46,15,-29,-26,-46,-45,-.080),
        key(15,-.032,4,-22,-22,7,-35,-24,-7,-41,-.027),key(18)],
    "Call and Response":[key(0),key(3,-.10,4,10,-64,-19,-48,-52,13,-57,.045),
        key(6,-.14,-10,13,-135,-12,-32,-106,10,-50,.065),
        key(8,-.103,-13,8,-154,-6,-22,-132,8,-32,.050),
        key(9,-.075,-8,4,-146,-2,-22,-128,5,-30,.031),
        key(10,-.060,3,-5,-120,12,-24,-100,2,-33,.012),
        key(11,-.095,19,-24,-73,46,-15,-54,-5,-32,-.033),
        key(12,-.13,33,-42,-30,80,-5,-19,-13,-40,-.070),
        key(15,-.15,32,-47,-19,72,-14,-12,-14,-47,-.080),
        key(20,-.09,15,-28,-20,39,-40,-32,8,-64,-.045),key(29)],
    "Slam Recovery":[key(0,-.13,33,-42,-30,80,-5,-19,-13,-40,-.070),
        key(3,-.15,32,-47,-19,72,-14,-12,-14,-47,-.080),
        key(8,-.09,15,-28,-20,39,-40,-32,8,-64,-.045),
        key(13,-.045,2,-12,-17,11,-45,-32,10,-48,-.021),key(19)],
    "Spirit Line":[key(0),key(2,-.068,-1,-28,-36,-19,-53,-52,28,-84,.060),
        key(4,-.088,-3,-40,-46,-24,-64,-63,38,-107,.080),
        key(6,-.086,-2,-39,-47,-23,-63,-63,36,-106,.077),
        key(7,-.083,4,-27,-48,-12,-61,-73,28,-88,.048),
        key(9,-.074,20,36,-52,29,-41,-110,-19,-5,-.079),
        key(12,-.063,18,32,-45,26,-38,-105,-20,-8,-.075),
        key(16,-.043,7,17,-32,17,-43,-78,-8,-17,-.035),key(24)],
    "Soul Claim":[key(0),key(2,-.077,-5,-26,-55,-25,-53,-51,33,-80,.061),
        key(5,-.126,-11,-47,-78,-39,-66,-72,48,-112,.106),
        key(8,-.122,-9,-46,-80,-37,-66,-74,45,-110,.103),
        key(9,-.109,-1,-27,-78,-21,-58,-86,25,-83,.058),
        key(11,-.078,22,38,-65,25,-28,-117,-20,-6,-.084),
        key(15,-.070,19,34,-49,31,-37,-108,-20,-9,-.074),
        key(20,-.055,6,16,-29,17,-51,-71,8,-24,-.031),key(28)],
    "Spirit Haul":[key(0,-.074,20,36,-52,29,-41,-110,-19,-5,-.079),
        key(2,-.084,21,38,-54,31,-42,-112,-19,-5,-.086),
        key(5,-.116,13,23,-52,23,-56,-89,-11,-30,-.046),
        key(8,-.137,-9,-15,-41,-7,-72,-49,22,-89,.055),
        key(10,-.129,-16,-28,-35,-13,-76,-34,34,-113,.087),
        key(14,-.092,-10,-24,-27,-11,-66,-40,26,-83,.066),key(22)],
    "Harsh Lesson Hit":[key(0,.10,-3,5,-130,-1,-24,-73,13,-53,.023),
        key(1,.08,2,0,-112,12,-26,-58,8,-52,.010),
        key(2,-.020,16,-18,-78,33,-21,-36,-3,-52,-.029),
        key(3,-.126,30,-38,-42,57,-13,-20,-14,-56,-.069),
        key(5,-.151,32,-46,-27,71,-12,-13,-18,-58,-.084),
        key(8,-.15,31,-45,-29,70,-12,-16,-20,-55,-.087),
        key(10,-.146,30,-43,-27,65,-15,-17,-17,-57,-.079),
        key(14,-.07,15,-24,-22,34,-32,-32,5,-63,-.041),key(21)],
    "Harsh Lesson Miss":[key(0,.10,-4,5,-129,-3,-26,-72,14,-54,.026),
        key(2,.015,7,13,-103,-10,-34,-51,26,-65,.046),
        key(4,-.045,9,30,-82,-38,-41,-37,49,-46,.094),
        key(6,-.06,5,48,-88,-58,-39,-42,58,-40,.125),
        key(9,-.053,0,54,-94,-60,-36,-48,62,-38,.13),
        key(12,-.042,-4,44,-91,-52,-33,-42,54,-42,.11),
        key(16,-.032,-4,23,-57,-33,-30,-31,32,-47,.06),key(23)],
    # Displacement is instantaneous. Enter the contact pose on the arrival cue;
    # sink into the leading leg, then recover, without a second simulated jump.
    "Breaker Step":[key(0,-.029,23,-19,-43,22,-50,22,-21,-49,.065),
        key(3,-.155,29,26,-73,-32,-24,25,21,-32,-.105),
        key(5,-.12,24,35,-66,-38,-16,-8,26,-50,-.088),
        key(9,-.056,8,21,-29,-19,-41,-33,20,-63,-.036),
        key(13,-.023,-2,-1,-15,-4,-29,-23,14,-42,.01),key(18)],
    # Set the idol between the target and the face; fold the other forearm
    # across the exposed ribs and stay behind the idol for the guard window.
    "Stone Brace":[key(0,-.075,5,-25,-52,-11,-43,-50,40,-35,.005),
        key(3,-.145,13,-42,-61,-13,-57,-71,77,-21,-.019),
        key(6,-.176,16,-46,-59,-12,-64,-72,84,-24,-.028),
        key(10,-.158,13,-42,-58,-14,-57,-73,79,-22,-.018),
        key(18,-.151,12,-39,-59,-14,-56,-72,76,-22,-.014),
        key(24,-.155,13,-41,-60,-14,-58,-73,80,-21,-.016),
        key(28,-.074,5,-23,-39,-9,-39,-48,43,-27,-.008),key(31)],
    # Hold a diagonal between the raised idol and the low, outstretched hand.
    # The knees settle under it and stay down through the whole guard window.
    "Deep Brace":[key(0,-.075,3,-9,-66,-18,-55,-37,30,-55,.025),
        key(3,-.163,-7,-9,-121,-16,-54,-36,3,-44,.018),
        key(6,-.211,-11,0,-138,-12,-38,-19,-42,-20,-.046),
        key(9,-.216,-7,7,-132,-14,-43,-17,-57,-12,-.067),
        key(15,-.203,-4,4,-129,-12,-44,-15,-53,-15,-.061),
        key(24,-.208,-5,5,-132,-12,-42,-17,-56,-14,-.064),
        key(28,-.114,-1,0,-84,-12,-39,-24,-28,-25,-.031),key(32)],
    "Brace Counter":[key(0,-.11,7,-23,-67,-25,-72,-47,17,-66,.06),
        key(3,-.149,-5,22,-89,-39,-54,-30,36,-50,.09),
        key(6,-.07,27,-33,-30,-5,-30,-58,-30,-45,-.065),
        key(8,-.099,31,-51,-28,15,-19,-63,-34,-51,-.097),
        key(12,-.041,9,-15,-4,20,-40,-35,-5,-47,-.025),key(18)],
    # Cast a wide circle with the left arm while the idol counterweights the
    # turn low. Haul diagonally into the ribs when the pool collapses at +15.
    "Undertow":[key(0),key(4,-.088,8,1,-23,-7,-36,-57,60,-25,.022),
        key(8,-.126,17,27,-17,-10,-46,-87,38,-11,-.027),
        key(11,-.117,17,42,-20,-12,-49,-105,-34,-8,-.072),
        key(13,-.126,16,32,-32,-11,-55,-105,-40,-10,-.060),
        key(15,-.167,-9,-21,-31,-22,-68,-54,27,-88,.078),
        key(18,-.153,-14,-42,-25,-26,-72,-31,46,-105,.100),
        key(21,-.115,-10,-33,-23,-21,-62,-35,44,-84,.076),
        key(25,-.057,-5,-17,-17,-13,-43,-33,25,-60,.039),key(28)],
    "Idol's Wake":[key(0),key(3,-.193,20,-13,-57,-20,-59,-47,25,-71,.04),
        key(5,.04,-1,-11,-94,-15,-55,-87,16,-54,.022),
        key(8,.51,-12,-5,-141,-10,-30,-129,9,-38,.008),
        key(10,.64,-15,0,-153,-4,-24,-142,6,-31,0),
        key(12,.575,-9,3,-139,4,-28,-123,4,-31,-.01),
        key(13,.41,4,-9,-109,19,-30,-91,-3,-36,-.025),
        key(14,.17,20,-30,-69,49,-22,-48,-12,-40,-.046),
        key(15,-.145,34,-55,-10,80,-30,16,-26,-38,-.065),
        key(17,-.17,37,-59,0,78,-32,25,-28,-43,-.07),
        key(22,-.125,24,-47,-9,59,-44,0,-10,-62,-.060),
        key(27,-.083,14,-32,-18,37,-51,-21,4,-67,-.043),
        key(33,-.053,4,-18,-23,15,-49,-37,18,-57,-.022),
        key(38,-.026,-3,-10,-17,-1,-33,-30,17,-45,-.010),key(44)]
}
# The native distance-driven locomotion advances one full clip per 3.2 world
# units. At 0.93 model scale use two gait cycles per clip, with 24 samples
# per left/right step pair so knee and ankle curves retain sufficient detail.
stride_world=3.2
model_scale=.93
gait_cycles=2
stance_travel=stride_world/(2*gait_cycles*model_scale)
actions={"Idle":72,"Run":24*gait_cycles}
actions.update({name:keys[-1][0] for name,keys in cast_keys.items()})

def curve(keys,frame):
    """Shape-preserving cubic interpolation, with velocity across passing poses."""
    if frame<=keys[0][0]:
        return keys[0][1:]
    if frame>=keys[-1][0]:
        return keys[-1][1:]
    j=next(j for j in range(len(keys)-1) if frame<=keys[j+1][0])
    a,b=keys[j:j+2];dt=b[0]-a[0];u=(frame-a[0])/dt
    def slope(at,channel):
        if at==0 or at==len(keys)-1:return 0.
        left,mid,right=keys[at-1:at+2]
        lo=(mid[channel]-left[channel])/(mid[0]-left[0]);hi=(right[channel]-mid[channel])/(right[0]-mid[0])
        return 2*lo*hi/(lo+hi) if lo*hi>0 else 0.
    return tuple((2*u**3-3*u*u+1)*a[i]+(u**3-2*u*u+u)*dt*slope(j,i)
         +(-2*u**3+3*u*u)*b[i]+(u**3-u*u)*dt*slope(j+1,i) for i in range(1,len(a)))

def leg(side,hip_y,foot_y,foot_z,toe,angles):
    # Solve the two sagittal joints to a requested ankle, keeping the soles on
    # their contact plane through weight shifts. The in-place root stays fixed.
    thigh,shin,ankle=(world[j+"."+side] for j in ("Thigh","Shin","Foot"))
    dz1,dy1=shin.z-thigh.z,thigh.y-shin.y;dz2,dy2=ankle.z-shin.z,shin.y-ankle.y
    l1,l2=math.hypot(dz1,dy1),math.hypot(dz2,dy2)
    z=ankle.z+foot_z-thigh.z;down=thigh.y+hip_y-ankle.y-foot_y
    d=max(abs(l1-l2)+.001,min(l1+l2-.0005,math.hypot(z,down)))
    direction=math.atan2(z,down)
    hip=direction+math.acos(max(-1,min(1,(l1*l1+d*d-l2*l2)/(2*l1*d))))
    calf=math.atan2(d*math.sin(direction)-l1*math.sin(hip),d*math.cos(direction)-l1*math.cos(hip))
    upper=math.degrees(math.atan2(dz1,dy1)-hip)
    lower=math.degrees(math.atan2(dz2,dy2)-calf)-upper
    angles["Thigh."+side]=(upper,0,0);angles["Shin."+side]=(lower,0,0)
    angles["Foot."+side]=(toe-upper-lower,0,0)

# Additional shoulder glide, forearm rotation and independent wrist break.
# The windup leads with the shoulder. After contact the wrist and heavy idol
# continue through the sweep and recoil before the arm returns to locomotion.
# Fields: tick, clavicle forward cm, shoulder yaw, forearm roll, wrist pitch,
# wrist twist, radial deviation, idol pitch.
upper_accents={
    "Idol Strike":[(0,0,0,0,0,0,0,0),(4,-2,-5,-9,-6,-11,-7,-5),(8,-1,-3,-5,-3,-6,-4,-3),
        (10,0,0,0,0,0,0,0),(11,3,4,12,6,17,9,-9),(12,4,4,22,13,29,13,-9),
        (13,3,2,19,11,21,10,-2),(15,0,-2,4,1,4,2,5),(18,0,0,0,0,0,0,0)],
    "Call and Response":[(0,0,0,0,0,0,0,0),(6,-2,-3,-7,-7,-8,-6,5),(10,0,0,0,0,0,0,0),
        (12,0,0,0,0,0,0,0),(14,3,4,12,7,17,9,-8),(17,2,1,18,14,24,11,-3),
        (22,0,-2,1,-3,-6,-3,4),(26,-1,-2,-4,-2,-3,-1,2),(38,0,0,0,0,0,0,0)],
    "Breaker Step":[(0,1,2,9,7,12,7,-4),(2,-1,-3,-5,0,4,-1,4),(4,3,4,12,3,17,6,-7),
        (7,2,3,17,12,21,8,-4),(11,-1,-2,0,-3,-6,-4,5),(15,-1,-1,-3,-4,-5,-2,2),(18,0,0,0,0,0,0,0)],
    "Stone Brace":[(0,0,0,0,0,0,0,0),(2,2,2,6,-5,-9,-4,6),(5,3,3,-8,-9,-16,-7,8),
        (9,1,0,4,2,5,3,-4),(17,1,1,2,1,3,2,-2),(24,1,1,3,2,3,1,-1),(31,0,0,0,0,0,0,0)],
    "Deep Brace":[(0,0,0,0,0,0,0,0),(3,2,1,-9,-6,-12,-6,5),(6,3,3,-14,-13,-19,-8,9),
        (11,1,-1,6,4,7,4,-5),(17,1,1,2,2,4,2,-2),(24,1,1,2,2,4,2,-2),(32,0,0,0,0,0,0,0)]
}

def cast_pose(name,frame,angles,offset):
    keys=cast_keys[name];limit=keys[-1][0]
    h,pitch,twist,arm,sweep,elbow,left,spread,fore,shift=curve(keys,frame)
    prior=curve(keys,max(0,frame-1.4))
    early=curve(keys,min(limit,frame+.65))
    # Weight arrives at the front foot before the shoulder; the heavy idol,
    # wrists, braid and cloth settle at different rates after the body turns.
    offset["Hips"]=(shift,h-.042,.020*math.sin(math.radians(pitch)))
    angles["Chest"]=(pitch,twist,-sweep*.095+shift*28)
    angles["Head"]=(-.48*pitch,-.52*twist,-shift*19)
    angles["Upper.R"]=(arm,.6*sweep,-.52*sweep-3);angles["Fore.R"]=(elbow,0,-2)
    angles["Upper.L"]=(left,.61*spread,.46*spread+3);angles["Fore.L"]=(fore,0,3)
    angles["Hand.R"]=((prior[5]-elbow)*.25,(prior[4]-sweep)*.18,-2-shift*29)
    angles["Hand.L"]=(.15*(prior[8]-fore),.2*(spread-prior[7]),-4+spread*.10)
    angles["Idol"]=(-elbow*.26+.29*(prior[3]-arm),twist*.20+.23*(prior[2]-twist),-sweep*.16)
    angles["Braids"]=(-pitch*.38+.33*(prior[1]-pitch),-twist*.26+.41*(prior[2]-twist),shift*58)
    angles["Sash"]=(-pitch*.27+.24*(prior[1]-pitch),-twist*.24+.33*(prior[2]-twist),shift*66)
    if name in ("Undertow","Idol Strike"):
        # The braid turns before the longer waist cloth. The latter is still
        # swinging outward as the shoulders finish the pull or melee arc.
        for bone,lag,strength in (("Braids",2.5,.15),("Sash",4,.31)):
            lagged_twist=curve(keys,max(0,frame-lag))[2]
            bend,yaw,roll=angles[bone]
            angles[bone]=(bend,yaw+strength*(lagged_twist-twist),roll)
    if name in upper_accents:
        clavicle,turn,roll,pitch_wrist,twist_wrist,tilt,idol_pitch=curve(upper_accents[name],frame)
        offset["Upper.R"]=(0,clavicle*.002,clavicle*.01)
        for bone,adjustment in (("Upper.R",(0,turn,0)),("Fore.R",(0,roll,0)),
            ("Hand.R",(pitch_wrist,twist_wrist,tilt)),("Idol",(idol_pitch,0,0))):
            angles[bone]=tuple(a+b for a,b in zip(angles[bone],adjustment))
    for side,sign in (("L",-1),("R",1)):
        height=0.;extra=0.
        if name=="Idol's Wake":
            height=max(0,h)*(1.36 if sign>0 else 1.24)
            extra=max(0,h)*sign*.25
        if name.startswith("Harsh Lesson"):
            lift=max(0,1-frame/3)
            height=lift*(.31 if sign>0 else .18)
            extra=lift*(.19 if sign>0 else -.10)
            if name=="Harsh Lesson Miss" and sign>0:
                # The far heel kicks up after crossing empty space; the other
                # foot supports the sideways braking turn at the endpoint.
                heel=curve(((0,0),(3,0),(6,.17),(9,.235),(12,.19),(17,0)),frame)[0]
                height+=heel
                extra-=heel*.82
        if name=="Breaker Step":
            v=max(0,1-frame/8)
            if sign>0:height=.125*v;extra=-.18*v
            else:extra=.13*v
        leg(side,h-.042,height,(.047+early[9]*.37)*sign+extra,0,angles)
    # The sideways shift belongs to the torso. Offset the upper legs equally to
    # keep their heel contacts stable under the translating pelvis.
    for side in ("L","R"):
        offset["Thigh."+side]=(-shift,0,-offset["Hips"][2])

def pose(name,frame):
    angles={};offset={}
    if name in cast_keys:
        cast_pose(name,frame,angles,offset)
    else:
        phase=((frame+(3 if name=="Run" else 0))%actions[name])/actions[name]
        if name=="Run":phase=(phase*gait_cycles)%1
        a=2*pi*phase
        if name=="Idle":
            breath=math.sin(a);sway=math.sin(a-.62)
            h=-.045+.009*breath;offset["Hips"]=(.018*sway,h,0)
            offset["Chest"]=(0,.012*math.sin(a-.28),0)
            angles["Chest"]=(-3+1.8*breath,-5+3*sway,-2+.9*math.sin(a-.25))
            angles["Head"]=(1-.8*math.sin(a-.12),3-2.4*math.sin(a-.52),1.4-.5*sway)
            angles["Upper.R"]=(-12+2.4*math.sin(a-.31),-7+1.4*sway,-6)
            angles["Fore.R"]=(-19-2.2*math.sin(a-.58),0,-2)
            angles["Upper.L"]=(-20-3.3*math.sin(a-.22),10+1.7*sway,7)
            angles["Fore.L"]=(-31+3*math.sin(a-.48),0,3)
            angles["Idol"]=(5.3-2.2*math.sin(a-.8),-1.1+1.8*math.sin(a-.64),1.1*sway)
            angles["Hand.R"]=(-2+1.4*math.sin(a-.65),0,-2)
            angles["Braids"]=(1.7*math.sin(a-.86),-1.9*math.sin(a-.91),1.7*sway)
            angles["Sash"]=(1.8*math.sin(a-.76),2.3*math.sin(a-.91),-2*sway)
            for side,sign in (("L",-1),("R",1)):
                leg(side,h,0,.045*sign,0,angles)
                offset["Thigh."+side]=(-.018*sway,0,0)
        else:
            sway=math.sin(a);h=-.15-.044*math.cos(2*a)
            offset["Hips"]=(.038*sway,h,0)
            angles["Chest"]=(12+2.9*math.sin(2*a-.48),-10*math.sin(a+.15),-4.1*sway)
            angles["Head"]=(-8-2.3*math.sin(2*a-.69),7*math.sin(a-.05),3.1*sway)
            for side,sign in (("L",-1),("R",1)):
                cycle=(phase+(.5 if side=="L" else 0))%1
                c=2*pi*cycle
                # During stance the ankle moves backwards by exactly the
                # animated root's forward travel. Swing starts and ends at the
                # stance velocity so touchdowns do not halt either ankle.
                if cycle<=.5:
                    z=stance_travel*(.5-2*cycle)
                    lift=0.
                else:
                    u=2*cycle-1
                    z=stance_travel*(-.5+6*u*u-4*u**3-u)
                    lift=math.sin(pi*u)**2
                leg(side,h,.188*lift,z,-14*lift*math.sin(c-.72),angles)
                offset["Thigh."+side]=(-.038*sway,0,0)
                arm=math.cos(c-.17)
                angles["Upper."+side]=(-16+arm*(20 if side=="R" else 33),sign*(-5+3*arm),-sign*(6+3*arm))
                angles["Fore."+side]=(-33-12*math.cos(c-.38),0,-2*sign)
                angles["Hand."+side]=(-4+6*math.sin(c-.5),0,2*sign)
            angles["Idol"]=(9+7*math.cos(a-.58),3*math.sin(a-.61),-4+3*math.sin(a-.32))
            angles["Braids"]=(-12-6*math.sin(2*a-.85),-7*math.sin(a-.55),4*math.sin(a-.37))
            angles["Sash"]=(-17+6*math.sin(2*a-1.08),9*math.sin(a-.77),-8*math.sin(a-.61))
    return [(p+vec(offset.get(n,(0,0,0))),rot(*angles.get(n,(0,0,0)))) for n,_,p in bones]

def text(f,s):
    b=s.encode();assert len(b)<128;f.write(bytes([len(b)])+b)
def floats(f,*values):f.write(struct.pack("<"+"f"*len(values),*values))
def integer(f,v):f.write(struct.pack("<i",v))
def normals(vs,fs):
    ns=[vec((0,0,0)) for _ in vs]
    for a,b,c in fs:
        n=(vs[b]-vs[a]).cross(vs[c]-vs[a])
        for idx in (a,b,c):ns[idx]+=n
    return [n.normalized() for n in ns]
def binary():
    with (dest/"IllaoiArt.bin").open("wb") as f:
        integer(f,0x31534156);integer(f,len(bones))
        for n,parent,p in bones:text(f,n);integer(f,bi[parent] if parent else -1);floats(f,*p,0,0,0,1)
        integer(f,len(materials))
        for m in materials:
            text(f,m);hx=palette[m];floats(f,*[int(hx[i:i+2],16)/255 for i in (0,2,4)])
            verts=[];idx=[]
            for (b,mat),(vs,fs) in geometry.items():
                if mat!=m:continue
                start=len(verts);ns=normals(vs,fs)
                verts.extend((p-world[b],n,bi[b]) for p,n in zip(vs,ns))
                idx.extend(start+i for face in fs for i in face)
            integer(f,len(verts))
            for p,n,boneidx in verts:floats(f,*p,*n);integer(f,boneidx)
            integer(f,len(idx));f.write(struct.pack("<"+"i"*len(idx),*idx))
        integer(f,len(actions))
        for n,last in actions.items():
            text(f,n);floats(f,30);integer(f,last+1)
            for frame in range(last+1):
                for p,q in pose(n,frame):floats(f,*p,q.x,q.y,q.z,q.w)
binary()
def render():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    mats={}
    for name,hx in palette.items():
        mat=bpy.data.materials.new(name)
        def linear(k):
            s=int(hx[k:k+2],16)/255
            return s/12.92 if s<=.04045 else ((s+.055)/1.055)**2.4
        rgba=tuple(linear(k) for k in (0,2,4))+(1,)
        mat.diffuse_color=rgba;mat.use_nodes=True
        shader=mat.node_tree.nodes.get("Principled BSDF")
        shader.inputs["Base Color"].default_value=rgba
        shader.inputs["Roughness"].default_value=.43 if name.startswith(("Brass","Gold","Oxide")) else .73
        shader.inputs["Specular IOR Level"].default_value=.24
        shader.inputs["Metallic"].default_value=.58 if name.startswith(("Brass","Gold")) else .12
        if name.startswith("Lumen"):
            shader.inputs["Emission Color"].default_value=rgba;shader.inputs["Emission Strength"].default_value=.4
        mats[name]=mat
    transforms={}
    for (bone,parent,_),(p,q) in zip(bones,pose("Idle",0)):
        local=Matrix.Translation(p)@q.to_matrix().to_4x4()
        transforms[bone]=transforms[parent]@local if parent else local
    for (bone,mat),(vs,fs) in geometry.items():
        verts=[]
        for p in vs:
            x,y,z=transforms[bone]@(p-world[bone]);verts.append((x,-z,y))
        mesh=bpy.data.meshes.new(bone+" "+mat);mesh.from_pydata(verts,[],fs);mesh.update()
        obj=bpy.data.objects.new(mesh.name,mesh)
        bpy.context.collection.objects.link(obj);obj.data.materials.append(mats[mat])
        for face in mesh.polygons:face.use_smooth=True
    scene=bpy.context.scene;scene.render.engine="CYCLES";scene.cycles.samples=24
    scene.world.use_nodes=True;scene.world.node_tree.nodes["Background"].inputs[0].default_value=(.035,.098,.102,1)
    scene.world.node_tree.nodes["Background"].inputs[1].default_value=.58
    def aim(obj,where):obj.rotation_euler=(vec(where)-obj.location).to_track_quat("-Z","Y").to_euler()
    focus=(0,-.04,1.91)
    for name,pos,rgb,power,size in (("softbox",(-3,-4,5),(1,.81,.64),520,3),("sea rim",(2,2,3),(.32,.88,1),630,2),("eye fill",(2,-3,2),(1,.86,.8),230,2)):
        lamp=bpy.data.lights.new(name,"AREA");lamp.energy=power;lamp.color=rgb;lamp.shape="DISK";lamp.size=size
        obj=bpy.data.objects.new(name,lamp);bpy.context.collection.objects.link(obj);obj.location=pos;aim(obj,focus)
    cam=bpy.data.cameras.new("Portrait");obj=bpy.data.objects.new("Portrait",cam)
    bpy.context.collection.objects.link(obj);scene.camera=obj;cam.type="ORTHO"
    obj.location=(1.05,-4.6,2.33);aim(obj,focus);cam.ortho_scale=1.04
    scene.render.resolution_x=512;scene.render.resolution_y=512;scene.render.resolution_percentage=100
    scene.render.image_settings.file_format="PNG";scene.render.filepath=str(dest/"portrait.png")
    bpy.ops.render.render(write_still=True)
render()
