"""Wharf carpentry, container corner castings and water surfaces in stage-local metres."""
from stage_mesh import UP, X, Z, add, blend, dye, noise, polar, mul, unit, cross
import math
import numpy as np

WOOD=(.57,.40,.28)
WET=(.32,.37,.31)
IRON=(.49,.54,.56)
CONCRETE=(.73,.73,.68)
PAINT=[(.47,.28,.20),(.26,.48,.49),(.43,.50,.54),(.63,.43,.25)]
CARGO_LENGTH,CARGO_DEPTH,CARGO_HEIGHT=3.04,1.24,1.22
YARDS=[("West",-6.49,4.93,2,0),("WestRear",-6.49,6.40,2,2),
       ("East",5.52,4.65,2,1),("EastRear",5.52,6.13,3,2)]
QUAY_WATER=-.70
DOHYO_WATER=-1.01

def water_grid(s,day):
    y=DOHYO_WATER if day else QUAY_WATER
    inner=list(np.linspace(-16,16,73))
    x=[-47,-37,-29,-23,-19]+inner+[19,23,29,37,47]
    z=x if day else list(np.linspace(2.70,13.7,32))+[15,17,20,25,33,42]
    s.group("WaterSurface")
    for xa,xb in zip(x,x[1:]):
        for za,zb in zip(z,z[1:]):
            s.face([(xa,y,za),(xa,y,zb),(xb,y,zb),(xb,y,za)],'water',(1,1,1),UP)
    s.group("Structure")

def piles(s,p,wood=True):
    x,_,z=p
    if wood:
        s.lathe((x,-1.96,z),UP,[(0,.142),(.87,.152),(1.10,.151),(1.27,.16),(1.42,.147)],'wood',WOOD,13)
        s.lathe((x,-1.13,z),UP,[(0,.154),(.13,.156),(.16,.154)],'basalt',WET,13)
    else:
        s.box((x,-.93,z),(.43,1.22,.44),'masonry',CONCRETE,.038)
        s.box((x,-.71,z),(.443,.21,.453),'basalt',WET,.015)

def platforms(s):
    # The trimmed corners let the water enter the frame under the outer galleries.
    # Every board end bears on a waler; the drums and the roof piers share this sill level.
    for i in range(31):
        x=(i-15)*.355
        half_z=4.83-.57*max(0,abs(x)-3.76)
        s.box((x,-.660,0),(.349,.16,2*half_z),'wood',dye(WOOD,.79+.34*noise(i)),.011)
    for z in (-4.30,-2.30,0,2.30,4.30):
        s.box((0,-.835,z),(10.25,.22,.19),'wood',WOOD,.018)
        for x in (-4.72,-2.4,0,2.4,4.72):
            piles(s,(x,0,z))
    # The four pillars used to terminate above the boards beyond the earthen ring.
    for x in (-3.98,3.98):
        for z in (-3.98,3.98):
            s.lathe((x,-.583,z),UP,[(0,.47),(.085,.48),(.125,.41),(.36,.38),(.42,.41),(.439,.40),(.439,0)],'basalt',CONCRETE,24)
    for i in range(4):
        a=.18+i*math.pi/2
        r=polar(1,a);side=unit(cross(UP,r))
        def p(x,y,z):return add(mul(r,z),add(mul(side,x),(0,y,0)))
        # One narrow gangway and a larger platform for the timber festival stall.
        for j in range(13):
            z=4.36+j*.239
            s.beam(p(-.61,-.657,z),p(.61,-.657,z),.231,.154,'wood',dye(WOOD,.86+.24*noise(17*j+i)),.010,r)
        for j in range(11):
            z=6.69+j*.215
            s.beam(p(-2.12,-.661,z),p(2.12,-.661,z),.209,.154,'wood',dye(WOOD,.85+.27*noise(40*i+j)),.010,r)
        for x in (-1.94,1.94):
            s.beam(p(x,-.84,6.54),p(x,-.84,8.99),.21,.24,'wood',WOOD,.019,side)
            for z in (6.72,8.71):piles(s,p(x,0,z))
            s.beam(p(x,-1.65,6.78),p(x,-.86,8.65),.11,.12,'wood',WET,.012,side)
        for x in (-.48,.48):
            s.beam(p(x,-.83,4.24),p(x,-.83,7.53),.14,.22,'wood',WOOD,.012,side)
            piles(s,p(x,0,5.95))

def apron(s,west):
    sign=-1 if west else 1
    outer=9.00*sign;inner=3.58*sign;center=(outer+inner)/2
    group='WestApron' if west else 'EastApron'
    s.group(group)
    s.box((center,-.235,5.88),(abs(outer-inner),.47,5.62),'masonry',CONCRETE,.033)
    for i in range(6):
        z=3.24+i*1.02
        s.box((inner,-.27,z),(.20,.52,.96),'basalt',(.56,.60,.59),.025)
        s.box((inner-.071*sign,-.07,z),(.082,.082,.94),'iron',IRON,.010)
        if i%2==0:
            piles(s,(inner+sign*.26,0,z+.21),False)
            s.box((inner-.108*sign,-.43,z+.20),(.15,.69,.21),'iron',(.27,.31,.31),.031)
    for x in [center,outer-sign*.38]:
        for z in [3.45,5.90,8.31]:piles(s,(x,0,z),False)
    s.group('Structure')

