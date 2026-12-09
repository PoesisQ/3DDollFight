"""Small offline mesh authoring tools. Distances and UV repeats use metres, with Y up."""
from array import array
from collections import defaultdict
from pathlib import Path
import json
import math
import struct
import uuid
import numpy as np

PI=math.pi
TAU=2*PI
UP=(0.,1.,0.)
X=(1.,0.,0.)
Z=(0.,0.,1.)
WHITE=(1.,1.,1.)
def add(a,b): return (a[0]+b[0],a[1]+b[1],a[2]+b[2])
def sub(a,b): return (a[0]-b[0],a[1]-b[1],a[2]-b[2])
def mul(a,s): return (a[0]*s,a[1]*s,a[2]*s)
def dot(a,b): return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]
def cross(a,b): return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])
def unit(a): return mul(a,1/max(1e-12,math.sqrt(dot(a,a))))
def distance(a,b): return math.dist(a,b)
def blend(a,b,t): return add(mul(a,1-t),mul(b,t))
def polar(r,angle,y=0): return (r*math.cos(angle),y,r*math.sin(angle))
def xy(r,a): return (r*math.cos(a),r*math.sin(a),0.)
def noise(i): return math.sin(i*76.781+19.41)*43758.543%1
def dye(c,s): return tuple(max(0.,min(1.,v*s)) for v in c)
def basis(axis):
 d=unit(axis); u=unit(cross(d,Z if abs(d[2])<.88 else X))
 return u,unit(cross(d,u))

class Stream:
 def __init__(self):
  self.pos=array('f'); self.norm=array('f'); self.uv=array('f');self.color=bytearray()
  self.indices=array('I');self.vertices={}
 def vertex(self,p,n,uv,color):
  key=(*p,*n,*uv,*color);idx=self.vertices.get(key)
  if idx is None:
   idx=len(self.vertices);self.vertices[key]=idx
   self.pos.extend((p[0],p[1],-p[2]));self.norm.extend((n[0],n[1],-n[2]))
   self.uv.extend((uv[0],1-uv[1]));self.color.extend(color)
  return idx

