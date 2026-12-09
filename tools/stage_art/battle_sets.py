"""Additional architectural meshes for the three playable courts."""
from performance_sets import *
from waterfront import cargo_wharves, quay_crane
from belfry_frames import bell_frame, seats, apse
from mountain_foundations import build as build_summit
from arena_dressing import quay_edges, choir_bays, mountain_grove

def wheelhouse(s, origin):
 """Build the four walls around rebated windows; the roof bears on their common top edge."""
 half_length, half_width = 1.24, .79
 bottom, sill, lintel, roof_seat = .55, 1.25, 1.69, 1.81
 wall = (.74,.69,.53)
 s.group('Wheelhouse', origin)
 for along, outward, span, offset, lights in [
     (X,Z,half_length,half_width,4), (X,mul(Z,-1),half_length,half_width,4),
     (Z,X,half_width,half_length,2), (Z,mul(X,-1),half_width,half_length,2)]:
  pitch = 2*span/lights
  for i in range(lights):
   center = add(origin, add(mul(along,(i+.5)*pitch-span), mul(outward,offset)))
   def rectangle(half, low, high, recess):
    face = sub(center,mul(outward,recess))
    return [add(face,add(mul(along,u),(0,y,0))) for u,y in
            [(-half,low),(half,low),(half,high),(-half,high)]]
   def surround(outer, inner, material, tint):
    for j in range(4):
     k = (j+1)%4
     s.face([outer[j],outer[k],inner[k],inner[j]],material,tint,outward)

   half = pitch/2-.065
   opening = rectangle(half,sill,lintel,0)
   bezel = rectangle(half-.032,sill+.032,lintel-.032,.023)
   pane = rectangle(half-.047,sill+.047,lintel-.047,.035)
   surround(rectangle(pitch/2,bottom,roof_seat,0),opening,'iron',wall)
   surround(opening,bezel,'brass',(.51,.53,.45))
   surround(bezel,pane,'hide',(.22,.29,.29))
   s.face(pane,'glass',(.25,.61,.66),outward)
 corners = [(-half_length,-half_width),(half_length,-half_width),
            (half_length,half_width),(-half_length,half_width)]
 s.face([add(origin,(x,roof_seat,z)) for x,z in corners],'iron',wall,UP)
 s.face([add(origin,(x,bottom,z)) for x,z in corners],'iron',wall,mul(UP,-1))

 s.group('WheelhouseRoof',origin)
 thickness = .12
 s.box(add(origin,(0,roof_seat+thickness/2,0)),
       (2*half_length+.23,thickness,2*half_width+.22),'iron',TEAL,.034)
 top = roof_seat+thickness
 stack = add(origin,(.56,top-.005,.14))
 s.lathe(stack,UP,[(0,.22),(.028,.22),(.038,.17),(.12,.19),(.46,.15),
                   (.51,.185),(.55,.179),(.55,0)],'iron',(.40,.33,.28),24)
 # Terminate the aft mast stay at an eye on the roof instead of passing through the cabin.
 eye = add(origin,(-1.14,top+.045,-.65))
 s.ring(eye,X,UP,.052,.014,'iron',IRON,16,6)
 s.group('Structure')
 return eye

