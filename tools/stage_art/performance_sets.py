"""The two performance sets. Geometry is authored around a clear fight volume."""
from stage_mesh import *
from set_dressing import harbour, stone_walls
from waterfront import platforms, water_grid

SAND=(.93,.74,.50); CEDAR=(.73,.34,.17); DARKWOOD=(.45,.29,.19); RED=(.85,.27,.16)
ROPE=(.90,.71,.43); BRONZE=(.90,.68,.37); STONE=(.82,.84,.83); INK=(.42,.50,.56)
IVORY=(.98,.88,.67); TEAL=(.34,.60,.60); IRON=(.51,.56,.59)

def upright(s,p,height,r,fluted=False):
 profile=[(0,r*1.55),(.09,r*1.60),(.15,r*1.28),(.21,r*1.30),(.27,r*1.03),
          (height*.19,r),(height*.72,r*.82),(height-.26,r*.85),(height-.18,r*1.25),(height-.09,r*1.36),(height,r*1.50)]
 s.lathe(p,UP,profile,'masonry',STONE,32)
 if fluted:
  for k in range(12):
   d=polar(1,k*TAU/12)
   path=[add(p,add(mul(d,r*fac),(0,h,0))) for fac,h in [(.95,.27),(.94,.48),(.78,height-.36),(.84,height-.24)]]
   s.pipe(path,r*.105,'basalt',(.72,.75,.72),7)
 for h,sz in [(.19,1.33),(height-.16,1.32)]:
  s.ring(add(p,(0,h,0)),X,Z,r*sz,.019,'brass',BRONZE,32,6)

def gear(s,c,u,v,n,r,teeth,width,mat='brass',col=BRONZE):
 """An extruded toothed wheel with an open hub and six tapered spokes."""
 def at(rad,a,h):return add(c,add(mul(n,h),add(mul(u,rad*math.cos(a)),mul(v,rad*math.sin(a)))))
 profile=[]
 for k in range(teeth):
  for da,rr in [(0,.88),(.16,1),(.56,1),(.75,.88)]:
   profile.append(((k+da)*TAU/teeth,rr*r))
 for idx,(a,ra) in enumerate(profile):
  b,rb=profile[(idx+1)%len(profile)]
  for h,sign in [(-width/2,-1),(width/2,1)]:
   s.face([at(r*.72,a,h),at(ra,a,h),at(rb,b,h),at(r*.72,b,h)],mat,col,mul(n,sign))
  s.face([at(ra,a,-width/2),at(rb,b,-width/2),at(rb,b,width/2),at(ra,a,width/2)],mat,dye(col,.75),sub(at(r,a,0),c))
  s.face([at(r*.72,a,-width/2),at(r*.72,a,width/2),at(r*.72,b,width/2),at(r*.72,b,-width/2)],mat,dye(col,.64),sub(c,at(r,a,0)))
 for i in range(6):
  a=i*TAU/6;s.beam(at(.15*r,a,0),at(.75*r,a,0),r*.085,width,mat,col,.013,side=unit(sub(at(r,a+PI/2,0),c)))
 s.lathe(c,n,[(-width*.72,r*.18),(-width*.45,r*.24),(width*.45,r*.24),(width*.71,r*.17),(width*.73,0)],mat,col,24)

def draped(s,a,b,sag):
 return [add(blend(a,b,i/30),(0,-sag*(1-(2*i/30-1)**2),0)) for i in range(31)]

def steps(s,p,forward,side,width,count,rise,run,mat='masonry',col=STONE):
 for k in range(count):
  ctr=add(p,add(mul(forward,k*run),(0,rise*(k+1)*.5,0)))
  s.beam(add(ctr,mul(side,-width/2)),add(ctr,mul(side,width/2)),run+.035,rise*(k+1),mat,dye(col,.92+.13*noise(k)),.018,side=forward)

