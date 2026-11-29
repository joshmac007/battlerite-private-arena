"""Vesper the Bellkeeper. Original mesh built in Blender space, facing -Y."""
from math import sin, cos, pi, sqrt
import bpy
from mathutils import Vector, Quaternion

TAU=2*pi
palette={
    "Midnight enamel":("14263B",.35,.29),"Deep indigo":("262740",.12,.43),
    "Teal velvet":("126168",.14,.41),"Sea silk":("238A84",.23,.33),
    "Shadow silk":("133F49",.14,.45),"Sole leather":("302833",.05,.48),
    "Oxide bronze":("70492F",.65,.33),"Brass aged":("B78746",.67,.33),
    "Gold edge":("EBC879",.66,.28),"Porcelain":("EEE6C9",.12,.29),
    "Ivory shadow":("B7B898",.18,.32),"Scarlet cord":("AB453B",.12,.43),
    "Lumen mint":("72FFE1",.22,.20),"Lumen amber":("FFC45D",.25,.22),
    "Eye lacquer":("111728",.28,.22)}

def linear(x):
    x=int(x,16)/255
    return x/12.92 if x<=.04045 else ((x+.055)/1.055)**2.4

def make_materials():
    mats={}
    for name,(hx,metal,rough) in palette.items():
        m=bpy.data.materials.new(name); m.use_nodes=True
        c=tuple(linear(hx[n:n+2]) for n in (0,2,4))+(1,)
        m.diffuse_color=c
        bs=m.node_tree.nodes.get("Principled BSDF");bs.inputs["Base Color"].default_value=c
        bs.inputs["Metallic"].default_value=metal;bs.inputs["Roughness"].default_value=rough
        if name.startswith("Lumen"):
            bs.inputs["Emission Color"].default_value=c;bs.inputs["Emission Strength"].default_value=1.5
        mats[name]=m
    return mats

V=[]; F=[]; FM=[]; SM=[]; OWN=[]
def mesh(bone,verts,faces,mat,smooth=False):
    off=len(V);V.extend([tuple(v) for v in verts]);OWN.extend([bone]*len(verts))
    for i,face in enumerate(faces):
        F.append(tuple(off+j for j in face));FM.append(mat if isinstance(mat,str) else mat[i]);SM.append(smooth)

def shell(bone,rings,mat,smooth=True,closed=True):
    n=len(rings[0]); faces=[]; ms=[]
    for j in range(len(rings)-1):
        for i in range(n if closed else n-1):
            faces.append((j*n+i,j*n+(i+1)%n,(j+1)*n+(i+1)%n,(j+1)*n+i))
            ms.append(mat if isinstance(mat,str) else mat[min(j,len(mat)-1)])
    if closed:
        faces.extend([tuple(reversed(range(n))),tuple((len(rings)-1)*n+i for i in range(n))])
        ms.extend([ms[0],ms[-1]])
    mesh(bone,[v for row in rings for v in row],faces,ms,smooth)

def loft(b,sections,mat,n=24,smooth=True,phase=0):
    # z, x-radius, y-radius, centre x, centre y
    shell(b,[[ (x+rx*cos(i*TAU/n+phase),y+ry*sin(i*TAU/n+phase),z) for i in range(n)]
             for z,rx,ry,x,y in sections],mat,smooth)

def bulb(b,center,scale,mat,n=18,k=10,smooth=True):
    x,y,z=center;rx,ry,rz=scale
    loft(b,[(z+rz*sin(-pi/2+j*pi/k),rx*max(.005,cos(-pi/2+j*pi/k)),ry*max(.005,cos(-pi/2+j*pi/k)),x,y) for j in range(k+1)],mat,n,smooth)