def workboat(s):
 o=(-.45,-.64,8.0); point=lambda x,y,z:add(o,(x,y,z))
 stations=[(-4.43,.035,.90),(-3.96,.57,.73),(-3.17,.99,.60),(-1.9,1.17,.56),(.90,1.19,.58),(2.65,1.09,.65),(3.82,.84,.81)]
 for sign in [-1,1]:
  for (x,w,h),(xx,ww,hh) in zip(stations,stations[1:]):
   def p(x,w,h,j):
    elev,f=[(-.37,.32),(-.14,.71),(.15,.95),(h,1),(h+.067,.97)][j]
    return point(x,elev,sign*w*f)
   for k in range(4):
    s.face([p(x,w,h,k),p(xx,ww,hh,k),p(xx,ww,hh,k+1),p(x,w,h,k+1)],'iron',[(.48,.20,.13),(.40,.20,.16),(.33,.47,.49),(.91,.73,.39)][k],(0,0,sign))
   s.face([p(x,w,h,4),p(xx,ww,hh,4),point(xx,hh+.06,0),point(x,h+.06,0)],'wood',(.64,.57,.42),UP)
   s.pipe([p(x,w,h,2),p(xx,ww,hh,2)],.029,'iron',IRON,7)
  for i in range(14):
   x=-3.5+i*.49;z=sign*(1.02-.22*abs(x)/4)
   s.pipe([point(x,.69,z),point(x,1.26,z)],.022,'iron',IVORY,7)
  for h in [1.04,1.26]:
   s.pipe([point(-3.5+i*.49,h,sign*(1.02-.22*abs(-3.5+i*.49)/4)) for i in range(14)],.025,'iron',IVORY,7)
 roof_eye=wheelhouse(s,point(1.05,0,0))
 mast=point(-1.37,.74,.04)
 s.lathe(mast,UP,[(0,.073),(.21,.086),(2.47,.035),(2.55,.020)],'wood',DARKWOOD,16)
 s.beam(add(mast,(-.79,2.13,0)),add(mast,(.79,2.13,0)),.054,.054,'wood',CEDAR,.008)
 for end in [point(-3.72,.79,-.80),add(roof_eye,(0,.052,0))]:
  s.pipe(draped(s,add(mast,(0,2.40,0)),end,.10),.015,'iron',IRON,6)
 w=point(.81,1.00,-.827);s.ring(w,X,UP,.21,.049,'weave',RED,38,9)
 for a in [0,PI*.5,PI,PI*1.5]:
  s.pipe([add(w,xy(.21,a+q*.05)) for q in range(-3,4)],.051,'weave',IVORY,8)
 for i in range(5):
  p=point(-2.67+i*.64,.17,-1.0)
  s.ring(p,X,UP,.18,.047,'iron',(.21,.23,.24),24,8)

def dock(folder):
 s=Scene('QuayMachinery');cargo_wharves(s);workboat(s);quay_crane(s);quay_edges(s)
 # Drum winches: machined flanges, shaft journals, cable windings and pawl gears on cast beds.
 for sign in [-1,1]:
  q=(sign*3.38,.16,1.99);u=X
  s.box(add(q,(0,-.095,0)),(1.24,.12,.61),'iron',(.37,.40,.37),.028)
  for k in [-1,1]:
   p=add(q,(k*.42,0,0));s.box(add(p,(0,.12,0)),(.14,.40,.45),'iron',TEAL,.055)
  center=add(q,(0,.32,0));s.lathe(center,u,[(-.55,.084),(-.50,.095),(-.42,.09),(-.33,.26),(-.28,.27),(-.26,.17),(.26,.17),(.28,.27),(.33,.27),(.38,.095),(.55,.084)],'iron',(.62,.60,.49),32)
  s.pipe([add(center,(-.25+.5*i/128,.195*math.sin(i*TAU/12),.195*math.cos(i*TAU/12))) for i in range(129)],.018,'iron',(.55,.50,.42),6)
  gear(s,add(center,(.48,0,0)),UP,Z,X,.19,16,.042,'brass',BRONZE)
  for k in range(3):
   p=add(q,(sign*.58,.005,-.43));s.ring(add(p,(0,k*.026,0)),X,Z,.21-.02*k,.020,'hide',ROPE,35,6)
 # Welded net-mending shed with corrugated, overlapping roof and outward-open louvres.
 c=(-4.76,0,3.55)
 for sign in [-1,1]:
  for z in [-.64,.64]:
   p=add(c,(sign*.98,0,z));s.beam(p,add(p,(0,1.75,0)),.10,.13,'wood',DARKWOOD,.014)
 for k in range(30):
  x=-1.09+k*.075
  p=add(c,(x,1.85+.025*(k%2),-.88));q=add(c,(x,2.03+.025*(k%2),.89))
  p2=add(c,(x+.075,1.85+.025*((k+1)%2),-.88));q2=add(c,(x+.075,2.03+.025*((k+1)%2),.89))
  s.face([p,q,q2,p2],'iron',(.47,.51,.51),UP)
 for k in range(8):
  row=add(c,(0,.32+k*.17,.65));s.beam(add(row,(-1.02,0,0)),add(row,(1.02,0,0)),.062,.13,'wood',TEAL,.01,Z)
 for sign in [-1,1]:
  s.beam((sign*3.85,.03,1.87),(sign*5.72,.03,1.87),.36,.059,'iron',IRON,.018,Z)
  for j in range(19):
   xx=sign*(3.86+j*.098);s.beam((xx,.07,1.70),(xx,.07,2.05),.018,.02,'iron',(.46,.49,.49),.004,X)
 s.save(folder)

