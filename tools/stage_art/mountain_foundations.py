"""The connected summit ridge and the observatory on its east shoulder, in stage metres."""
from stage_mesh import UP,X,Z,TAU,PI,add,mul,unit,cross,polar,dye,noise
import math

SHALE=(.46,.54,.55)
GRANITE=(.69,.72,.70)
COPPER=(.65,.57,.39)
VERDIGRIS=(.36,.60,.57)
GILT=(.94,.73,.38)

def height(x,z):
    # Individual summits share a single triangulated bedrock surface.
    bend=.18*math.sin(1.31*x+.92*z)+.12*math.sin(1.78*z-.67*x)
    def peak(cx,cz,rx,rz,top,steep):
        u=(x-cx)/rx;v=(z-cz)/rz
        # Folded granite ridges weather into long angular faces and notched shoulders.
        d=.58*math.hypot(u,v)+.42*max(abs(u+.17*v),abs(v-.19*u))
        d+=.27*bend+.065*math.sin(2.40*x-1.27*z)
        relief=.045*math.sin(1.63*x+.29*z)+.038*math.cos(1.19*z-.52*x)
        return top+relief-steep*max(0,d-.63)**1.03
    peaks=[peak(0,0,2.38,2.0,-.47,4.65),peak(3.03,4.26,2.30,2.16,-.25,4.2),
           peak(-4.4,5.63,2.30,2.16,-.33,4.25),peak(-2.72,2.82,.92,.89,-.69,2.72),
           peak(-8.12,10.42,2.75,3.0,.89,4.30)]
    shoulder=-3.92-.36*abs(z-2.48-.69*x)-.12*abs(x)+.38*math.sin(1.3*x+.7*z)
    valley=-8.8-.13*math.hypot(x,z-4)+.81*math.sin(.56*z+.32*x)+.72*math.cos(.55*x-.32*z)
    far_ridge=-3.87-.63*abs(z-9.1-1.47*math.sin(.42*x))+.50*math.sin(.72*x)
    h=max(*peaks,shoulder,valley,far_ridge)
    exposed=min(1,max(0,(-.32-h)/1.43))
    joint=.34*abs(math.sin(2.13*x+.68*z))-.21*abs(math.sin(2.81*z-.91*x))
    ledge=.14*math.tanh(3.7*math.sin(4.6*h+.58*x+.46*z))
    return h+exposed*(joint+ledge+.15*math.sin(3.5*x-1.53*z))

def massif(s):
    s.group('ContinuousRidge')
    step=.245;xs=[-31,-24,-19,-16]+[-13+i*step for i in range(108)]+[16,19,24,31];zs=[-31,-23,-17,-12]+[-8+i*step for i in range(102)]+[20,24,31]
    def point(x,z):return (x,height(x,z),z)
    def normal(x,z):return unit((height(x-.09,z)-height(x+.09,z),.18,height(x,z-.09)-height(x,z+.09)))
    grid=[[point(x,z) for z in zs] for x in xs];norm=[[normal(x,z) for z in zs] for x in xs]
    for i in range(len(xs)-1):
        for j in range(len(zs)-1):
            quad=[(i,j),(i,j+1),(i+1,j+1),(i+1,j)]
            for indices in [(0,1,2),(0,2,3)] if (i+j)%2 else [(0,1,3),(1,2,3)]:
                coords=[quad[k] for k in indices];p=[grid[a][b] for a,b in coords];nn=[norm[a][b] for a,b in coords]
                x,y,z=p[0]
                color=dye((.94,.95,.95),.96+.048*math.sin(y*2.7-.39*x+.32*z)+.033*math.sin(.79*x+.32*z))
                s.face(p,'bedrock',color,UP,nn)
    s.group('Structure')

def terrace(s,label,x,z,top,rx,rz,count):
    # A split-face battered plinth penetrates the local rock even on the downslope face.
    s.group(label,(x,top,z))
    def pos(a,r,y):return (x+r*rx*math.cos(a),y,z+r*rz*math.sin(a))
    for k in range(count):
        a=(k+.5)*TAU/count;b=(k+1.5)*TAU/count
        u=pos(a,1.06,0);v=pos(b,1.06,0)
        low=min(height(u[0],u[2]),height(v[0],v[2]),top-.44)-.37
        s.face([pos(a,1.06,low),pos(b,1.06,low),pos(b,.98,top-.14),pos(a,.98,top-.14)],'masonry',dye(SHALE,.85+.17*noise(k)),polar(1,(a+b)/2))
        s.face([pos(a,1.018,top-.16),pos(b,1.018,top-.16),pos(b,1.018,top-.045),pos(a,1.018,top-.045)],'basalt',GRANITE,polar(1,(a+b)/2))
        s.face([pos(a,1.018,top-.045),pos(b,1.018,top-.045),pos(b,.99,top),pos(a,.99,top)],'masonry',GRANITE,UP)
        s.face([(x,top,z),pos(a,.99,top),pos(b,.99,top)],'masonry',dye(GRANITE,.88+.09*noise(k)),UP)
    s.group('Structure')

