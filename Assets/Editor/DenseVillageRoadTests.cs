using System;
using System.Linq;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static partial class RoadsideBuildings
    {
        private sealed class RoadSurfaceProbe
        {
            private readonly Vector3[] vertices;
            private readonly int[] triangles;
            private readonly Dictionary<Vector2Int,List<int>> cells=new Dictionary<Vector2Int,List<int>>();
            public RoadSurfaceProbe(Mesh mesh)
            {
                vertices=mesh.vertices; triangles=mesh.triangles;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    Vector3 a=vertices[triangles[i]],b=vertices[triangles[i+1]],c=vertices[triangles[i+2]];
                    if(Vector3.Cross(b-a,c-a).y<=.000001f) continue;
                    for(int x=Mathf.FloorToInt(Mathf.Min(a.x,b.x,c.x)/32);x<=Mathf.FloorToInt(Mathf.Max(a.x,b.x,c.x)/32);x++)
                    for(int z=Mathf.FloorToInt(Mathf.Min(a.z,b.z,c.z)/32);z<=Mathf.FloorToInt(Mathf.Max(a.z,b.z,c.z)/32);z++)
                    {
                        var key=new Vector2Int(x,z);
                        if(!cells.TryGetValue(key,out var list)) cells[key]=list=new List<int>();
                        list.Add(i);
                    }
                }
            }
            public int Count(Vector2 p)
            {
                if(!cells.TryGetValue(new Vector2Int(Mathf.FloorToInt(p.x/32),Mathf.FloorToInt(p.y/32)),out var list)) return 0;
                int count=0;
                foreach(int i in list)
                {
                    Vector3 va=vertices[triangles[i]],vb=vertices[triangles[i+1]],vc=vertices[triangles[i+2]];
                    Vector2 a=new Vector2(va.x,va.z),b=new Vector2(vb.x,vb.z),c=new Vector2(vc.x,vc.z);
                    if(Cross(b-a,p-a)<0 && Cross(c-b,p-b)<0 && Cross(a-c,p-c)<0) count++;
                }
                return count;
            }
            public string Describe(Vector2 p)
            {
                var text=new System.Text.StringBuilder();
                if(!cells.TryGetValue(new Vector2Int(Mathf.FloorToInt(p.x/32),Mathf.FloorToInt(p.y/32)),out var list)) return "none";
                foreach(int i in list)
                {
                    Vector3 va=vertices[triangles[i]],vb=vertices[triangles[i+1]],vc=vertices[triangles[i+2]];
                    Vector2 a=new Vector2(va.x,va.z),b=new Vector2(vb.x,vb.z),c=new Vector2(vc.x,vc.z);
                    if(Cross(b-a,p-a)<0 && Cross(c-b,p-b)<0 && Cross(a-c,p-c)<0)
                        text.AppendLine("Triangle "+i+": "+a.ToString("F5")+", "+b.ToString("F5")+", "+c.ToString("F5"));
                }
                return text.ToString();
            }
            private static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        }

        private static int VerifyMergedRoadGeometry()
        {
            var test=new GameObject("Temporary road geometry check") { hideFlags=HideFlags.HideAndDontSave };
            try
            {
                var routes=new[] {
                    new[]{new float3(-30,0,0),new float3(30,0,0)},
                    new[]{new float3(0,0,0),new float3(0,0,30)},
                    new[]{new float3(-28,0,-12),new float3(28,0,12)} };
                float[] widths={8,6,7};
                var container=test.AddComponent<SplineContainer>();
                container.Splines=routes.Select(r=>SplineFactory.CreateLinear(r)).ToArray();
                var network=test.AddComponent<SplineRoadNetwork>();
                var settings=new SerializedObject(network);
                settings.FindProperty("mergeIntersections").boolValue=true;
                var widthProperty=settings.FindProperty("splineWidths"); widthProperty.arraySize=3;
                for(int i=0;i<3;i++) widthProperty.GetArrayElementAtIndex(i).floatValue=widths[i];
                settings.ApplyModifiedPropertiesWithoutUndo(); network.Rebuild();
                Mesh mesh=test.GetComponent<MeshFilter>().sharedMesh;
                Vector3[] vertices=mesh.vertices; int[] indices=mesh.triangles;
                int samples=0;
                for(float x=-18.37f;x<18;x+=.877f)
                for(float z=-18.19f;z<18;z+=.913f)
                {
                    var p=new Vector2(x,z);
                    bool expected=false;
                    for(int r=0;r<routes.Length;r++)
                    {
                        Vector2 a=new Vector2(routes[r][0].x,routes[r][0].z), b=new Vector2(routes[r][1].x,routes[r][1].z);
                        float t=Vector2.Dot(p-a,b-a)/(b-a).sqrMagnitude;
                        if(t>=0 && t<=1 && Vector2.Distance(p,Vector2.LerpUnclamped(a,b,t))<widths[r]*.5f) expected=true;
                    }
                    int hits=0;
                    for(int i=0;i<indices.Length;i+=3)
                    {
                        Vector3 va=vertices[indices[i]],vb=vertices[indices[i+1]],vc=vertices[indices[i+2]];
                        if(Vector3.Cross(vb-va,vc-va).y<.000001f) continue;
                        if(InTriangle(p,new Vector2(va.x,va.z),new Vector2(vb.x,vb.z),new Vector2(vc.x,vc.z))) hits++;
                    }
                    if(hits!=(expected?1:0)) throw new InvalidOperationException("Merged road geometry regression at "+p+": expected "+(expected?1:0)+" surface, got "+hits);
                    samples++;
                }
                return samples;
            }
            finally { UnityEngine.Object.DestroyImmediate(test); }

            bool InTriangle(Vector2 p,Vector2 a,Vector2 b,Vector2 c)
            {
                float ab=Cross(b-a,p-a),bc=Cross(c-b,p-b),ca=Cross(a-c,p-c);
                return ab<.000001f && bc<.000001f && ca<.000001f;
            }
            float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        }
    }
}