def rod(b,points,radii,mat,n=9,smooth=True):
    ps=[Vector(v) for v in points]; rings=[]
    prev=None
    for i,p in enumerate(ps):
        d=(ps[min(i+1,len(ps)-1)]-ps[max(0,i-1)]).normalized()
        if prev is None:
            a=d.cross(Vector((0,1,0)))
            if a.length<.1:a=d.cross(Vector((1,0,0)))
        else:a=prev-prev.dot(d)*d
        a.normalize();prev=a;v=d.cross(a).normalized()
        r=radii[i] if isinstance(radii,(list,tuple)) else radii
        rings.append([p+(a*cos(j*TAU/n)+v*sin(j*TAU/n))*r for j in range(n)])
    shell(b,rings,mat,smooth)

def plaque(b,outline,center,mat,trim=None):
    pts=[Vector(p) for p in outline];c=Vector(center)
    # Orient the front toward -Y for costume appliques.
    if (pts[1]-pts[0]).cross(c-pts[0]).y>0:pts.reverse()
    n=len(pts); inner=[p.lerp(c,.13)+Vector((0,-.003,0)) for p in pts]
    faces=[(i,(i+1)%n,n+(i+1)%n,n+i) for i in range(n)]+[(n+i,n+(i+1)%n,2*n) for i in range(n)]
    mesh(b,pts+inner+[c],faces,[trim or mat]*n+[mat]*n)

def gem(b,x,y,z,w,h,mat="Lumen mint",frame="Gold edge"):
    p=[(x,y,z+h),(x+w*.75,y,z+h*.23),(x+w,y,z-h*.04),(x,y,z-h),(x-w,y,z-h*.04),(x-w*.75,y,z+h*.23)]
    plaque(b,p,(x,y-w*.39,z),mat,frame)

def taper(b,p,q,r,s,mat):
    rod(b,[p,q],[r,s],mat,14)

def body():
    loft("Pelvis",[(.92,.22,.15,0,.025),(1.07,.255,.17,0,0),(1.2,.177,.126,0,0)],"Midnight enamel")
    loft("Spine",[(1.12,.18,.13,0,0),(1.23,.166,.12,0,0),(1.39,.195,.148,0,0),(1.51,.212,.16,0,.01)],"Deep indigo")
    loft("Chest",[(1.40,.19,.145,0,0),(1.54,.25,.177,0,-.004),(1.63,.265,.147,0,0),(1.72,.15,.11,0,0),(1.75,.092,.09,0,0)],"Midnight enamel")
    # Overlapping plates sweep toward the sternum.
    for s in (-1,1):
        p=[(s*.025,-.134,1.68),(s*.18,-.099,1.714),(s*.251,-.115,1.603),(s*.18,-.168,1.50),(s*.055,-.175,1.475)]
        plaque("Chest",p,(s*.14,-.206,1.605),"Teal velvet","Gold edge")
        for j in range(2):
            rod("Chest",[(s*(.07+.018*j),-.181,1.54+j*.015),(s*.15,-.197,1.57+j*.017),(s*.20,-.163,1.61+j*.016)],.005,"Brass aged",6)
    # Front lappet is a long, sculpted kite with an inset tracer.
    for z,w,depth in [(1.16,.128,.163),(.99,.152,.185),(.82,.142,.205)]:
        plaque("Pelvis",[(-w,-depth,z),(w,-depth,z),(w*.78,-depth-.011,z-.145),(0,-depth-.025,z-.208),(-w*.78,-depth-.011,z-.145)],
               (0,-depth-.047,z-.069),"Teal velvet","Brass aged")
    gem("Pelvis",0,-.256,.799,.046,.078,"Ivory shadow")
    for z,rx,ry,h,material in [(1.17,.207,.154,.043,"Gold edge"),(1.135,.221,.164,.06,"Oxide bronze"),(1.106,.218,.163,.016,"Gold edge")]:
        loft("Pelvis",[(z-h/2,rx,ry,0,0),(z+h/2,rx,ry,0,0)],material)
    gem("Pelvis",0,-.177,1.145,.074,.071)
    # High collar and gorget.
    loft("Chest",[(1.657,.191,.146,0,.011),(1.686,.179,.122,0,0),(1.755,.135,.105,0,0),(1.782,.132,.106,0,0)],["Brass aged","Shadow silk","Gold edge"])
    gem("Chest",0,-.164,1.67,.055,.071)
    for side in (-1,1):
        rod("Chest",[(0,-.161,1.672),(side*.071,-.171,1.64),(side*.17,-.151,1.64),(side*.254,-.09,1.69)],.011,"Gold edge")
    # Split side surcoat. Alternating ridges give the silk volume from overhead.
    for s,tag in [(1,"L"),(-1,"R")]:
        b="Cape."+tag
        for idx,mid in enumerate([-.50,.03,.59,1.10]):
            def panel(t,u):
                ang=mid+u*.29
                rx=.20+.126*t;ry=.16+.12*t
                radius=1+(.05 if abs(u)<.01 else 0)*sin(pi*t)
                return (s*rx*cos(ang)*radius,ry*sin(ang)+.025+.085*t*t,1.185-.62*t-.105*t*(1-u*u)-.035*idx*t)
            rings=[[panel(t,u) for u in [-1,-.52,0,.52,1]] for t in [0,.30,.76,.94,1]]
            for j in range(4):
                for i in range(4):
                    a=rings[j][i];c=rings[j+1][i+1]
                    mesh(b,[a,rings[j][i+1],c,rings[j+1][i]],[(0,1,2,3)],"Gold edge" if j==3 else ("Sea silk" if idx==0 and i<2 else "Teal velvet" if idx%2==0 else "Shadow silk"))
            rod(b,[panel(t,-1) for t in [0,.3,.76,1]],.0065,"Brass aged",6)
        # Long fluttering cape streamer, not tied into either leg.
        pts=[(s*.084,.15,1.57),(s*.17,.23,1.33),(s*.25,.287,.93),(s*.34,.32,.58),(s*.43,.375,.40)]
        widths=[.11,.11,.085,.065,.004]
        rows=[[(x+s*u*w,y+abs(u)*.012,z) for u in [-1,0,1]] for (x,y,z),w in zip(pts,widths)]
        shell(b,rows,["Shadow silk","Teal velvet","Sea silk","Gold edge"],False,False)