def container(s,label,x,z,bottom,paint):
    l=CARGO_LENGTH;d=CARGO_DEPTH;h=CARGO_HEIGHT
    s.group(label,(x,bottom,z))
    def p(u,y,v):return (x+u,bottom+y,z+v)
    clr=PAINT[paint%len(PAINT)]
    steel='iron'
    # Corner fittings carry the stack; the recessed panels and roof sit between them.
    for a in (-1,1):
        for b in (-1,1):
            cx=a*(l/2-.066);cz=b*(d/2-.061)
            s.beam(p(cx,.116,cz),p(cx,h-.116,cz),.112,.105,steel,dye(clr,.75),.014)
            for y in [0,h-.115]:
                s.box(p(cx,y+.0575,cz),(.132,.115,.122),steel,(.48,.53,.53),.012)
                s.box(p(cx,y+.058,cz+b*.062),(.066,.036,.003),steel,(.15,.19,.20),.001)
        for y in [.069,h-.072]:
            s.beam(p(-l/2+.125,y,a*(d/2-.048)),p(l/2-.125,y,a*(d/2-.048)),.088,.123,steel,clr,.012,Z)
        # Pressed steel siding: each vertical flute has return folds and a shallow trough.
        for j in range(16):
            pitch=(l-.25)/16
            start=-l/2+.125+j*pitch
            cross_section=[(0,.069),(.16,.069),(.32,.030),(.68,.030),(.84,.069),(1,.069)]
            for (t,dep),(tt,dd) in zip(cross_section,cross_section[1:]):
                xa=start+t*pitch;xb=start+tt*pitch
                s.face([p(xa,.119,a*(d/2-dep)),p(xb,.119,a*(d/2-dd)),p(xb,h-.122,a*(d/2-dd)),p(xa,h-.122,a*(d/2-dep))],steel,dye(clr,.90+.10*noise(j)),(0,0,a))
    s.box(p(0,h-.071,0),(l-.16,.084,d-.14),steel,dye(clr,.92),.021)
    for j in range(14):
        xx=-1.29+j*.196
        s.beam(p(xx,h-.027,-.46),p(xx,h-.027,.46),.056,.030,steel,clr,.009,X)
    for end in [-1,1]:
        xx=end*(l/2-.043)
        for leaf in [-1,1]:
            zz=leaf*.273
            s.box(p(xx,h*.50,zz),(.049,h-.21,.53),steel,dye(clr,1.06),.027)
            for bar in [-1,1]:
                k=zz+bar*.163;xxbar=xx+end*.051
                s.pipe([p(xxbar,.15,k),p(xxbar,h-.16,k)],.018,steel,(.59,.64,.64),8)
                for yy in [.24,.72,1.00]:
                    s.box(p(xxbar,yy,k),(.054,.037,.069),steel,IRON,.007)
                s.pipe([p(xxbar,.42,k),p(xxbar+end*.022,.397,k+leaf*.089)],.012,steel,IRON,7)
    # A small seam under the door separates the twin doors from the lower sill.
    s.group('Structure')

def cargo_wharves(s):
    apron(s,True);apron(s,False)
    for name,x,z,count,swatch in YARDS:
        for level in range(count):
            container(s,'Cargo'+name+str(level),x,z,level*CARGO_HEIGHT,swatch+level)
    water_grid(s,False)

