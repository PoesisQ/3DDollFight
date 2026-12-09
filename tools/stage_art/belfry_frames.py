"""Carpentry, stone bearings, and the rear screen of the playable belfry."""
from stage_mesh import UP, X, Z, TAU, add, dye, noise, polar
import math

OAK=(.67,.43,.24)
END_GRAIN=(.48,.32,.24)
STONE=(.77,.74,.69)
SLATE=(.53,.59,.60)
BRASS=(.86,.67,.40)
GUNMETAL=(.41,.45,.44)

def bell_frame(s):
    cx,cz=-1.43,5.53
    def p(x,y,z):return (cx+x,y,cz+z)
    s.group('BellTrestle')
    for side in (-1,1):
        x=side*.78
        for end in (-1,1):
            z=end*.52
            s.box(p(x,.07,z),(.40,.18,.41),'basalt',SLATE,.035)
            s.box(p(x,.173,z),(.33,.08,.34),'masonry',STONE,.019)
            # Feet splay outwards. Each pair takes the load down from one bearing.
            s.beam(p(x,.19,z),p(x,2.59,end*.105),.176,.187,'wood',OAK,.019)
            s.box(p(x,.30,z*.94),(.20,.084,.215),'iron',GUNMETAL,.012)
        s.beam(p(x,.30,-.50),p(x,.30,.50),.18,.16,'wood',END_GRAIN,.018)
        s.beam(p(x,1.43,-.33),p(x,1.43,.33),.17,.13,'wood',END_GRAIN,.014)
        s.box(p(x,2.55,0),(.31,.19,.62),'wood',OAK,.022)
        s.box(p(x,2.675,0),(.24,.108,.34),'iron',GUNMETAL,.021)
        s.lathe(p(x,2.78,0),X,[(-.118,.145),(-.096,.154),(.091,.154),(.12,.141)],'brass',BRASS,28)
        for dz in (-.13,.13):
            s.lathe(p(x,2.73,dz),UP,[(0,.027),(.036,.027),(.036,0)],'iron',GUNMETAL,6)
    for end in (-1,1):
        z=end*.51
        s.beam(p(-.80,.36,z),p(.80,.36,z),.11,.15,'wood',OAK,.014)
        s.beam(p(-.75,.38,z),p(-.31,.77,z*.81),.11,.12,'wood',OAK,.013)
        s.beam(p(.75,.38,z),p(.31,.77,z*.81),.11,.12,'wood',OAK,.013)
        s.beam(p(-.47,.70,z*.82),p(.47,.70,z*.82),.105,.12,'wood',OAK,.013)
    s.group('BellCasting',p(0,2.78,0))
    s.lathe(p(0,2.78,0),X,[(-.98,.052),(-.95,.074),(-.60,.075),(-.5,.10),(.5,.10),(.60,.075),(.95,.074),(.98,.052),(.98,0)],'iron',GUNMETAL,24)
    s.box(p(0,2.72,0),(1.20,.245,.225),'wood',OAK,.047)
    for dx in (-.45,.45):
        s.box(p(dx,2.72,0),(.068,.254,.232),'iron',GUNMETAL,.018)
    for dx in (-.14,.14):
        s.ring(p(dx,2.50,0),X,UP,.132,.037,'brass',BRASS,32,9)
    c=p(0,1.32,0)
    # Closed bronze shell with a return up the inside. The clapper attaches beneath the crown.
    s.lathe(c,UP,[(1.10,.018),(1.09,.146),(1.03,.206),(.99,.265),(.87,.30),(.65,.333),(.43,.374),(.26,.426),(.15,.51),(.095,.567),(.054,.585),(.014,.586),(0,.560),(.026,.541),(.10,.496),(.23,.393),(.47,.335),(.72,.295),(.91,.250),(.99,.174),(1.0,.035)],'brass',BRASS,64)
    for h,rad in [(.102,.563),(.15,.511),(.80,.318),(.865,.303),(.965,.277)]:
        s.ring(add(c,(0,h,0)),X,Z,rad,.012,'brass',(.97,.78,.49),60,7)
    s.lathe(c,UP,[(-.10,.017),(-.08,.067),(-.035,.098),(.036,.094),(.10,.052),(.17,.028),(.91,.025),(.99,.05),(1.0,0)],'iron',GUNMETAL,24)
    s.group('Structure')

