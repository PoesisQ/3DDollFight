using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    // Each set produces one opaque mesh. Vertex channels select finishes and carry wind weights.
    // Coordinates are in metres in stage space, with +Z behind the fighting lane.
    sealed class ArenaMesh
    {
        internal enum Finish { Stone, Iron, Brass, Enamel, Cloth, Lamp, Deck, Marble, Slate }
        readonly List<Vector3> positions = new List<Vector3>(12000);
        readonly List<Vector3> normals = new List<Vector3>(12000);
        readonly List<Color32> colors = new List<Color32>(12000);
        readonly List<Vector2> types = new List<Vector2>(12000);
        readonly List<int> triangles = new List<int>(20000);
        public int Faces => triangles.Count/3;

        void Vertex(Vector3 p, Vector3 n, Color32 color, Finish finish, float wind)
        {
            positions.Add(p); normals.Add(n); colors.Add(color); types.Add(new Vector2((int)finish,wind));
        }

        public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color,Finish finish,
            float windA=0,float windB=0,float windC=0,float windD=0)
        {
            Vector3 n=Vector3.Cross(b-a,c-a).normalized;
            int start=positions.Count;
            Vertex(a,n,color,finish,windA); Vertex(b,n,color,finish,windB);
            Vertex(c,n,color,finish,windC); Vertex(d,n,color,finish,windD);
            triangles.Add(start); triangles.Add(start+1); triangles.Add(start+2);
            triangles.Add(start); triangles.Add(start+2); triangles.Add(start+3);
        }

        public void Triangle(Vector3 a,Vector3 b,Vector3 c,Color color,Finish finish)
        {
            Vector3 normal=Vector3.Cross(b-a,c-a).normalized;
            int start=positions.Count;
            Vertex(a,normal,color,finish,0);Vertex(b,normal,color,finish,0);Vertex(c,normal,color,finish,0);
            triangles.Add(start);triangles.Add(start+1);triangles.Add(start+2);
        }

        public void Box(Vector3 center,Vector3 size,Color color,Finish finish,Quaternion rotation)
        {
            Vector3 x=rotation*Vector3.right*(size.x*.5f), y=rotation*Vector3.up*(size.y*.5f), z=rotation*Vector3.forward*(size.z*.5f);
            Quad(center-x+y-z,center-x+y+z,center+x+y+z,center+x+y-z,color,finish);
            Quad(center-x-y+z,center-x-y-z,center+x-y-z,center+x-y+z,color,finish);
            Quad(center-x-y-z,center-x+y-z,center+x+y-z,center+x-y-z,color,finish);
            Quad(center+x-y+z,center+x+y+z,center-x+y+z,center-x-y+z,color,finish);
            Quad(center-x-y+z,center-x+y+z,center-x+y-z,center-x-y-z,color,finish);
            Quad(center+x-y-z,center+x+y-z,center+x+y+z,center+x-y+z,color,finish);
        }
        public void Box(Vector3 center,Vector3 size,Color color,Finish finish) => Box(center,size,color,finish,Quaternion.identity);
        public void Bar(Vector3 a,Vector3 b,float width,float depth,Color color,Finish finish)
        {
            Vector3 delta=b-a;
            if(delta.sqrMagnitude<.000001f) return;
            Box((a+b)*.5f,new Vector3(width,delta.magnitude,depth),color,finish,Quaternion.FromToRotation(Vector3.up,delta));
        }

        // Swept regular sections with shared radial normals give pillars, ropes and rings a rounded silhouette.
        public void Tube(Vector3 a,Vector3 b,float low,float high,Color color,Finish finish,int sides=12)
        {
            Vector3 delta=b-a;
            if(delta.sqrMagnitude<.0000001f) return;
            Vector3 axis=delta.normalized;
            Vector3 u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.93f?Vector3.forward:Vector3.up).normalized;
            Vector3 v=Vector3.Cross(axis,u);
            int start=positions.Count;
            for(int i=0;i<=sides;i++)
            {
                float angle=2*Mathf.PI*i/sides;
                Vector3 radial=u*Mathf.Cos(angle)+v*Mathf.Sin(angle);
                Vector3 n=(radial+axis*((low-high)/delta.magnitude)).normalized;
                Vertex(a+radial*low,n,color,finish,0); Vertex(b+radial*high,n,color,finish,0);
                if(i==sides) break;
                int j=start+2*i;
                triangles.Add(j);triangles.Add(j+2);triangles.Add(j+1);
                triangles.Add(j+2);triangles.Add(j+3);triangles.Add(j+1);
            }
        }
        public void Lathe(Vector3 origin,Vector2[] profile,Color color,Finish finish,int sides=20)
        {
            for(int step=1;step<profile.Length;step++)
                Tube(origin+Vector3.up*profile[step-1].y,origin+Vector3.up*profile[step].y,
                    profile[step-1].x,profile[step].x,color,finish,sides);
        }
        public void Ring(Vector3 center,Vector3 x,Vector3 y,float radius,float thickness,Color color,Finish finish,int segments=40)
        {
            Vector3 p=center+x*radius;
            for(int i=1;i<=segments;i++)
            {
                float a=(2*Mathf.PI*i)/segments;
                Vector3 q=center+(x*Mathf.Cos(a)+y*Mathf.Sin(a))*radius;
                Tube(p,q,thickness,thickness,color,finish,6);p=q;
            }
        }
        public Mesh Bake(string name)
        {
            var mesh=new Mesh {name=name};
            if(positions.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(positions);mesh.SetNormals(normals);mesh.SetColors(colors);mesh.SetUVs(1,types);
            mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
            mesh.bounds=new Bounds(mesh.bounds.center,mesh.bounds.size+Vector3.one*.55f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