def quay_crane(s):
    base = (-4.30,0,6.03)
    rust, ochre, pins = (.64,.30,.17), (.87,.55,.25), (.78,.62,.38)
    cap_top = 2.99
    def p(x,y,z): return add(base,(x,y,z))
    def leg(x,z,t):
        return blend(p(x*.44,.04,z*.56),p(x*.34,cap_top-.12,z*.38),t)

    # Four feet fit between the stacked containers and the water's edge.
    s.group('CraneTower',base)
    for x in (-1,1):
        for z in (-1,1):
            s.box(p(x*.44,.03,z*.56),(.38,.06,.38),'iron',IRON,.012)
            for dx in (-.135,.135):
                for dz in (-.135,.135):
                    s.lathe(p(x*.44+dx,.059,z*.56+dz),UP,[(0,.028),(.024,.028),(.024,0)],'brass',pins,6)
            s.beam(leg(x,z,0),leg(x,z,1),.18,.18,'iron',rust,.023,X)
    for side in (-1,1):
        for low,high in [(0,.48),(.48,1)]:
            s.beam(leg(-1,side,high),leg(1,side,high),.10,.12,'iron',rust,.012)
            s.beam(leg(side,-1,high),leg(side,1,high),.10,.12,'iron',rust,.012)
            start = -1 if low==0 else 1
            s.beam(leg(start,side,low),leg(-start,side,high),.085,.095,'iron',rust,.01)
            s.beam(leg(side,start,low),leg(side,-start,high),.085,.095,'iron',rust,.01)

    s.box(p(0,cap_top-.09,0),(1.11,.18,1.09),'iron',rust,.025)
    s.lathe(p(0,cap_top,0),UP,[(0,.46),(.05,.46),(.065,.40),(.13,.40),
                               (.15,.46),(.18,.46),(.18,0)],'iron',IRON,32)
    deck = cap_top+.18+.16
    s.box(p(0,deck-.08,-.12),(1.88,.16,1.48),'iron',ochre,.028)
    cab = p(-.39,deck+.39,-.51)
    s.box(cab,(.96,.78,.54),'iron',(.77,.55,.27),.043)
    for dx in (-.21,.21):
        s.box(add(cab,(dx,.08,-.27)),(.37,.38,.028),'glass',(.29,.64,.61),.012)

    for x in (-.36,-.08):
        s.pipe([p(x,.06,-.66),p(x,deck,-.66)],.021,'iron',IRON,8)
        for t in (.48,1):
            anchor = leg(-1,-1,t)
            s.beam((base[0]+x,anchor[1],anchor[2]),(base[0]+x,anchor[1],base[2]-.66),
                   .035,.035,'iron',IRON,.004)
    for y in np.arange(.20,deck,.27):
        s.pipe([p(-.36,y,-.66),p(-.08,y,-.66)],.017,'iron',IRON,7)

    # The heel pin passes through both tower cheeks and the lower chords of the jib.
    heel = p(.54,deck+.33,0)
    tip = (1.59,4.67,base[2])
    for side in (-1,1):
        s.box(p(.54,deck+.215,side*.375),(.36,.45,.12),'iron',rust,.024)
    s.lathe(heel,Z,[(-.47,0),(-.47,.13),(-.435,.13),(-.435,.087),
                    (.435,.087),(.435,.13),(.47,.13),(.47,0)],'brass',pins,24)

    bays = 10
    def joint(i,upper,side):
        t = i/bays
        return add(blend(heel,tip,t),(0,(.50-.26*t) if upper else 0,side*(.275-.095*t)))

    # Tension pendants carry the outreach back to a kingpost on the machinery deck.
    for side in (-1,1):
        crown = p(-.24,deck+1.84,side*.24)
        for foot in (-.77,.16):
            s.beam(p(foot,deck-.018,side*.22),crown,.105,.12,'iron',rust,.013)
        s.pipe([crown,joint(6,True,side)],.025,'iron',IRON,8)
    s.lathe(p(-.24,deck+1.84,0),Z,[(-.32,0),(-.32,.075),(.32,.075),(.32,0)],'brass',pins,18)

    s.group('CraneJib',heel)
    for side in (-1,1):
        for upper in (False,True):
            s.beam(joint(0,upper,side),joint(bays,upper,side),.115,.12,'iron',ochre,.014,Z)
        for i in (0,bays):
            s.beam(joint(i,False,side),joint(i,True,side),.12,.13,'iron',ochre,.014)
        for i in range(bays):
            upper = i%2==0
            s.beam(joint(i,upper,side),joint(i+1,not upper,side),.068,.08,'iron',(.72,.45,.25),.009,Z)
    for i in range(0,bays+1,2):
        for upper in (False,True):
            s.beam(joint(i,upper,-1),joint(i,upper,1),.068,.078,'iron',ochre,.009)
        if i<bays:
            s.beam(joint(i,True,-1),joint(i+2,True,1),.055,.06,'iron',ochre,.008)

    # A fixed head sheave and two rope falls share the swing pivot of the moving block.
    s.lathe(tip,Z,[(-.26,0),(-.26,.067),(.26,.067),(.26,0)],'iron',IRON,20)
    sheave = [(-.085,0),(-.085,.14),(-.055,.14),(-.038,.111),(.038,.111),
              (.055,.14),(.085,.14),(.085,0)]
    s.lathe(tip,Z,sheave,'brass',pins,26)
    s.group('CraneTackle',tip)
    block = add(tip,(0,-1.24,0))
    for dx in (-.114,.114):
        s.pipe([add(tip,(dx,0,0)),add(block,(dx,0,0))],.014,'iron',IRON,8)
    s.lathe(block,Z,sheave,'brass',pins,26)
    for side in (-1,1):
        s.box(add(block,(0,-.05,side*.089)),(.235,.26,.028),'iron',ochre,.013)
    s.lathe(block,Z,[(-.118,0),(-.118,.046),(.118,.046),(.118,0)],'iron',IRON,16)
    s.box(add(block,(0,-.15,0)),(.14,.08,.19),'iron',rust,.012)
    hook = [(0,-.17),(0,-.28),(.018,-.33),(.061,-.362),(.11,-.359),(.15,-.326),(.167,-.264)]
    s.pipe([add(block,(x,y,0)) for x,y in hook],.034,'iron',IRON,12)
    s.group('Structure')