def seats(s):
    for side,label in [(-1,'West'),(1,'East')]:
        for x,z,h,r,where in [(2.14,2.54,.49,.91,'Front'),(1.90,7.34,.54,1.00,'Rear')]:
            p=(side*x,h,z)
            # The bottom band of the scanned statue spans up to .81 m from its axis at natural scale.
            # The closed octagonal capital carries every toe of the scan at both in-game scales.
            s.group('Seat_'+label+where,p)
            o=(p[0],0,z)
            s.lathe(o,UP,[(-.019,0),(-.019,r*1.04),(.065,r*1.04),(.10,r),(.15,r*.88),
                          (h-.132,r*.82),(h-.105,r*.91),(h-.073,r), (h,r),(h,0)],'basalt',SLATE,8)
            s.lathe(o,UP,[(.135,r*.907),(.16,r*.912),(h-.145,r*.850),(h-.129,r*.831)],'masonry',STONE,8)
            for k in range(8):
                ang=(k+.5)*TAU/8
                c=add(o,polar(.855*r,ang,h-.093))
                s.lathe(c,UP,[(0,.018),(.012,.019),(.013,0)],'brass',BRASS,8)
            s.group('Structure')
    for name,z,top,drop in [('Front',5.03,4.37,.23),('Rear',7.73,4.37,.26)]:
        hook=(0,top-drop,z)
        s.group('Seat_Lamp'+name,hook)
        s.lathe((0,top-.05,z),UP,[(0,.083),(.067,.101),(.070,0)],'brass',BRASS,18)
        for i in range(5):
            s.ring((0,top-.044-i*(drop-.055)/4,z),X if i%2 else Z,UP,.041,.009,'iron',GUNMETAL,14,6)
        s.group('Structure')

def apse(s):
    # Stone spandrels carry the rose. The inner opening is continuous and pierces the masonry.
    center=(0,2.67,10.25)
    for i in range(32):
        a=i*TAU/32;b=(i+1)*TAU/32
        def point(t,r,depth):return (math.cos(t)*r,center[1]+math.sin(t)*r,center[2]+depth)
        def outer(t):return 1.42/max(abs(math.sin(t)),abs(math.cos(t)))
        s.face([point(a,.852,-.025),point(b,.852,-.025),point(b,outer(b),-.025),point(a,outer(a),-.025)],'masonry',dye(STONE,.88+.13*noise(i)),(0,0,-1))
        s.face([point(a,.852,-.025),point(a,.852,.31),point(b,.852,.31),point(b,.852,-.025)],'basalt',SLATE,(-math.cos(a),-math.sin(a),0))
    for row in range(4):
        for col in range(4):
            s.box(((col-1.5)*.71,.151+row*.313,10.39),(.705,.312,.40),'masonry',dye(STONE,.90+.13*noise(row*4+col)),.016)
    for sign in (-1,1):
        for j in range(8):
            s.box((sign*1.57,.27+j*.53,10.38),(.34,.525,.60),'masonry',dye(STONE,.88+.14*noise(j)),.026)
        s.box((sign*1.57,.09,10.38),(.65,.20,.82),'basalt',SLATE,.027)
        for z in (13.4,17.6,22.3,26.3):
            x=sign*(3.8+.035*z)
            s.box((x,.16,z),(.82,.35,.96),'basalt',SLATE,.04)
            s.lathe((x,.32,z),UP,[(0,.34),(.22,.33),(.31,.24),(2.80,.20),(2.92,.30),(3,.34)],'masonry',STONE,16)

    for z in (13.4,17.6,22.3,26.3):
        w=3.8+.035*z
        s.pipe([(w*math.cos(i*math.pi/32),3.32+1.6*math.sin(i*math.pi/32),z) for i in range(33)],.142,'masonry',SLATE,11)
    s.group('Structure')

