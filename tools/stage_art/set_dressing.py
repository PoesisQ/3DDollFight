"""Distant harbour, paper lanterns and the enclosed astronomical hall."""
from stage_mesh import *

CEDAR=(.60,.37,.23)
SANDSTONE=(.73,.70,.63)
BRONZE=(.78,.62,.40)
DARK=(.40,.46,.49)
AMBER=(.91,.53,.25)
PAPER=(.95,.76,.51)

def shore_house(scene, angle, radius, half_width, height, seed):
    radial=polar(1,angle)
    side=unit(cross(UP,radial))
    def p(x,y,z):
        return add(polar(radius,angle,y),add(mul(side,x),mul(radial,z)))
    depth=1.15
    w=half_width
    # Quays run under the buildings and their posts reach the waterline.
    scene.beam(p(-w-.58,-.66,0),p(w+.58,-.66,0),3.75,.62,'masonry',DARK,.10,radial)
    scene.beam(p(-w-.65,-.31,-1.75),p(w+.65,-.31,-1.75),.26,.19,'wood',CEDAR,.024,radial)
    for x in [-w,0,w]:
        scene.beam(p(x,-1.41,-1.75),p(x,-.12,-1.75),.17,.16,'wood',CEDAR,.022,side)
    scene.beam(p(-w-.02,.54,0),p(w+.02,.54,0),depth*2,1.78,'wood',dye((.76,.59,.41),.84+.16*noise(seed)),.035,radial)
    for sign in [-1,1]:
        roof=[p(-w-.43,height+.17,sign*(depth+.36)),p(w+.43,height+.17,sign*(depth+.36)),
              p(w+.25,height+.85,0),p(-w-.25,height+.85,0)]
        scene.face(roof,'basalt',(.43,.51,.55),UP)
        scene.face([add(pt,(0,-.13,0)) for pt in roof],'wood',CEDAR,(0,-1,0))
        scene.pipe([roof[0],roof[1]],.068,'basalt',DARK,8)
        for k in range(13):
            x=(k/12*2-1)*(w+.20)
            scene.pipe([p(x,height+.20,sign*(depth+.32)),p(x,height+.88,0)],.035,'basalt',(.49,.55,.56),6)
    for j in range(3):
        x=(j-1)*w*.58
        scene.beam(p(x-.19,.78,-1.16),p(x+.19,.78,-1.16),.055,.56,'lamp',(.77,.43,.16),.014,radial)
        scene.beam(p(x,.48,-1.20),p(x,1.07,-1.20),.034,.036,'wood',CEDAR,.006,side)
        scene.beam(p(x-.21,.68,-1.20),p(x+.21,.68,-1.20),.032,.031,'wood',CEDAR,.005,radial)