def pole_foot(s,x,z,top):
    s.group('PennantFootWest' if x<0 else 'PennantFootEast',(x,top,z))
    s.lathe((x,top,z),UP,[(-1.22,.34),(-.19,.33),(-.11,.30),(-.07,.26),(0,.26),(0,0)],'basalt',GRANITE,12)
    s.group('Structure')

def instrument(s):
    x,z,deck=2.94,4.17,.19
    def p(a,b,c):return (x+a,deck+b,z+c)
    base=p(0,0,0);axis=p(0,1.68,0)
    s.group('ArmillaryPlinth',base)
    s.lathe(base,UP,[(-.04,0),(-.04,.72),(.065,.76),(.118,.76),(.17,.65),(.25,.56),(.28,.47),(.45,.39),(.53,.42),(.58,.49),(.62,.49),(.62,0)],'basalt',GRANITE,40)
    s.ring(p(0,.125,0),X,Z,.714,.017,'brass',COPPER,48,8)
    # Two cast cheeks carry a horizontal spindle. Only the inner celestial assembly turns.
    for sign in (-1,1):
        pts=[p(sign*a,b,0) for a,b in [(.24,.56),(.43,.64),(.64,.75),(.80,.96),(.91,1.25),(.94,1.66)]]
        s.pipe(pts,.073,'brass',COPPER,16)
        for dz in (-.13,.13):
            s.pipe([p(sign*.24,.58,dz),p(sign*.68,.77,dz),p(sign*.91,1.21,dz*.49),p(sign*.94,1.62,0)],.028,'brass',VERDIGRIS,9)
        seat=p(sign*.94,1.68,0)
        s.lathe(seat,X,[(-.10,.129),(-.075,.15),(-.045,.13),(.048,.13),(.067,.151),(.10,.127)],'brass',COPPER,24)
        for xx in (-.09,.09):
            s.ring(add(seat,(xx,0,0)),UP,Z,.115,.018,'brass',GILT,27,8)
    s.group('ArmillaryRotor',axis)
    s.lathe(axis,X,[(-1.085,0),(-1.07,.055),(-1.01,.065),(-.90,.054),(-.83,.068),(-.78,.035),(.78,.035),(.83,.068),(.90,.054),(1.01,.065),(1.07,.055),(1.085,0)],'brass',GILT,24)
    s.ring(axis,X,UP,.832,.039,'brass',GILT,80,12)
    tilt=unit((0,.58,.815));other=unit(cross(X,tilt))
    s.ring(axis,X,tilt,.825,.030,'brass',VERDIGRIS,80,10)
    s.ring(axis,tilt,other,.705,.037,'brass',GILT,80,10)
    for k in range(60):
        a=k*TAU/60;d=add(mul(X,math.cos(a)),mul(UP,math.sin(a)))
        s.beam(add(axis,mul(d,.799)),add(axis,mul(d,.732 if k%5==0 else .773)),.016 if k%5==0 else .009,.014,'brass',GILT,.003,Z)
    s.pipe([add(axis,mul(tilt,-.817)),add(axis,mul(tilt,.817))],.022,'brass',GILT,14)
    profile=[(.192*math.sin(-PI/2+j*PI/18),.192*math.cos(-PI/2+j*PI/18)) for j in range(19)]
    s.lathe(axis,UP,profile,'brass',VERDIGRIS,36)
    s.ring(axis,X,Z,.194,.010,'brass',GILT,36,6)
    s.ring(axis,UP,Z,.194,.007,'brass',GILT,36,6)
    s.group('Structure')

def build(s):
    massif(s)
    terrace(s,'ObservatoryTerrace',2.97,4.22,.19,1.73,1.59,12)
    terrace(s,'PavilionTerrace',-4.40,5.66,-.051,1.66,1.51,10)
    # Two continuous abutment sills take the ends of the suspended bridge.
    for name,x,z,top,rx,rz in [('BridgeEastLanding',-1.29,1.22,-.065,.59,.53),('BridgeWestLanding',-3.87,4.60,-.089,.65,.54)]:
        terrace(s,name,x,z,top,rx,rz,8)
    pole_foot(s,-5.39,6.03,-.049);pole_foot(s,4.02,5.04,.195)
    instrument(s)
    hook=(-4.40,1.55,5.66);s.group('Seat_SummitLamp',hook)
    for j in range(6):
        s.ring(add(hook,(0,.02+j*.046,0)),X if j%2 else Z,UP,.034,.008,'brass',COPPER,16,6)
    s.beam((-5.17,1.82,5.66),(-3.63,1.82,5.66),.12,.14,'wood',(.65,.36,.23),.02,Z)
    s.group('Structure')

