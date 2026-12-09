"""Build the repeatable wind spectrum, shoreline masks, and native set reflection panoramas."""
import argparse
import math
import re
import uuid
from pathlib import Path
import numpy as np
from PIL import Image

ROOT=Path(__file__).resolve().parents[2]/'unity/Assets/Resources/DollFight'
DEST=ROOT/'StageCraft/Water'
def meta(path,base,changes=None):
    text=base.read_text()
    stamp=uuid.uuid5(uuid.NAMESPACE_URL,'dollfight/water/'+path.name).hex
    text=re.sub(r'guid: [0-9a-f]+','guid: '+stamp,text,count=1)
    for a,b in (changes or {}).items():text=text.replace(a,b)
    Path(str(path)+'.meta').write_text(text,encoding='utf8')

def save(path,data,repeat=False):
    Image.fromarray(np.uint8(np.clip(data,0,1)*255+.5)).save(path,optimize=True)
    meta(path,ROOT/'StageCraft/Surfaces/iron-normal.jpg.meta',{} if repeat else {'wrapU: 0':'wrapU: 1','wrapV: 0':'wrapV: 1'})

def data_maps():
    n=512;rng=np.random.default_rng(718)
    fy,fx=np.meshgrid(np.fft.fftfreq(n)*n,np.fft.fftfreq(n)*n,indexing='ij')
    power=np.hypot(fx,fy)
    wind=(fx*.63+fy*.78)/np.maximum(power,1)
    band=np.exp(-.5*(np.log(np.maximum(power,1)/9)/.71)**2)*(.095+.905*wind**4)
    band[0,0]=0
    f=np.fft.fft2(rng.standard_normal((n,n)))*np.sqrt(band)/np.maximum(power,1)**1.2
    def field(v):return np.fft.ifft2(v).real
    h=field(f);dx=field(1j*fx*f);dy=field(1j*fy*f)
    # Textures are saved top-down; Unity V increases from the bottom of the image.
    sigma=max(dx.std(),dy.std())
    save(DEST/'wind-slope.png',np.stack([.5+.147*dx/sigma,.5-.147*dy/sigma,.5+.143*h/h.std()],axis=2),True)
    # Signed distance to submerged piles and hulls. Shelter is a separate, wider band.
    x,z=np.meshgrid((np.arange(n)+.5)*32/n-16,16-(np.arange(n)+.5)*32/n)
    def rect(cx,cz,w,d):
        px=np.abs(x-cx)-w/2;pz=np.abs(z-cz)-d/2
        return np.hypot(np.maximum(px,0),np.maximum(pz,0))+np.minimum(np.maximum(px,pz),0)
    def circle(px,pz,r):return np.hypot(x-px,z-pz)-r
    for day in (False,True):
        if day:
            sd=np.full(x.shape,100.)
            for zz in (-4.30,-2.30,0,2.30,4.30):
                for xx in (-4.72,-2.4,0,2.4,4.72):sd=np.minimum(sd,circle(xx,zz,.15))
            for i in range(4):
                a=.18+i*math.pi/2
                for side,rr in [(s,r) for s in (-1.94,1.94) for r in (6.72,8.71)]+[(-.48,5.95),(.48,5.95)]:
                    sd=np.minimum(sd,circle(rr*math.cos(a)+side*math.sin(a),rr*math.sin(a)-side*math.cos(a),.15))
            shelter=rect(0,0,10.7,9.6)
        else:
            sd=np.full(x.shape,100.)
            for sign in (-1,1):
                for xx,zz in [(3.84,3.45),(3.84,5.49),(3.84,7.53)]+[(xx,zz) for xx in (6.29,8.62) for zz in (3.45,5.90,8.31)]:
                    sd=np.minimum(sd,rect(sign*xx,zz,.43,.44))
            hull=np.sqrt(((x+.70)/4.06)**2+((z-8)/1.04)**2)-1
            sd=np.minimum(sd,hull)
            shelter=np.minimum(np.minimum(rect(-6.29,5.88,5.42,5.62),rect(6.29,5.88,5.42,5.62)),rect(0,-.15,13,7.40))
        nearest=np.maximum(sd,0)
        red=np.exp(-(nearest/.108)**2)
        green=np.maximum(.72*np.exp(-nearest/1.10),.89*np.exp(-np.maximum(shelter,0)/1.8))
        blue=.45+.25*np.sin(x*3.1+z*2.7)*np.cos(z*4.63-x*.7)
        fade=np.clip((16-np.maximum(np.abs(x),np.abs(z)))*2,0,1)
        save(DEST/('shore-dohyo.png' if day else 'shore-quay.png'),np.stack([red*fade,green*fade,blue*fade],axis=2))
    meta(DEST,ROOT/'StageCraft/Surfaces.meta')
    meta(ROOT/'Shaders/HarbourWater.shader',ROOT/'Shaders/StageCraft.shader.meta')
    # The runtime script lives beside the other stage lifecycle components.
    src=ROOT.parents[2]/'Packages/com.dollfight.humanoid/Runtime'
    meta(src/'HarbourWater.cs',src/'DuelArenaScenery.cs.meta')

def reflections(folder,scene):
    # Cameras look along face.forward with face.up. ReadPixels exports bottom-left textures as upright images.
    basis={'px':((1,0,0),(0,1,0)),'nx':((-1,0,0),(0,1,0)),'py':((0,1,0),(0,0,-1)),'ny':((0,-1,0),(0,0,1)),'pz':((0,0,1),(0,1,0)),'nz':((0,0,-1),(0,1,0))}
    w,h=2048,1024
    ang=((np.arange(w)+.5)/w-.5)*2*math.pi;lat=(.5-(np.arange(h)+.5)/h)*math.pi
    c=np.cos(lat)[:,None];one=np.ones((1,w))
    vec=np.stack([c*np.sin(ang),np.sin(lat)[:,None]*one,c*np.cos(ang)],axis=2)
    axis=np.argmax(np.abs(vec),axis=2)
    for label in ['a','b']:
        out=np.zeros((h,w,3),dtype=np.uint8)
        for name,(forward,up) in basis.items():
            dim=np.argmax(np.abs(forward));mask=(axis==dim)&(vec[:,:,dim]*forward[dim]>0)
            v=vec[mask];denom=v@forward;u=(1+(v@np.cross(up,forward))/denom)*.5;t=(1-(v@up)/denom)*.5
            face=np.asarray(Image.open(folder/(scene+'-'+label+'-'+name+'.png')).convert('RGB'))
            xx=np.clip(u*face.shape[1]-.5,0,face.shape[1]-1.001);yy=np.clip(t*face.shape[0]-.5,0,face.shape[0]-1.001)
            ix=xx.astype(int);iy=yy.astype(int);dx=(xx-ix)[:,None];dy=(yy-iy)[:,None]
            out[mask]=(1-dy)*((1-dx)*face[iy,ix]+dx*face[iy,ix+1])+dy*((1-dx)*face[iy+1,ix]+dx*face[iy+1,ix+1])
        path=DEST/(scene+'-'+label+'.jpg')
        Image.fromarray(out).save(path,quality=94,subsampling=0,optimize=True)
        meta(path,ROOT/'StageSets/peak.png.meta',{'wrapU: 1':'wrapU: 0','filterMode: 1':'filterMode: 2','aniso: 8':'aniso: 1'})
        print(path.name)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--probes',type=Path);parser.add_argument('--scene',choices=['dohyo','quay'])
    args=parser.parse_args();DEST.mkdir(parents=True,exist_ok=True)
    if args.probes:reflections(args.probes,args.scene)
    else:data_maps()