def belfry(folder):
 s=Scene('BelfryVault');choir_bays(s);bell_frame(s);seats(s);apse(s)
 # Rib vaults. Web stones span four curved triangular patches; diagonal ribs have their own mouldings.
 for bay in range(3):
  z0=3.68+bay*2.70;zc=z0+1.35;w=2.96+bay*.19
  def ceiling(x,z):
   return 2.38+2.03*math.sqrt(max(0,1-min(abs(x/w),abs(z/1.35))**2))
  def vtx(x,z):return (x,ceiling(x,z),z+zc)
  for sx in [-1,1]:
   for sz in [-1,1]:
    for ix in range(6):
     for iz in range(5):
      a=sx*w*ix/6;b=sx*w*(ix+1)/6;c=sz*1.35*iz/5;d=sz*1.35*(iz+1)/5
      pts=[vtx(a,c),vtx(b,c),vtx(b,d),vtx(a,d)]
      s.face(pts,'masonry',dye((.56,.52,.51),.86+.18*noise(ix+iz+bay)),(0,-1,0))
    rib=[vtx(sx*w*t,sz*1.35*t) for t in np.linspace(.0,1,24)]
    for k in [-1,1]:
     s.pipe([add(p,(k*.049,-.041,-k*.035*sx*sz)) for p in rib],.058,'masonry',STONE,9)
  s.lathe((0,4.38,zc),UP,[(-.12,.04),(-.08,.14),(-.02,.18),(.02,.16)],'brass',BRONZE,24)
  for side in [-1,1]:
   # True recessed lancet openings and a row of projecting exterior buttresses.
   x=side*(w+.22)
   for j in range(5):
    h=j*.39+.2
    for zz in [-1.13,1.13]:
     s.box((x,h,zc+zz),(.48,.383,.45),'masonry',dye(STONE,.80+.19*noise(j+bay)),.028)
   s.box((x,.32,zc),(.49,.63,2.51),'basalt',INK,.035)
   for j in [-1,0,1]:
    p=(x,1.05,zc+j*.62)
    s.lathe(p,UP,[(0,.094),(.10,.13),(.91,.073),(1.00,.12)],'masonry',STONE,16)
    for sign in [-1,1]:
     path=[(x,2.04+.46*math.sin(t*PI/2),p[2]+sign*.29*t) for t in np.linspace(0,1,14)]
     s.pipe(path,.050,'masonry',STONE,7)
 # Cathedral organ facade around the real rose window. Individual mouths, feet, rolled lips and casework.
 for side in [-1,1]:
  for row in range(2):
   for i in range(9):
    x=side*(1.15+i*.155+row*.06);z=9.20+row*.20;h=1.63+.79*row+.84*(.5+.5*math.cos(i*PI/8))+.32*abs(math.sin(i*PI/5))
    o=(x,.46,z);r=.071+row*.013
    s.lathe(o,UP,[(0,.020),(.32,r*.90),(.39,r),(.46,r),(h-.03,r),(h,r*.95),(h,r*.73)],'brass',dye((.80,.70,.56),.80+.16*noise(i+row)),18)
    s.face([(x-r*.65,1.01,z-r),(x+r*.65,1.01,z-r),(x+r*.45,1.11,z-r),(x-r*.45,1.11,z-r)],'iron',(.19,.18,.17),(0,0,-1))
   s.box((side*1.77,.37,9.26+row*.18),(1.54,.50,.36),'wood',DARKWOOD,.037)
  s.box((side*1.77,.069,9.35),(1.65,.155,.67),'basalt',INK,.031)
 # Low choir screen, with pierced trefoil tracery and contoured hand rails.
 for side in [-1,1]:
  for i in range(5):
   x=side*(2.25+.235*i);p=(x,-.002,5.64)
   s.lathe(p,UP,[(0,.058),(.10,.062),(.34,.029),(.51,.045),(.56,.055)],'wood',DARKWOOD,12)
   if i<4:s.ring((x+side*.12,.48,5.63),X,UP,.096,.015,'brass',BRONZE,18,6)
  s.beam((side*2.15,.595,5.64),(side*3.34,.595,5.64),.108,.09,'wood',DARKWOOD,.015)
 s.save(folder)

