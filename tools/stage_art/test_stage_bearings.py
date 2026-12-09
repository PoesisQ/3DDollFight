"""Regression checks against the exported triangles, in Unity stage coordinates.

Run python tools/stage_art/test_stage_bearings.py after regenerating the sets.
"""
import json
import math
import struct
import unittest
from pathlib import Path
import numpy as np

SETS=Path(__file__).resolve().parents[2]/'unity/Assets/Resources/DollFight/StageCraft/Sets'

class Part:
    def __init__(self,origin,triangles):
        self.origin=origin
        self.faces=triangles
    def levels(self,x,z):
        return self.crossings(1,x,z)
    def crossings(self,axis,first,second):
        # Intersect a line parallel to axis with the two-sided mesh.
        i,j=[k for k in range(3) if k!=axis]
        a,b,c=np.moveaxis(self.faces,1,0)
        ux,uz=(b-a)[:,i],(b-a)[:,j];vx,vz=(c-a)[:,i],(c-a)[:,j]
        det=ux*vz-uz*vx
        nonvertical=np.abs(det)>1e-8
        divisor=np.where(nonvertical,det,1.)
        xx,zz=first-a[:,i],second-a[:,j]
        u=(xx*vz-zz*vx)/divisor;v=(ux*zz-uz*xx)/divisor
        inside=nonvertical&(u>=-1e-6)&(v>=-1e-6)&(u+v<=1.000001)
        return (a[:,axis]+u*(b-a)[:,axis]+v*(c-a)[:,axis])[inside]

def model(name,folder=SETS):
    buf=(folder/(name+'.glb')).read_bytes();size=struct.unpack_from('<I',buf,12)[0]
    doc=json.loads(buf[20:20+size]);data=memoryview(buf)[28+size:]
    def read(i):
        a=doc['accessors'][i];view=doc['bufferViews'][a['bufferView']]
        v=np.frombuffer(data,{5126:'<f4',5123:'<u2',5125:'<u4'}[a['componentType']],count=a['count']*(3 if a['type']=='VEC3' else 1),offset=view['byteOffset']+a.get('byteOffset',0))
        return v.reshape(-1,3) if a['type']=='VEC3' else v
    out={}
    for node in doc['nodes']:
        origin=np.array(node.get('translation',[0,0,0]))*[1,1,-1]
        pieces=[]
        for primitive in doc['meshes'][node['mesh']]['primitives']:
            p=read(primitive['attributes']['POSITION'])*[1,1,-1]+origin
            pieces.append(p[read(primitive['indices']).reshape(-1,3)])
        out[node['name']]=Part(origin,np.concatenate(pieces))
    return out