def harbour(scene):
    # Two islands leave navigable open water between them. Each ridge has its own silhouette.
    for island,(begin,sweep,near,height) in enumerate([(-2.88,2.06,24,4.9),(.08,1.30,27,3.7),(1.66,1.08,28,5.4)]):
        rings=[]
        for i in range(31):
            t=i/30
            angle=begin+t*sweep
            crest=max(0,math.sin(PI*t))**.72*(height*(.52+.30*math.sin(t*10+island)+.19*math.sin(t*29)))
            rings.append([polar(near-2+.6*math.sin(t*19),angle,-1.17),polar(near+.6*math.cos(t*17),angle,-.60+crest*.23),polar(near+1.6+1.3*math.sin(t*14),angle,crest),polar(near+4.8,angle,crest*.68-.2),polar(near+7,angle,-1.22)])
        for i,(left,right) in enumerate(zip(rings,rings[1:])):
            for j in range(4):
                for pts in [[left[j],right[j],right[j+1]],[left[j],right[j+1],left[j+1]]]:
                    scene.face(pts,'basalt',dye([(.43,.49,.51),(.48,.51,.48),(.46,.50,.49),(.47,.53,.55)][j],.87+.14*noise(i//3+j)),UP)
    for i,(angle,r,w,h) in enumerate([(-2.55,13.5,1.52,1.57),(-2.25,15.1,1.92,1.72),(-2.01,16.7,1.32,1.52),(.35,14.1,1.72,1.51),(.61,15.2,1.64,1.69),(.91,17.0,2.02,1.70),(2.02,16.1,1.73,1.55)]):
        shore_house(scene,angle,r,w,h,i)
    for quadrant in range(4):
        centre=quadrant*PI/2+.18
        start=polar(7.55,centre-.34,2.76)
        end=polar(7.55,centre+.34,2.76)
        for p in [start,end]:
            scene.beam((p[0],-.96,p[2]),p,.13,.13,'wood',CEDAR,.018)
        def cable(t):
            return add(blend(start,end,t),(0,-.43*4*t*(1-t),0))
        scene.pipe([cable(i/16) for i in range(17)],.020,'iron',DARK,8)
        for j in range(4):
            p=cable((j+.5)/4)
            scene.pipe([p,add(p,(0,-.135,0))],.011,'weave',DARK,6)
            o=add(p,(0,-.39,0))
            scene.lathe(o,UP,[(-.24,.06),(-.21,.115),(-.15,.145),(0,.161),(.15,.145),(.21,.115),(.24,.06)],'lamp',PAPER if j%2 else (.83,.25,.14),22)
            for k in range(-3,4):
                scene.ring(add(o,(0,k*.051,0)),X,Z,.161-.025*(k/3)**2,.007,'wood',(.42,.27,.18),22,5)
            for sign in [-1,1]:
                scene.lathe(add(o,(0,sign*.219,0)),UP,[(-.014,.12),(.014,.12),(.015,.001)],'iron',DARK,20)

def stone_walls(scene):
    # Narrow openings are left in the actual blocks, with a second plane of reveals and leaded glass behind them.
    bays=10
    for bay in range(bays):
        centre=bay*TAU/bays
        radial=polar(1,centre)
        tangent=unit(cross(UP,radial))
        def p(x,y,rad):
            return add(polar(rad,centre,y),mul(tangent,x))
        for row in range(10):
            lo=-.14+row*.571;hi=lo+.566
            edges=[-.5]+([-.375,-.125,.125,.375] if row%2 else [-.25,0,.25])+[.5]
            if 3<=row<=6:
                gap=.052 if row<6 else .034
                edges=sorted(set(edges+[-gap,gap]))
            for index,(a,b) in enumerate(zip(edges,edges[1:])):
                if 3<=row<=6 and abs((a+b)/2)<gap:continue
                color=dye((.67,.66,.63),.83+.25*noise(bay*40+row*6+index))
                scene.sector((0,0,0),X,Z,UP,7.94+.027*noise(index+row),8.47,centre+(a+.0012)*TAU/bays,centre+(b-.0012)*TAU/bays,lo,hi,'masonry',color,2,.032)
        for h,r,t in [(.28,7.92,.085),(1.20,7.89,.080),(4.06,7.88,.095),(5.43,7.86,.12)]:
            scene.sector((0,0,0),X,Z,UP,r,8.51,centre-.5*TAU/bays,centre+.5*TAU/bays,h,h+t,'basalt',DARK,7,.021)
        for sign in [-1,1]:
            scene.beam(p(sign*.287,1.54,8.11),p(sign*.287,3.53,8.11),.11,.38,'masonry',SANDSTONE,.025,tangent)
            a=p(sign*.30,3.48,8.13);b=p(sign*.16,3.78,8.13)
            scene.beam(a,b,.12,.36,'masonry',SANDSTONE,.017,tangent)
            scene.beam(b,p(0,3.94,8.13),.12,.36,'masonry',SANDSTONE,.017,tangent)
        if bay not in (2,7):
            for h in range(6):
                for sign in [-1,1]:
                    y=1.73+h*.287;x=.133*sign
                    diamond=[p(x-.142,y,8.41),p(x,y+.285,8.41),p(x+.142,y,8.41),p(x,y-.285,8.41)]
                    scene.face(diamond,'glass',[(.27,.55,.69),(.75,.50,.22),(.38,.52,.61)][(h+bay)%3],mul(radial,-1))
                    scene.pipe(diamond+[diamond[0]],.013,'iron',DARK,7)
        # Paired consoles with long brackets and turned bowls in front of the stone.
        for sign in [-1,1]:
            x=sign*.96
            scene.beam(p(x,1.42,7.84),p(x,1.76,7.40),.061,.065,'brass',BRONZE,.012,tangent)
            scene.lathe(p(x,1.80,7.4),UP,[(-.12,.043),(-.07,.10),(.026,.18),(.056,.18),(.075,.14)],'brass',BRONZE,22)
            for k in range(3):
                o=p(x+(k-1)*.062,1.87,7.39)
                scene.lathe(o,UP,[(0,.028),(.12+.043*(k%2),.029),(.14+.043*(k%2),.025)],'hide',PAPER,10)
                scene.lathe(add(o,(0,.139+.043*(k%2),0)),UP,[(0,.015),(.033,.025),(.085,.002)],'lamp',(1,.57,.18),9)
    for sign in [-1,1]:
        for z in [3.75,-3.88]:
            o=(sign*4.4,0,z)
            scene.lathe(o,UP,[(0,.55),(.075,.56),(.11,.50),(.16,.42),(.32,.39),(.38,.50),(.43,.52),(.45,.50),(.45,.001)],'basalt',(.50,.52,.53),24)
            scene.ring(add(o,(0,.36,0)),X,Z,.456,.018,'brass',BRONZE,28,7)