def head():
    b="Head"
    loft(b,[(1.746,.117,.107,0,.012),(1.82,.183,.164,0,.016),(1.97,.211,.183,0,.024),(2.092,.18,.16,0,.035),(2.146,.092,.093,0,.061),(2.178,.018,.023,0,.092)],"Shadow silk",32)
    # Porcelain mask with actual cheek planes and a pointed chin.
    sections=[(1.785,.033,.039,-.14),(1.82,.091,.050,-.14),(1.885,.139,.081,-.12),(1.965,.16,.105,-.096),(2.04,.15,.096,-.084),(2.091,.088,.056,-.082)]
    loft(b,[(z,x,y,0,cy) for z,x,y,cy in sections],"Porcelain",30)
    for s in (-1,1):
        # Raised hood welt with gold piping. The face stays fully open.
        ps=[(s*.018,-.159,2.101),(s*.096,-.156,2.075),(s*.166,-.133,2.029),(s*.177,-.125,1.962),(s*.16,-.122,1.88),(s*.101,-.116,1.81)]
        rod(b,ps,[.024,.024,.027,.028,.027,.021],"Midnight enamel",11)
        rod(b,[(x,y-.018,z+.002) for x,y,z in ps],.007,"Gold edge",7)
        outline=[(s*.018,-.208,1.978),(s*.065,-.209,1.994),(s*.14,-.161,2.004),(s*.121,-.179,1.967),(s*.065,-.205,1.951),(s*.027,-.212,1.959)]
        plaque(b,outline,(s*.072,-.219,1.975),"Eye lacquer","Brass aged")
        rod(b,[(s*.041,-.219,1.968),(s*.074,-.22,1.978),(s*.115,-.196,1.987)],[.004,.007,.002],"Lumen mint",7)
        # Inlaid porcelain face lines follow the cheek into the chin.
        rod(b,[(s*.125,-.172,1.953),(s*.108,-.183,1.923),(s*.072,-.197,1.906),(s*.041,-.194,1.862)],[.003,.004,.003,.0015],"Oxide bronze",6)
        rod(b,[(s*.135,-.162,1.951),(s*.12,-.174,1.92),(s*.098,-.182,1.904)],[.003,.004,.001],"Brass aged",6)
    plaque(b,[(-.026,-.207,1.962),(.024,-.207,1.962),(.030,-.191,1.92),(0,-.225,1.906),(-.025,-.198,1.92)],(0,-.239,1.929),"Porcelain","Ivory shadow")
    rod(b,[(-.045,-.189,1.869),(0,-.201,1.861),(.045,-.189,1.869)],[.002,.004,.002],"Oxide bronze",7)
    gem(b,0,-.196,2.035,.028,.047)
    # Tuning-fork crown, graduating from bronze roots to ivory horn tips.
    for s in (-1,1):
        ps=[(s*.107,.044,2.035),(s*.194,.049,2.106),(s*.238,.054,2.195),(s*.231,.058,2.274),(s*.191,.06,2.348)]
        rod(b,ps,[.040,.038,.027,.016,.001],["Oxide bronze","Brass aged","Gold edge","Porcelain"],10)
        rod(b,[(s*.157,.065,2.06),(s*.252,.088,2.125),(s*.282,.114,2.19),(s*.28,.13,2.226)],[.027,.027,.015,.001],"Brass aged",8)
        # Hood tails and small bells at each cheek.
        ps=[(s*.173,-.015,1.967),(s*.193,-.035,1.848),(s*.198,-.044,1.777)]
        rod(b,ps,[.027,.016,.005],"Scarlet cord",9)
        handbell(b,s*.198,-.044,1.759,.045)
    gem(b,0,.035,2.167,.042,.08,"Lumen mint")