def peak(folder):
 s=Scene('SummitSanctum');build_summit(s);mountain_grove(s)
 # Retaining drum below the exact playable rim: coursed broken stone and radial bronze cramps.
 for row in range(3):
  for i in range(32):
   a=(i+.47*(row%2))*TAU/32;b=a+TAU/32
   mid=(a+b)/2; lo=-.27-row*.205;hi=lo+.205
   r=2.10-row*.10
   s.sector((0,0,0),X,(0,0,.805),UP,r-.22,r+.058*(noise(i+row)-.3),a+.005,b-.005,lo,hi,'basalt',dye((.58,.62,.66),.72+.31*noise(i+row*31)),3,.016)
 # The rope crossing sags between two anchor stones; hand splices, vertical hangers and cut planks are separate geometry.
 start=(-1.24,-.02,1.19);end=(-3.94,-.043,4.68);length=distance(start,end)
 direction=unit((end[0]-start[0],0,end[2]-start[2]));across=unit(cross(UP,direction))
 def bridge(t):return add(blend(start,end,t),(0,-.19*math.sin(PI*t),0))
 for i in range(24):
  t=(i+.5)/24;p=bridge(t);w=.39+.045*noise(i);dz=.018*(noise(i+61)-.5)
  s.beam(add(p,mul(across,-w)),add(p,mul(across,w+dz)),length/24*.83,.078,'wood',dye((.80,.65,.47),.74+.30*noise(2*i)),.014,direction)
  for sign in [-1,1]:
   bolt=add(p,add(mul(across,sign*(w-.062)),(0,.052,0)));s.lathe(bolt,UP,[(0,.012),(.012,.011),(.014,.001)],'iron',IRON,7)
 for sign in [-1,1]:
  def cable(t,y):
   return add(bridge(t),add(mul(across,sign*(.43+.038*math.sin(t*PI))),(0,y-.095*math.sin(PI*t),0)))
  for h in [-.041,.41,.72]:
   s.pipe([cable(i/34,h) for i in range(35)],.027 if h==.72 else .017,'hide',ROPE,8)
  for k in range(9):
   t=k/8;s.pipe([cable(t,0),cable(t,.72)],.018,'hide',ROPE,7)
   if k%4==0:s.pipe([cable(t,-.06),cable(t,.86)],.052,'wood',DARKWOOD,10)
 # An open mountain way station on the far bridge abutment. Curved tiled roofs and bracket arms have thickness.
 o=(-4.40,-.050,5.66)
 for dx in [-.77,.77]:
  for dz in [-.68,.68]:
   p=add(o,(dx,0,dz))
   s.lathe(p,UP,[(0,.17),(.12,.18),(.18,.12),(.24,.096),(1.66,.084),(1.73,.13)],'wood',CEDAR,16)
   for sign in [-1,1]:s.beam(add(p,(0,1.35,0)),add(p,(sign*.32,1.69,0)),.069,.092,'wood',RED,.013)
 s.box(add(o,(0,.01,0)),(2.21,.19,1.99),'masonry',INK,.05)
 for d in [-1,1]:
  s.beam(add(o,(-1.03,1.74,d*.72)),add(o,(1.03,1.74,d*.72)),.16,.14,'wood',CEDAR,.019)
 for i in range(4):
  def roofp(x,t):
   r=1.48*(1-.77*t);h=1.78+.73*t+.21*t*t+.25*abs(x)**3*(1-t)
   return add(o,[(x*r,h,r),(r,h,-x*r),(-x*r,h,-r),(-r,h,x*r)][i])
  for j in range(20):
   a=-1+j/10;b=-1+(j+1)/10
   for k in range(4):
    t=k/4;u=(k+1)/4;pts=[roofp(a,t),roofp(b,t),roofp(b,u),roofp(a,u)]
    s.face(pts,'basalt',(.38,.54,.61),UP);s.face([add(p,(0,-.073,0)) for p in pts],'wood',DARKWOOD,(0,-1,0))
   s.pipe([add(roofp(a,k/6),(0,.022,0)) for k in range(7)],.026,'basalt',(.58,.69,.70),7)
   s.pipe([roofp(a,0),roofp(b,0)],.023,'brass',BRONZE,6)
 s.lathe(add(o,(0,2.63,0)),UP,[(0,.27),(.12,.22),(.19,.12),(.24,.17),(.35,.10),(.49,.021),(.50,0)],'brass',BRONZE,24)
 # A lasting navigation mark, with deeply incised compass points on the instrument abutment.
 for i in range(8):
  q=i*TAU/8;p=(2.94,.193,4.17);d=polar(1,q); side=cross(UP,d)
  s.face([add(p,mul(d,.47)),add(p,add(mul(d,.62),mul(side,.037))),add(p,mul(d,.85)),add(p,add(mul(d,.62),mul(side,-.037)))],'brass',BRONZE,UP)
 s.save(folder)

if __name__=='__main__':
 target=Path(__file__).resolve().parents[2]/'unity/Assets/Resources/DollFight/StageCraft/Sets'
 for model in [quake,swing,dock,belfry,peak]:model(target)