def team_drum(s,name,c,axis):
 u,v=basis(axis)
 # Deep lacquered shell with turned shoulders and a separate tensioned hide on each end.
 s.lathe(c,axis,[(-.55,.44),(-.51,.53),(-.36,.59),(-.10,.64),(.14,.64),(.36,.60),(.51,.53),(.55,.44)],'wood',RED,48)
 for n in range(12):
  rad=add(mul(u,math.cos(n*TAU/12)),mul(v,math.sin(n*TAU/12)))
  s.pipe([add(c,add(mul(axis,h),mul(rad,r))) for h,r in [(-.46,.57),(0,.645),(.46,.57)]],.012,'brass',(.73,.50,.23),6)
 for sign in [-1,1]:
  face=add(c,mul(axis,.53*sign))
  s.ring(face,u,v,.502,.034,'iron',(.42,.35,.25),56,8)
  for j in range(28):
   p=add(face,add(mul(u,.50*math.cos(j*TAU/28)),mul(v,.50*math.sin(j*TAU/28))))
   s.lathe(p,axis,[(0,.017),(.019*sign,.021),(.030*sign,.002)],'brass',BRONZE,7)
 s.group(name,c)
 for sign in [-1,1]:
  s.lathe(c,axis,[(.526*sign,.478),(.552*sign,.443),(.562*sign,.32),(.564*sign,.001)],'hide',IVORY,48)
 s.group('Structure')
 low=(c[0],c[1]-.97,c[2]);forward=unit((axis[0],0,axis[2]));across=unit(cross(UP,forward))
 for sign in (-1,1):
  ctr=add(low,mul(forward,sign*.31))
  for flip in (-1,1):
   s.beam(add(ctr,mul(across,.52*flip)),add(add(ctr,mul(across,-.43*flip)),(0,.70,0)),.11,.12,'wood',DARKWOOD,.021)
 s.beam(add(low,mul(forward,-.55)),add(low,mul(forward,.55)),.14,.12,'wood',RED,.02)

def roof(s):
 # The hipped roof is a closed, curved shell over the ring. Its fascia, underside,
 # tile channels, ridge caps and cantilever brackets remain visible on the camera reverses.
 eave=5.25
 def pos(side,t,u):
  rad=eave-(eave-1.58)*u
  h=4.77+1.57*u+.36*u*u+.38*(abs(t)**3)*(1-u)
  if side==0:return (t*rad,h,rad)
  if side==1:return (rad,h,-t*rad)
  if side==2:return (-t*rad,h,-rad)
  return (-rad,h,t*rad)
 for side in range(4):
  for i in range(18):
   x=-1+i/9; xx=-1+(i+1)/9
   for k in range(5):
    a=k/5;b=(k+1)/5
    p1,p2,p3,p4=pos(side,x,a),pos(side,xx,a),pos(side,xx,b),pos(side,x,b)
    s.face([p1,p2,p3,p4],'basalt',(.48,.55,.60),UP)
    s.face([add(p,(0,-.13,0)) for p in [p1,p2,p3,p4]],'wood',(.60,.36,.20),mul(UP,-1))
   if i%2==0:
    s.pipe([add(pos(side,x,v/9),(0,-.19,0)) for v in range(10)],.055,'wood',DARKWOOD,8)
   s.pipe([add(pos(side,x,v/9),(0,.035,0)) for v in range(10)],.046,'basalt',(.57,.60,.65),8)
   s.beam(add(pos(side,x,0),(0,-.095,0)),add(pos(side,xx,0),(0,-.095,0)),.13,.18,'wood',RED,.023)
   s.pipe([pos(side,x,0),pos(side,xx,0)],.038,'brass',BRONZE,8)
  s.pipe([add(pos(side,1,k/15),(0,.075,0)) for k in range(16)],.10,'basalt',(.40,.47,.55),12)
  s.beam(pos(side,-1,1),pos(side,1,1),.16,.16,'wood',CEDAR,.03)
 # Open high lantern admits light rather than closing the roof with a painted ceiling.
 for t in [-1,1]:
  s.beam((-1.6,6.56,1.55*t),(1.60,6.56,1.55*t),.13,.10,'brass',BRONZE)
 for x in [-3.98,3.98]:
  for z in [-3.98,3.98]:
   c=(x,-.15,z)
   s.lathe(c,UP,[(0,.37),(.16,.38),(.21,.30),(.32,.26)],'basalt',STONE,20)
   s.beam(add(c,(0,.30,0)),add(c,(0,4.79,0)),.30,.30,'wood',CEDAR,.045)
   for h in [.38,3.59,3.78,4.04]:
    s.box((x,h,z),(.36,.065,.36),'brass',BRONZE,.018)
   for d in [X,Z]:
    for sign in [-1,1]:
     for k in range(3):
      o=(x,3.80+k*.19,z)
      s.beam(o,add(o,add(mul(d,sign*(.33+.20*k)),(0,.18,0))),.14,.17,'wood',RED,.026)
 # Braided ceremonial rope and alternating folded paper / dyed tassels.
 for sgn in [-1,1]:
  p=(-3.96,3.89,sgn*3.98);q=(3.96,3.89,sgn*3.98);path=draped(s,p,q,.54)
  for k in range(3):
   strand=[add(pos,(0,.032*math.sin(i*2.62+k*TAU/3),.032*math.cos(i*2.62+k*TAU/3))) for i,pos in enumerate(path)]
   s.pipe(strand,.038,'hide',ROPE,8)
  for i in range(4,30,4):
   c=path[i];s.group('QuakePendant'+str(sgn)+'_'+str(i),c)
   for j in range(3):
    pts=[add(c,(x-.042*j,-.105*j+y,.026*j)) for x,y in [(-.065,0),(.065,0),(.045,-.14),(-.075,-.14)]]
    s.face(pts,'weave',IVORY,(0,0,-sgn),uv=[(0,0),(.19,0),(.19,.21),(0,.21)])
   s.group('Structure')