class Scene:
 def __init__(self,name):
  self.name=name;self.groups={};self.pivots={};self.group('Structure')
 def group(self,name,pivot=(0,0,0)):
  self.data=self.groups.setdefault(name,defaultdict(Stream));self.pivots[name]=pivot;self.pivot=pivot
 def face(self,pts,mat,color=WHITE,hint=None,normals=None,uv=None):
  n=unit(cross(sub(pts[1],pts[0]),sub(pts[2],pts[0])))
  if dot(n,n)<.1:return
  if hint is not None and dot(n,hint)<0:
   pts=pts[::-1];n=mul(n,-1)
   if normals is not None:normals=normals[::-1]
   if uv is not None:uv=uv[::-1]
  if uv is None:
   if abs(n[1])>.65:uv=[(p[0],p[2]) for p in pts]
   elif abs(n[0])>.68:uv=[(p[2],p[1]) for p in pts]
   else:uv=[(p[0],p[1]) for p in pts]
  color=tuple(max(0,min(255,round(x*255))) for x in color)+(255,)
  stream=self.data[mat];idx=[stream.vertex(sub(p,self.pivot),normals[k] if normals is not None else n,uv[k],color) for k,p in enumerate(pts)]
  for k in range(1,len(idx)-1):stream.indices.extend((idx[0],idx[k+1],idx[k]))
 def beam(self,a,b,width,depth,mat,color=WHITE,bevel=.025,side=None):
  axis=unit(sub(b,a));length=distance(a,b)
  if length<.002:return
  if side is None:
   side=X if abs(axis[1])>.92 else unit(cross(UP,axis))
  u=unit(sub(side,mul(axis,dot(axis,side))));v=unit(cross(u,axis))
  w=width/2;h=depth/2;ch=min(bevel,w*.52,h*.52,length*.15)
  section=[(-w+ch,-h),(w-ch,-h),(w,-h+ch),(w,h-ch),(w-ch,h),(-w+ch,h),(-w,h-ch),(-w,-h+ch)]
  rings=[]
  for t,shrink in [(0,1),(ch,0),(length-ch,0),(length,1)]:
   ctr=add(a,mul(axis,t));rings.append([add(ctr,add(mul(u,x*(1-.75*ch/w*shrink)),mul(v,y*(1-.75*ch/h*shrink)))) for x,y in section])
  for j in range(3):
   for i in range(8):
    k=(i+1)%8; radial=add(mul(u,section[i][0]+section[k][0]),mul(v,section[i][1]+section[k][1]))
    pts=[rings[j][i],rings[j+1][i],rings[j+1][k],rings[j][k]]
    uv=[(dot(sub(p,a),axis),dot(sub(p,a),unit(sub(pts[3],pts[0])))) for p in pts]
    self.face(pts,mat,color,radial,uv=uv)
  self.face(rings[0],mat,color,mul(axis,-1));self.face(rings[-1],mat,color,axis)
 def box(self,c,size,mat,color=WHITE,b=.025):
  h=(0,size[1]/2,0);self.beam(sub(c,h),add(c,h),size[0],size[2],mat,color,b)
 def lathe(self,o,axis,profile,mat,color=WHITE,sides=32):
  """Turned profile. Entries are (axial distance, radius), which also allows overhangs."""
  axis=unit(axis);u,v=basis(axis);angles=[i*TAU/sides for i in range(sides+1)]
  radii=[add(mul(u,math.cos(a)),mul(v,math.sin(a))) for a in angles]
  for j,((h0,r0),(h1,r1)) in enumerate(zip(profile,profile[1:])):
   if r0==r1==0:continue
   ca=add(o,mul(axis,h0));cb=add(o,mul(axis,h1))
   for i in range(sides):
    e,f=radii[i:i+2];a=add(ca,mul(e,r0));b=add(cb,mul(e,r1));c=add(cb,mul(f,r1));d=add(ca,mul(f,r0))
    na=unit(add(mul(e,h1-h0),mul(axis,r0-r1)));nb=unit(add(mul(f,h1-h0),mul(axis,r0-r1)))
    st=i/sides*TAU*max(r0,r1);en=(i+1)/sides*TAU*max(r0,r1)
    pts=[a,b,c,d];ns=[na,na,nb,nb];uv=[(st,h0),(st,h1),(en,h1),(en,h0)]
    if r0<.00001: pts=pts[:3];ns=ns[:3];uv=uv[:3]
    elif r1<.00001:pts=[a,b,d];ns=[na,na,nb];uv=[uv[0],uv[1],uv[3]]
    self.face(pts,mat,color,na,ns,uv)
 def pipe(self,path,radius,mat,color=WHITE,sides=8):
  if len(path)<2:return
  closed=distance(path[0],path[-1])<.00001
  if closed:path=path[:-1]
  rows=[];lengths=[];prior=None;along=0
  for i,p in enumerate(path):
   prev=path[i-1] if i or closed else p
   nex=path[(i+1)%len(path)] if closed or i<len(path)-1 else p
   axis=unit(sub(nex,prev))
   u=basis(axis)[0] if prior is None else unit(sub(prior,mul(axis,dot(axis,prior))))
   if dot(u,u)<.1:u=basis(axis)[0]
   prior=u;v=cross(axis,u)
   ring=[add(mul(u,math.cos(a*TAU/sides)),mul(v,math.sin(a*TAU/sides))) for a in range(sides)]
   rows.append([(add(p,mul(n,radius)),n) for n in ring])
   if i:along+=distance(path[i-1],p)
   lengths.append(along)
  if closed:rows.append(rows[0]);lengths.append(along+distance(path[-1],path[0]))
  for j in range(len(rows)-1):
   for i in range(sides):
    k=(i+1)%sides;stuff=[rows[j][i],rows[j+1][i],rows[j+1][k],rows[j][k]]
    ps,ns=zip(*stuff);a=i*TAU/sides*radius;b=(i+1)*TAU/sides*radius
    self.face(ps,mat,color,ns[0],ns,[(lengths[j],a),(lengths[j+1],a),(lengths[j+1],b),(lengths[j],b)])
 def ring(self,c,u,v,r,tube,mat,color=WHITE,steps=64,sides=8):
  self.pipe([add(c,add(mul(u,math.cos(a*TAU/steps)*r),mul(v,math.sin(a*TAU/steps)*r))) for a in range(steps+1)],tube,mat,color,sides)
 def sector(self,c,u,v,normal,r0,r1,a,b,low,high,mat,color=WHITE,segments=3,bevel=.016):
  def at(r,t,h):return add(c,add(mul(normal,h),add(mul(u,math.cos(t)*r),mul(v,math.sin(t)*r))))
  ch=min(bevel,(r1-r0)*.15,(high-low)*.3)
  for i in range(segments):
   t=a+(b-a)*i/segments;q=a+(b-a)*(i+1)/segments
   self.face([at(r0+ch,t,high),at(r1-ch,t,high),at(r1-ch,q,high),at(r0+ch,q,high)],mat,color,normal)
   for r,inner in [(r0,1),(r1,-1)]:
    if r<.0001:continue
    h=mul(add(mul(u,math.cos((t+q)/2)),mul(v,math.sin((t+q)/2))),-inner)
    self.face([at(r,t,low),at(r,q,low),at(r,q,high-ch),at(r,t,high-ch)],mat,dye(color,.88),h)
    self.face([at(r,t,high-ch),at(r,q,high-ch),at(r+ch*inner,q,high),at(r+ch*inner,t,high)],mat,color,add(h,normal))
  for t in [a,b]:
   self.face([at(r0,t,low),at(r1,t,low),at(r1,t,high-ch),at(r0,t,high-ch)],mat,dye(color,.79))
 def save(self,folder):
  folder.mkdir(parents=True,exist_ok=True);path=folder/(self.name+'.glb')
  buf=bytearray();views=[];acc=[];mats=[];meshes=[];nodes=[];names=[];faces=0
  def accessor(data,shape,datatype,dim,normalize=False,extrema=False):
   buf.extend(bytes((-len(buf))%4));p=len(buf);buf.extend(data.tobytes())
   views.append(dict(buffer=0,byteOffset=p,byteLength=len(buf)-p,target=34963 if dim==1 else 34962))
   a=dict(bufferView=len(views)-1,componentType=datatype,count=len(data)//dim,type=shape)
   if normalize:a['normalized']=True
   if extrema:
    ar=np.frombuffer(data,dtype='<f4').reshape(-1,dim);a['min']=ar.min(axis=0).tolist();a['max']=ar.max(axis=0).tolist()
   acc.append(a);return len(acc)-1
  for group,parts in self.groups.items():
   primitives=[]
   for name,s in parts.items():
    if not s.indices:continue
    if name not in names:
     names.append(name);mats.append(dict(name=name,doubleSided=True,pbrMetallicRoughness=dict(metallicFactor=0.,roughnessFactor=.7)))
    attrs=dict(POSITION=accessor(s.pos,'VEC3',5126,3,extrema=True),NORMAL=accessor(s.norm,'VEC3',5126,3),TEXCOORD_0=accessor(s.uv,'VEC2',5126,2),COLOR_0=accessor(memoryview(s.color),'VEC4',5121,4,True))
    inds=s.indices if len(s.vertices)>65535 else array('H',s.indices)
    primitives.append(dict(attributes=attrs,indices=accessor(inds,'SCALAR',5125 if inds.itemsize==4 else 5123,1),material=names.index(name))); faces+=len(inds)//3
   if not primitives:continue
   p=self.pivots[group];nodes.append(dict(name=group,mesh=len(meshes),translation=[p[0],p[1],-p[2]]))
   meshes.append(dict(name=group,primitives=primitives))
  doc=dict(asset=dict(version='2.0',generator='DollFight stage workshop'),scene=0,scenes=[dict(nodes=list(range(len(nodes))))],nodes=nodes,meshes=meshes,materials=mats,bufferViews=views,accessors=acc,buffers=[dict(byteLength=len(buf))])
  js=json.dumps(doc,separators=(',',':')).encode();js+=b' '*(-len(js)%4);buf.extend(bytes(-len(buf)%4))
  path.write_bytes(struct.pack('<4sII',b'glTF',2,28+len(js)+len(buf))+struct.pack('<I4s',len(js),b'JSON')+js+struct.pack('<I4s',len(buf),b'BIN\0')+buf)
  meta=path.with_suffix('.glb.meta')
  if not meta.exists():meta.write_text('fileFormatVersion: 2\nguid: '+uuid.uuid5(uuid.NAMESPACE_URL,'dollfight/stage/'+self.name).hex+'\nScriptedImporter:\n  internalIDToNameTable: []\n  externalObjects: {}\n  serializedVersion: 2\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n  script: {fileID: 11500000, guid: cc45016b844e7624dae3aec10fb443ea, type: 3}\n  m_reverseAxis: 1\n  m_renderPipeline: 0\n')
  print(path.name,faces,'triangles',len(nodes),'nodes',flush=True)