def handbell(b,x,y,z,size):
    # z is the crown; profile folds back inside the bell to make a true hollow mouth.
    sections=[(-.83,.73),(-.78,.89),(-.73,1.0),(-.62,.96),(-.55,.81),(-.24,.64),(.12,.54),(.34,.44),(.44,.20)]
    loft(b,[(z+t*size,rx*size,rx*size,x,y) for t,rx in sections],["Eye lacquer","Gold edge","Brass aged","Gold edge","Teal velvet","Brass aged","Teal velvet","Brass aged"],32)
    # Mouth, rim moulding, suspended clapper.
    loft(b,[(z-.83*size,.94*size,.94*size,x,y),(z-.79*size,size,size,x,y),(z-.755*size,size,size,x,y)],["Oxide bronze","Gold edge"],32)
    bulb(b,(x,y,z-.87*size),(.235*size,.235*size,.265*size),"Lumen amber",14,8)

def limbs():
    for s,tag in [(1,"L"),(-1,"R")]:
        th="Thigh."+tag;sh="Shin."+tag;ft="Foot."+tag
        up="UpperArm."+tag;fo="Forearm."+tag;ha="Hand."+tag
        loft(th,[(.672,.095,.089,s*.173,-.016),(.78,.116,.112,s*.167,.008),(.995,.128,.128,s*.14,.016),(1.102,.107,.11,s*.13,.025)],"Deep indigo",20)
        loft(sh,[(.196,.073,.085,s*.197,.016),(.27,.085,.098,s*.195,0),(.50,.10,.10,s*.187,-.002),(.646,.09,.09,s*.175,-.014),(.706,.087,.084,s*.173,-.02)],["Sole leather","Midnight enamel","Teal velvet","Brass aged"],20)
        plaque(sh,[(s*.175,-.107,.69),(s*.245,-.09,.611),(s*.222,-.11,.403),(s*.197,-.095,.275),(s*.14,-.095,.482),(s*.11,-.094,.60)],(s*.178,-.143,.544),"Brass aged","Gold edge")
        gem(sh,s*.175,-.133,.632,.033,.044,"Sea silk")
        loft(ft,[(.035,.099,.172,s*.196,-.052),(.063,.102,.176,s*.196,-.055),(.113,.10,.171,s*.195,-.061),(.188,.084,.108,s*.194,-.006),(.241,.076,.092,s*.196,0)],["Sole leather","Brass aged","Midnight enamel","Sole leather"],20)
        plaque(ft,[(s*.194,-.194,.125),(s*.255,-.122,.117),(s*.249,-.072,.166),(s*.194,-.079,.202),(s*.139,-.117,.156)],(s*.195,-.164,.178),"Teal velvet","Brass aged")
        # Padded underarm, segmented arm bracers, articulated fingers.
        taper(up,(s*.262,.002,1.624),(s*.443,-.025,1.404),.09,.07,"Deep indigo")
        bulb(up,(s*.325,-.003,1.616),(.157,.149,.116),"Midnight enamel",22)
        for j in range(3):
            x=s*(.315+.047*j);z=1.704-.055*j
            plaque(up,[(x-s*.073,-.09,z),(x+s*.07,-.056,z+.02),(x+s*.093,-.10,z-.044),(x+s*.079,-.128,z-.11),(x-s*.068,-.145,z-.063)],
                   (x,-.163,z-.035),"Teal velvet" if j%2==0 else "Shadow silk","Gold edge")
        bulb(up,(s*.302,-.122,1.68),(.044,.026,.046),"Gold edge",12,7)
        taper(fo,(s*.448,-.024,1.415),(s*.547,-.14,1.224),.077,.063,"Sole leather")
        rod(fo,[(s*.443,-.024,1.414),(s*.457,-.051,1.383),(s*.522,-.119,1.27),(s*.548,-.144,1.22)],
            [.092,.089,.083,.063],["Gold edge","Teal velvet","Brass aged"],13)
        gem(fo,s*.507,-.168,1.307,.027,.065,"Porcelain")
        bulb(ha,(s*.56,-.154,1.198),(.082,.071,.081),"Midnight enamel",16)
        for i in range(4):
            x=s*(.525+.022*i);z=1.194-.007*abs(i-1)
            rod(ha,[(x,-.196,z),(x+s*.009,-.222,z-.038),(x+s*.012,-.206,z-.064)],[.014,.015,.011],["Brass aged","Midnight enamel"],8)
        rod(ha,[(s*.514,-.153,1.217),(s*.492,-.192,1.199),(s*.505,-.21,1.175)],[.023,.02,.013],"Brass aged",8)
    # Staff-fork gripped in the left hand, raked out to clear the head and shoulders.
    b="Hand.L"
    ps=[(.474,-.16,.927),(.54,-.178,1.125),(.588,-.189,1.265),(.675,-.203,1.514),(.701,-.207,1.573)]
    rod(b,ps,[.022,.028,.028,.027,.044],["Brass aged","Scarlet cord","Oxide bronze","Gold edge"],12)
    for i in range(5):
        z=1.06+.028*i;x=.52+(z-1.06)*.33
        rod(b,[(x,-.174,z),(x+.004,-.175,z+.012)],[.032,.031],"Gold edge",10)
    for s in (-1,1):
        ps=[(.7,-.204,1.552),(.7+s*.081,-.207,1.602),(.72+s*.089,-.208,1.676),(.766+s*.091,-.211,1.812),(.776+s*.085,-.212,1.848)]
        rod(b,ps,[.033,.032,.025,.023,.009],["Brass aged","Gold edge","Brass aged","Porcelain"],8)
    gem(b,.704,-.247,1.586,.034,.050)
    b="Bell"; x,y,z=-.57,-.18,.986;size=.273
    handbell(b,x,y,z,size)
    # Handle arch, bands, engraved arched windows and rivets around bell flank.
    rod(b,[(x-.059,y,z+.096),(x-.067,y,z+.164),(x-.045,y,z+.216),(x+.033,y,z+.221),(x+.064,y,z+.17),(x+.055,y,z+.096)],.022,"Gold edge",12)
    for h,r in [(-.43,.75),(.11,.55)]:
        loft(b,[(z+h*size,r*size,r*size,x,y),(z+(h+.033)*size,(r+.013)*size,(r+.013)*size,x,y)],"Gold edge",32)
    for i in range(10):
        a=i*TAU/10
        def on(t,h,r):return (x+cos(a+t)*size*r,y+sin(a+t)*size*r,z+size*h)
        rod(b,[on(-.20,-.50,.815),on(-.11,-.27,.677),on(0,-.045,.60),on(.11,-.27,.677),on(.20,-.50,.815)],[.004,.006,.007,.006,.004],"Gold edge",6)
        bulb(b,on(0,-.31,.718),(.012,.012,.018),"Lumen mint",8,5)