def quake(folder):
 s=Scene('QuakeDohyo')
 # Compact earth top, worn sloping sides and timber quay beneath the raised fighting terrace.
 s.lathe((0,0,0),UP,[(-.59,4.18),(-.54,4.27),(-.41,4.22),(-.18,4.02),(-.026,3.86),(-.011,3.72)],'earth',SAND,100)
 for i in range(88):
  a=i*TAU/88;b=(i+1)*TAU/88
  for lo,hi in [(0,1.05),(1.05,2.18),(2.18,3.2),(3.2,3.74)]:
   p=[polar(lo,a,-.008),polar(hi,a,-.008),polar(hi,b,-.008),polar(lo,b,-.008)]
   s.face(p[:3] if lo==0 else p,'earth',(.95,.83,.66),UP)
 for i in range(28):
  a=i*TAU/28;c=polar(3.10,a,-.035);axis=unit((-math.sin(a),0,math.cos(a)));u,v=basis(axis)
  s.lathe(c,axis,[(-.32,.065),(-.28,.132),(-.20,.15),(.19,.15),(.29,.13),(.32,.065)],'hide',dye(ROPE,.80+.20*noise(i)),18)
  for k in [-.22,.0,.22]:
   center=add(c,mul(axis,k)); s.ring(center,u,v,.144 if k else .151,.019,'weave',(.55,.42,.26),22,6)
 for sign in [-1,1]:
  s.box((sign*.67,-.002,0),(.047,.004,.77),'masonry',(.99,.97,.85),.002)
  steps(s,(sign*4.65,-.60,-.15),(-sign,0,0),Z,1.63,4,.137,.26,'wood',CEDAR)
 platforms(s)
 harbour(s)
 roof(s)
 # Four small festival shelters put real crossbeams and open slats behind reverse-angle closeups.
 for i in range(4):
  a=.18+i*PI/2; radial=polar(1,a);side=unit(cross(UP,radial));o=mul(radial,7.25)
  for k in [-1,1]:
   foot=add(o,mul(side,1.57*k));s.beam(add(foot,(0,-.65,0)),add(foot,(0,2.40,0)),.19,.20,'wood',CEDAR,.025)
   for h in [.08,.78,2.23]: s.box(add(foot,(0,h,0)),(.24,.085,.25),'brass',BRONZE,.015)
  for j in range(3):
   ctr=add(o,add(mul(radial,j*.36),(0,-.36+j*.23,0)))
   s.beam(add(ctr,mul(side,-1.98)),add(ctr,mul(side,1.98)),.38,.13,'wood',DARKWOOD,.018,radial)
  for k in [-1,1]:
   ctr=add(o,add(mul(radial,k*.70),(0,2.48,0)));s.beam(add(ctr,mul(side,-1.94)),add(ctr,mul(side,1.94)),.14,.15,'wood',RED,.017)
  for j in range(15):
   x=(j-7)*.265;at=add(o,mul(side,x))
   s.beam(add(at,add(mul(radial,-.9),(0,2.44,0))),add(at,add(mul(radial,.9),(0,2.79,0))),.255,.072,'wood',CEDAR,.012,side)
  # Hanging split noren: each fold has physical depth and a stitched gold hem.
  for j in range(5):
   ctr=add(o,add(mul(side,(j-2)*.52),add(mul(radial,-.67),(0,2.47,0))))
   def fabric(u,v): return add(ctr,add(mul(side,(u-.5)*.49),add(mul(radial,.06*math.cos(u*PI*3+.4*j)*v),(0,-v*(.43+.15*(j%2)),0))))
   for k in range(6):
    u=k/6;v=(k+1)/6;s.face([fabric(u,0),fabric(v,0),fabric(v,1),fabric(u,1)],'weave',RED if i%2 else TEAL,radial)
   s.pipe([fabric(k/8,.87) for k in range(9)],.009,'brass',IVORY,5)
 for name,c in [('QuakeDrumWest',(-4.65,.389,2.73)),('QuakeDrumEast',(4.40,.389,-2.45))]:
  team_drum(s,name,c,unit((-c[0],1.8,-c[2])))
 # Actual water below the quay and at the horizon; contact surface ends at the terrace.
 water_grid(s,True)
 s.save(folder)

