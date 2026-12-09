"""Secondary architecture visible from the standard side-on fighting camera."""
from stage_mesh import *
from mountain_foundations import height

BRONZE=(.72,.57,.37)
METAL=(.49,.57,.60)
STONE=(.70,.69,.66)

def quay_edges(s):
    for side in [-1,1]:
        # Twin bitts, heel plates and swept mooring horns along the playable quay.
        for x,z in [(side*2.71,2.99),(side*4.71,2.70)]:
            s.box((x,.021,z),(.51,.056,.38),'iron',METAL,.023)
            for delta in [-.12,.12]:
                o=(x+delta,.04,z)
                s.lathe(o,UP,[(0,.094),(.04,.097),(.22,.065),(.26,.10),(.30,.102),(.32,.077),(.32,.001)],'iron',(.47,.59,.60),20)
            for a in [-.188,.188]:
                for b in [-.123,.123]:
                    s.lathe((x+a,.053,z+b),UP,[(0,.022),(.015,.022),(.022,.001)],'brass',BRONZE,6)
        # Recessed service panels near the front corners; edges and fasteners catch light as the camera tracks.
        for k in range(2):
            o=(side*(2.34+k*.83),.008,-.88)
            s.box(o,(.58,.013,.43),'iron',(.35,.40,.43),.005)
            for j in range(6):
                x=o[0]-.207+j*.082
                s.beam((x,.018,o[2]-.173),(x,.018,o[2]+.173),.031,.012,'iron',METAL,.004)
    for sign in [-1,1]:
        x=2.04+sign*.19
        s.pipe([(x,-.91,3.47),(x,-.04,3.47),(x,.10,3.41),(x,.11,3.34),(x,.014,3.28)],.024,'iron',METAL,9)
    for j in range(4):
        y=-.11-j*.21;s.pipe([(1.85,y,3.47),(2.23,y,3.47)],.018,'iron',BRONZE,8)

def choir_bays(s):
    # Oak choir stalls flank the nave. Arm rests, separate seat slabs and carved finials have real thickness.
    for side in [-1,1]:
        for idx in range(3):
            x=side*(3.24+.13*idx);z=3.48+idx*.73
            s.box((x,.10,z),(.64,.20,.68),'basalt',(.49,.48,.46),.031)
            s.box((x,.37,z),(.60,.09,.60),'wood',(.60,.39,.25),.028)
            s.box((x+side*.25,.62,z),(.073,.68,.68),'wood',(.66,.41,.26),.023)
            for sign in [-1,1]:
                o=(x-side*.22,.14,z+sign*.27)
                s.lathe(o,UP,[(0,.054),(.09,.06),(.16,.035),(.44,.036),(.49,.064),(.53,.045),(.59,.017)],'wood',(.61,.40,.28),12)
                s.beam(add(o,(0,.43,0)),add(o,(side*.48,.48,0)),.065,.066,'wood',(.70,.47,.27),.014,Z)
        for j in range(2):
            x=side*(4.10+.21*j);z=3.82+j*2.68
            for k in [-1,1]:
                c=(x+k*.50,.00,z)
                s.lathe(c,UP,[(0,.20),(.18,.19),(.31,.13),(2.68,.105),(2.79,.15)],'masonry',STONE,16)
            for k in [-1,1]:
                path=[(x+k*.50*(1-t**1.30),2.78+.89*t,z) for t in np.linspace(0,1,16)]
                s.pipe(path,.102,'masonry',STONE,10)
            for k in range(10):
                for l in range(3):
                    xx=(l-1)*.275;yy=.57+k*.26
                    if yy>2.8 and abs(xx)*2>(3.6-yy):continue
                    diamond=[(x+xx-.135,yy,z+.113),(x+xx,yy+.235,z+.113),(x+xx+.135,yy,z+.113),(x+xx,yy-.235,z+.113)]
                    s.face(diamond,'glass',[(.24,.37,.55),(.66,.33,.24),(.64,.50,.29),(.26,.48,.50)][(k+l+j)%4],(0,0,-1))
                    s.pipe(diamond+[diamond[0]],.011,'iron',(.38,.39,.39),6)
            s.beam((x-.63,.35,z),(x+.63,.35,z),.32,.16,'basalt',STONE,.023,Z)

def mountain_grove(s):
    # Windswept pines grow from the island shelves behind the bridge. Needle fans are opaque meshes.
    for idx,(x,z,h) in enumerate([(-6.12,5.43,2.15),(-5.85,6.94,1.76),(4.88,5.34,2.25),(3.97,6.04,1.47),(-8.1,10.43,2.65)]):
        y=height(x,z)-.035
        o=(x,y,z)
        for j in range(5):
            radial=polar(.30,j*TAU/5+idx)
            xx=x+radial[0];zz=z+radial[2]
            s.pipe([(x,y+.096,z),((x+xx)/2,(y+height(xx,zz))/2+.036,(z+zz)/2),(xx,height(xx,zz)-.054,zz)],.036,'wood',(.48,.39,.31),7)
        bend=-.28 if idx%2 else .28
        tree=lambda t:add(o,(bend*(t*t+t*.24),h*t,.13*math.sin(t*2.1)))
        for j in range(7):
            top=(j+1)/7; r=(1-j/8)*h*.040
            s.lathe(tree(j/7),unit(sub(tree(top),tree(j/7))),[(0,r),(distance(tree(j/7),tree(top)),r*.87)],'wood',(.44,.37,.28),9)
        for j in range(24):
            t=.25+j/34; ang=j*2.399+idx*.77; reach=(1-t*.73)*h*(.35+.085*noise(j+idx))
            b=tree(t);end=add(b,add(polar(reach,ang),(0,.077+.03*t,0)))
            s.pipe([b,blend(b,end,.6),end],h*.012*(1-.48*t),'wood',(.48,.40,.31),6)
            center=blend(b,end,.73)
            for tier in range(2):
                spread=reach*(.57-.12*tier)
                crown=add(center,(0,.16-.012*tier,0));ring=[]
                for n in range(14):
                    a=n*TAU/14+ang;scale=.85+.25*noise(n+j)
                    ring.append(add(center,add(polar(spread*scale,a),(-.035,.024*tier-.043*noise(n+j),0))))
                for n,pt in enumerate(ring):
                    col=dye((.23,.42,.33),.78+.22*noise(n+idx+tier))
                    s.face([pt,ring[(n+1)%14],crown],'weave',col,UP)