class Bearings(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.quay=model('QuayMachinery');cls.belfry=model('BelfryVault');cls.summit=model('SummitSanctum');cls.dohyo=model('QuakeDohyo')

    def test_all_36_container_corners_have_a_seat(self):
        for stack,count in [('West',2),('WestRear',2),('East',2),('EastRear',3)]:
            lower=self.quay[('West' if stack.startswith('West') else 'East')+'Apron']
            for i in range(count):
                box=self.quay['Cargo'+stack+str(i)]
                x,y,z=box.origin
                for a in (-1,1):
                    for b in (-1,1):
                        px=x+a*1.454;pz=z+b*.559
                        values=box.levels(px,pz);support=lower.levels(px,pz)
                        self.assertTrue(values.size and support.size,(stack,i,a,b))
                        self.assertAlmostEqual(min(values),max(support),places=4,msg=(stack,i,a,b))
                lower=box

    def test_wheelhouse_roof_and_recessed_glazing(self):
        cabin=self.quay['Wheelhouse'];roof=self.quay['WheelhouseRoof']
        x,y,z=cabin.origin
        for dx in (-1.18,0,1.18):
            for dz in (-.75,.75):
                self.assertAlmostEqual(max(cabin.levels(x+dx,z+dz)),
                                       min(roof.levels(x+dx,z+dz)),places=5)
        # Trace through both opposed walls at each light. The pane sits behind
        # the wall above and below it, with a sloped metal rebate on either side.
        for axis,span,depth,count in [(2,1.24,.79,4),(0,.79,1.24,2)]:
            pitch=2*span/count
            for bay in range(count):
                center=cabin.origin[2-axis]-span+(bay+.5)*pitch
                for height,u,recess in [(1.16,center,0),(1.75,center,0),(1.45,center,.035),
                                        (1.45,center+pitch/2-.081,.0115)]:
                    coords=(u,y+height) if axis==2 else (y+height,u)
                    hits=cabin.crossings(axis,*coords)-cabin.origin[axis]
                    np.testing.assert_allclose([min(hits),max(hits)],[-depth+recess,depth-recess],atol=1e-4)

    def test_quay_crane_feet_heel_pin_and_hoist(self):
        tower=self.quay['CraneTower'];apron=self.quay['WestApron']
        for dx in (-.44,.44):
            for dz in (-.56,.56):
                x=tower.origin[0]+dx;z=tower.origin[2]+dz
                self.assertAlmostEqual(min(tower.levels(x,z)),max(apron.levels(x,z)),places=5)
        jib=self.quay['CraneJib'];tackle=self.quay['CraneTackle']
        x,y,z=jib.origin
        axle=tower.crossings(2,x,y)
        heel=jib.crossings(2,x,y)
        self.assertLess(min(axle),min(heel));self.assertGreater(max(axle),max(heel))
        # At the two outgoing tangents the head sheave encloses the rope falls.
        x,y,z=tackle.origin
        for dx in (-.114,.114):
            wheel=jib.crossings(2,x+dx,y-.005)
            rope=tackle.crossings(2,x+dx,y-.005)
            self.assertLess(min(wheel),min(rope));self.assertGreater(max(wheel),max(rope))

    def test_statue_caps_and_trestle_feet(self):
        for side in ['West','East']:
            for row in ['Rear','Front']:
                cap=self.belfry['Seat_'+side+row];x,y,z=cap.origin
                for dx in (-.22,.22):
                    for dz in (-.21,.21):
                        levels=cap.levels(x+dx,z+dz)
                        self.assertAlmostEqual(max(levels),y,places=4)
                        self.assertLessEqual(min(levels),0)
        # Test the source scan's actual lowest vertices, including the asymmetric tips of its carved base.
        statue=model('gothic_statue',SETS.parent/'Props')['gothic_statue'].faces.reshape(-1,3)
        center=(statue.min(axis=0)+statue.max(axis=0))*.5
        foot=np.unique(statue[statue[:,1]<statue[:,1].min()+.025],axis=0)-center
        for label,sign in [('West',-1),('East',1)]:
            for row,size,degrees in [('Front',1.74,24),('Rear',1.90,31)]:
                cap=self.belfry['Seat_'+label+row];x,h,z=cap.origin
                scale=size/np.ptp(statue[:,1]);yaw=math.radians(180-sign*degrees)
                for u,_,v in foot*scale:
                    xx=x+u*math.cos(yaw)+v*math.sin(yaw);zz=z-u*math.sin(yaw)+v*math.cos(yaw)
                    support=cap.levels(xx,zz)
                    self.assertTrue(support.size,(row,xx,zz))
                    self.assertAlmostEqual(max(support),h,places=4)
        frame=self.belfry['BellTrestle']
        for sx in (-1,1):
            for sz in (-1,1):
                self.assertLessEqual(min(frame.levels(-1.43+sx*.78,5.53+sz*.52)),0)
        axis=self.belfry['BellCasting'].origin
        for sx in (-1,1):
            px=axis[0]+sx*.78
            support=frame.levels(px,axis[2]);shaft=self.belfry['BellCasting'].levels(px,axis[2])
            self.assertLess(min(support),min(shaft))
            self.assertGreater(max(support),max(shaft))

    def test_instrument_bridge_and_poles_are_on_real_rock(self):
        rock=self.summit['ContinuousRidge']
        for name,rx,rz,sides in [('ObservatoryTerrace',1.73,1.59,12),('PavilionTerrace',1.66,1.51,10),('BridgeEastLanding',.59,.53,8),('BridgeWestLanding',.65,.54,8)]:
            part=self.summit[name];x,y,z=part.origin
            for i in range(sides):
                a=(i+.5)*2*math.pi/sides
                # The bottom vertices of each skirt lie below the triangle surface at both ends.
                px=x+1.06*rx*math.cos(a);pz=z+1.06*rz*math.sin(a)
                vertices=part.faces.reshape(-1,3)
                matches=vertices[np.hypot(vertices[:,0]-px,vertices[:,2]-pz)<.001,1]
                self.assertTrue(matches.size,name)
                self.assertLess(min(matches),max(rock.levels(px,pz))-.10,name)
        for name in ['PennantFootWest','PennantFootEast']:
            part=self.summit[name];x,y,z=part.origin
            self.assertLess(part.faces[:,:,1].min(),max(rock.levels(x,z)))
        base=self.summit['ArmillaryPlinth'];deck=self.summit['ObservatoryTerrace']
        x,_,z=base.origin
        for dx,dz in [(.41,.15),(-.35,.21)]:
            self.assertLess(min(base.levels(x+dx,z+dz)),max(deck.levels(x+dx,z+dz)))
        rotor=self.summit['ArmillaryRotor']
        x,y,z=rotor.origin
        for sx in (-1,1):
            axle=rotor.levels(x+sx*.94,z);bearing=base.levels(x+sx*.94,z)
            self.assertLess(min(bearing),min(axle));self.assertGreater(max(bearing),max(axle))

    def test_water_has_a_real_wave_mesh_at_each_stage_waterline(self):
        for scene,y in [(self.dohyo,-1.01),(self.quay,-.70)]:
            water=scene['WaterSurface'].faces
            self.assertGreater(len(water),4000)
            self.assertLess(np.max(np.abs(water[:,:,1]-y)),.00001)

if __name__=='__main__':unittest.main()