def rig():
    bones={}
    def add(n,h,t,p=None):bones[n]=(h,t,p)
    add("Root",(0,0,0),(0,0,.16))
    add("Pelvis",(0,0,1.03),(0,0,1.19),"Root");add("Spine",(0,0,1.19),(0,0,1.43),"Pelvis")
    add("Chest",(0,0,1.43),(0,0,1.715),"Spine");add("Head",(0,0,1.715),(0,0,2.1),"Chest")
    for s,tag in [(1,"L"),(-1,"R")]:
        add("UpperArm."+tag,(s*.257,0,1.635),(s*.445,-.025,1.413),"Chest")
        add("Forearm."+tag,(s*.445,-.025,1.413),(s*.548,-.144,1.224),"UpperArm."+tag)
        add("Hand."+tag,(s*.548,-.144,1.224),(s*.571,-.174,1.146),"Forearm."+tag)
        add("Thigh."+tag,(s*.132,.02,1.083),(s*.175,-.015,.69),"Pelvis")
        add("Shin."+tag,(s*.175,-.015,.69),(s*.196,.008,.21),"Thigh."+tag)
        add("Foot."+tag,(s*.196,.008,.21),(s*.196,-.17,.078),"Shin."+tag)
        add("Cape."+tag,(s*.16,.114,1.19),(s*.274,.243,.625),"Spine")
    add("Bell",(-.57,-.18,1.18),(-.57,-.18,.846),"Hand.R")
    arm=bpy.data.armatures.new("Vesper • skeleton");ob=bpy.data.objects.new("Vesper | Bellkeeper",arm);bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active=ob;ob.select_set(True);bpy.ops.object.mode_set(mode='EDIT')
    for n,(h,t,p) in bones.items():
        b=arm.edit_bones.new(n);b.head=h;b.tail=t
        if p:b.parent=arm.edit_bones[p]
    bpy.ops.object.mode_set(mode='OBJECT');return ob

def create():
    bpy.ops.object.select_all(action='SELECT');bpy.ops.object.delete(use_global=False)
    mats=make_materials(); body();head();limbs()
    arm=rig()
    data=bpy.data.meshes.new("Bellkeeper | carved armour and instruments");data.from_pydata(V,[],F);data.update()
    ob=bpy.data.objects.new("Vesper | ceremony armour",data);bpy.context.collection.objects.link(ob)
    for mat in mats.values():data.materials.append(mat)
    idx={name:i for i,name in enumerate(mats)}
    for poly,name,smooth in zip(data.polygons,FM,SM):poly.material_index=idx[name];poly.use_smooth=smooth
    for name in dict.fromkeys(OWN):
        group=ob.vertex_groups.new(name=name);group.add([i for i,b in enumerate(OWN) if b==name],1,'REPLACE')
    ob.parent=arm;mod=ob.modifiers.new("Articulated costume","ARMATURE");mod.object=arm
    return arm,ob
