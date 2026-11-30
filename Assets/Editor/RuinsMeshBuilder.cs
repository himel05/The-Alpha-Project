using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlphaProject.Editor
{
    // Meshes use metres for UV scale and separate face vertices for crisp broken edges.
    internal sealed class RuinsMeshBuilder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector2> uv = new List<Vector2>();
        private readonly List<int> triangles = new List<int>();
        public int VertexCount => vertices.Count;

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float textureMetres = 3f)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
            foreach (Vector3 p in new[] { a, b, c, d })
                uv.Add((Mathf.Abs(normal.y) > .6f ? new Vector2(p.x, p.z) :
                    Mathf.Abs(normal.x) > Mathf.Abs(normal.z) ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y)) / textureMetres);
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
            triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
        }

        public void Box(Vector3 center, Vector3 size, Quaternion rotation)
        {
            Vector3 s = size * .5f;
            Vector3[] p = {
                new Vector3(-s.x,-s.y,-s.z),new Vector3(s.x,-s.y,-s.z),new Vector3(s.x,s.y,-s.z),new Vector3(-s.x,s.y,-s.z),
                new Vector3(-s.x,-s.y,s.z),new Vector3(s.x,-s.y,s.z),new Vector3(s.x,s.y,s.z),new Vector3(-s.x,s.y,s.z)
            };
            for (int i = 0; i < p.Length; i++) p[i] = center + rotation * p[i];
            Quad(p[0],p[3],p[2],p[1]); Quad(p[4],p[5],p[6],p[7]);
            Quad(p[0],p[4],p[7],p[3]); Quad(p[1],p[2],p[6],p[5]);
            Quad(p[3],p[7],p[6],p[2]); Quad(p[0],p[1],p[5],p[4]);
        }
        public void Box(Vector3 center, Vector3 size) { Box(center, size, Quaternion.identity); }

        public void Beam(Vector3 a, Vector3 b, float width, float depth)
        {
            Box((a + b) * .5f, new Vector3(width, Vector3.Distance(a,b), depth), Quaternion.FromToRotation(Vector3.up, (b-a).normalized));
        }

        public void BrokenWall(Vector3 a, Vector3 b, float bottom, float topA, float topB, float thickness, float chip)
        {
            if (topA <= bottom + .02f && topB <= bottom + .02f) return;
            Vector3 along = (b - a).normalized;
            Vector3 across = new Vector3(-along.z,0,along.x) * thickness * .5f;
            int segments = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(a,b) / .65f));
            for (int s = 0; s < segments; s++)
            {
                float t0 = (float)s / segments, t1 = (float)(s + 1) / segments;
                Vector3 p0 = Vector3.Lerp(a,b,t0), p1 = Vector3.Lerp(a,b,t1);
                float h0 = Mathf.Max(bottom+.02f,Mathf.Lerp(topA,topB,t0) - chip * Mathf.PerlinNoise(p0.x*2.7f+91f,p0.z*2.7f+topA));
                float h1 = Mathf.Max(bottom+.02f,Mathf.Lerp(topA,topB,t1) - chip * Mathf.PerlinNoise(p1.x*2.7f+91f,p1.z*2.7f+topA));
                Vector3 l0 = p0 + Vector3.up*bottom - across, l1 = p1 + Vector3.up*bottom - across;
                Vector3 h00 = p0 + Vector3.up*h0 - across, h10 = p1 + Vector3.up*h1 - across;
                Vector3 r0 = l0+across*2, r1=l1+across*2, h01=h00+across*2, h11=h10+across*2;
                Quad(l0,h00,h10,l1); Quad(r0,r1,h11,h01); Quad(h00,h01,h11,h10);
                Quad(l0,l1,r1,r0);
                if(s==0) Quad(l0,r0,h01,h00);
                if(s==segments-1) Quad(l1,h10,h11,r1);
            }
        }

        public Mesh Finish(string name)
        {
            var mesh = new Mesh { name = name };
            if(vertices.Count>65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