def swing(folder):
 s=Scene('StoneOrrery')
 stone_walls(s)
 # Each voussoir on the fighting floor has its own bevel, joints and cylindrical riser.
 s.lathe((0,-.17,0),UP,[(0,9.15),(.12,9.15),(.146,.001)],'basalt',(.43,.47,.49),80)
 s.lathe((0,-.023,0),UP,[(0,.39),(.021,.39),(.022,.001)],'basalt',(.80,.75,.62),54)
 for band,(r0,r1,num) in enumerate([(.41,1.04,12),(1.055,1.71,17),(1.73,2.36,22),(2.39,3.12,28),(3.15,4.17,30),(4.21,5.59,36),(5.60,8.04,38)]):
  for i in range(num):
   q=(i+.4*(band%2))*TAU/num;e=q+TAU/num
   s.sector((0,0,0),X,Z,UP,r0,r1,q+.003,e-.003,-.11,-.007,'basalt',dye((.88,.88,.89),.82+.22*noise(i+30*band)),4)
 for r in [1.71,2.36,3.13,4.19]:
  s.ring((0,-.009,0),X,Z,r,.014,'brass',(.68,.59,.39),96,6)
 for i in range(48):
  a=i*TAU/48;s.beam(polar(2.42,a,.001),polar(2.42+(.17 if i%4==0 else .069),a,.001),.014,.007,'brass',BRONZE,.002,UP)
 # A real annular wall with cut-through bays. Deep stone reveals stand behind the rows of piers.
 for bay in range(10):
  ang=bay*TAU/10;rad=polar(1,ang);tan=unit(cross(UP,rad));base=mul(rad,6.65)
  def world(x,y,z):return add(base,add(mul(tan,x),add(mul(rad,z),(0,y,0))))
  for sign in [-1,1]:
   upright(s,world(sign*1.52,.0,-.15),2.60,.23,True)
   # Wall cheek behind arch, built in offset stone courses.
   for row in range(6):
    for k in range(2):
     x=sign*(1.49+.43*k);ctr=world(x,.24+row*.46,.32)
     s.beam(add(ctr,mul(tan,-.23)),add(ctr,mul(tan,.23)),.54,.451,'masonry',dye((.70,.66,.61),.75+.28*noise(row*11+k+bay)),.035,rad)
  for k in range(13):
   a=k*PI/13;b=(k+1)*PI/13
   s.sector(world(0,2.60,-.15),tan,UP,rad,1.29,1.62,a+.006,b-.006,-.26,.34,'masonry',dye(STONE,.79+.25*noise(17*bay+k)),3,.025)
  for rr in [1.26,1.57]:
   s.pipe([world(math.cos(k*PI/42)*rr,2.60+math.sin(k*PI/42)*rr,-.44) for k in range(43)],.033,'brass',BRONZE,8)
  # Raised frieze and a clerestory sill. Three tall slots per bay reveal the sky.
  for h in [4.26,5.33]:
   s.beam(world(-2.05,h,0),world(2.05,h,0),.52,.20,'basalt',(.58,.61,.63),.035,rad)
   s.beam(world(-2.06,h+.11,-.22),world(2.06,h+.11,-.22),.075,.052,'brass',BRONZE,.01,rad)
  for x in [-1.93,-.71,.71,1.93]:
   s.beam(world(x,4.33,0),world(x,5.30,0),.17,.27,'masonry',STONE,.025,tan)
  # Curved coffered dome, with raised meridians and a genuine open oculus.
  def cap(angle,u):
   phi=u*1.22;return polar(6.85*math.cos(phi),angle,5.36+3.92*math.sin(phi))
  for k in range(5):
   for l in range(4):
    a=ang+(k/5-.5)*TAU/10;b=ang+((k+1)/5-.5)*TAU/10
    pts=[cap(a,l/4),cap(b,l/4),cap(b,(l+1)/4),cap(a,(l+1)/4)]
    s.face(pts,'basalt',dye((.34,.43,.59),.84+.14*noise(k+l+bay)),mul(rad,-1))
   s.pipe([cap(ang+(k/5-.5)*TAU/10,j/16) for j in range(17)],.07 if k==0 else .032,'brass',(.62,.52,.35),8)
 for j in [0,.31,.69,1]:
  h=5.36+3.92*math.sin(1.22*j);r=6.85*math.cos(1.22*j)
  s.ring((0,h-.035,0),X,Z,r,.07 if j==1 else .041,'brass',BRONZE,96,9)
 # The astronomical clock occupies a thick niche on the rear wall; the opposite reverse has its own medallion.
 for flip in [-1,1]:
  o=(0,2.57,flip*6.99);n=(0,0,-flip);u=X;v=UP
  s.lathe(o,n,[(-.21,1.72),(-.12,1.87),(.015,1.86),(.09,1.74),(.13,1.71),(.135,0)],'basalt',(.39,.52,.58),64)
  s.ring(add(o,mul(n,.17)),u,v,1.75,.084,'brass',BRONZE,80,10)
  s.ring(add(o,mul(n,.22)),u,v,1.44,.043,'brass',BRONZE,72,8)
  for i in range(48):
   a=i*TAU/48;dir=xy(1,a);p=add(o,mul(n,.20));s.beam(add(p,mul(dir,1.51)),add(p,mul(dir,1.69 if i%4==0 else 1.59)),.025,.019,'brass',BRONZE,.004,n)
  p=add(o,mul(n,.28));s.group('ClockWheel'+str(flip),p);gear(s,p,u,v,n,1.17,36,.11,'brass',(.86,.60,.32));s.group('Structure')
  p=add(o,add(mul(n,.42),(.46,.19,0)));s.group('ClockPinion'+str(flip),p);gear(s,p,u,v,n,.47,18,.09,'brass',(.50,.72,.65));s.group('Structure')
 for flip in [-1,1]:
  top=(flip*4.65,5.35,2.25)
  s.group('StonePendulum'+str(flip),top)
  for j in range(13):
   c=add(top,(0,-.105*j,0));s.ring(c,X if j%2 else Z,UP,.068,.014,'iron',IRON,14,6)
  end=add(top,(0,-1.55,0))
  # A hanging bell is cast hollow. The mouth and clapper read when the throw camera is below it.
  profile=[(.34,.042),(.29,.095),(.25,.14),(.18,.173),(.04,.184),(-.14,.213),(-.29,.260),(-.39,.337),(-.415,.363),(-.444,.365),
           (-.455,.333),(-.402,.304),(-.30,.236),(-.13,.187),(.04,.156),(.165,.13),(.20,.033)]
  s.lathe(end,UP,profile,'brass',(.80,.65,.43),44)
  for y,r in [(.19,.171),(.14,.181),(-.32,.283),(-.39,.335)]:
   s.ring(add(end,(0,y,0)),X,Z,r,.010,'brass',IVORY,44,7)
  s.lathe(end,UP,[(-.53,.031),(-.49,.067),(-.453,.079),(-.416,.060),(-.379,.025),(.22,.020)],'iron',IRON,18)
  s.ring(add(end,(0,.35,0)),X,UP,.077,.018,'iron',IRON,25,7)
  s.group('Structure')
 s.save(folder)

