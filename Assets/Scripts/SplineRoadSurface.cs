using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace AlphaProject
{
    public sealed partial class SplineRoadNetwork
    {
        // Road ribbons are partitioned in XZ before terrain projection. This handles both
        // end-to-end junctions and branches that join the middle of another spline.
        private sealed class RoadSpan
        {
            public int id, route, step;
            public Vector3 a, b, ra, rb;
            public float width, distance, endDistance, repeat;
            public Vector2[] outline;
            public Rect bounds;
            public bool folded;
        }

        private struct SurfacePoint
        {
            public Vector3 position;
            public Vector2 uv;
            public SurfacePoint(Vector3 p, Vector2 t) { position = p; uv = t; }
            public static SurfacePoint Lerp(SurfacePoint a, SurfacePoint b, float t) =>
                new SurfacePoint(Vector3.LerpUnclamped(a.position, b.position, t), Vector2.LerpUnclamped(a.uv, b.uv, t));
        }

        private const float RoadHashCell = 32f;
        private List<RoadSpan> surfaceSpans;
        private Dictionary<Vector2Int, List<int>> surfaceHash;
        public int MergedIntersectionSpans { get; private set; }

        private static Vector2 XZ(Vector3 point) => new Vector2(point.x, point.z);
        private static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private void BuildMergedSurface(List<Vector3> vertices, List<Vector3> normals,
            List<Vector2> uv, List<int> triangles)
        {
            surfaceSpans = new List<RoadSpan>();
            surfaceHash = new Dictionary<Vector2Int, List<int>>();
            MergedIntersectionSpans = 0;
            for (int route = 0; route < container.Splines.Count; route++)
            {
                Spline spline = container.Splines[route];
                float length = spline.GetLength();
                if (spline.Count < 2 || length < .1f) continue;
                int steps = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
                Vector3 previous = Vector3.zero, previousRight = Vector3.zero;
                float distance = 0f;
                for (int step = 0; step <= steps; step++)
                {
                    float t = step / (float)steps;
                    Vector3 center = (Vector3)spline.EvaluatePosition(t);
                    Vector3 direction = (Vector3)spline.EvaluateTangent(t);
                    direction.y = 0f;
                    if (direction.sqrMagnitude < .0001f)
                        direction = (Vector3)spline.EvaluatePosition(Mathf.Min(1f, t + .001f)) -
                            (Vector3)spline.EvaluatePosition(Mathf.Max(0f, t - .001f));
                    Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
                    if (step > 0 && Vector2.Distance(XZ(previous), XZ(center)) > .001f)
                    {
                        float nextDistance = distance + Vector3.Distance(previous, center);
                        var span = new RoadSpan { id=surfaceSpans.Count, route=route, step=step,
                            a=previous, b=center, ra=previousRight, rb=right, width=GetRoadWidth(route),
                            distance=distance, endDistance=nextDistance, repeat=GetTextureRepeatMeters(route) };
                        span.outline = new[] { XZ(span.a-span.ra*span.width*.5f), XZ(span.a+span.ra*span.width*.5f),
                            XZ(span.b+span.rb*span.width*.5f), XZ(span.b-span.rb*span.width*.5f) };
                        // A reversed tangent at a duplicate terminal knot produces a bow-tie.
                        if (Vector3.Dot(previousRight, right) > .1f)
                        {
                            for(int edge=0;edge<4;edge++)
                                if(Cross2(span.outline[(edge+1)%4]-span.outline[edge],span.outline[(edge+2)%4]-span.outline[(edge+1)%4])<=0) span.folded=true;
                            if(span.folded) span.outline=ConvexSurfaceHull(span.outline);
                            Vector2 min=span.outline[0], max=min;
                            foreach (Vector2 p in span.outline) { min=Vector2.Min(min,p); max=Vector2.Max(max,p); }
                            span.bounds=Rect.MinMaxRect(min.x,min.y,max.x,max.y);
                            surfaceSpans.Add(span);
                            foreach (Vector2Int key in SurfaceCells(span.bounds))
                            {
                                if (!surfaceHash.TryGetValue(key, out List<int> bucket)) surfaceHash[key]=bucket=new List<int>();
                                bucket.Add(span.id);
                            }
                        }
                        distance=nextDistance;
                    }
                    previous=center; previousRight=right;
                }
            }

            foreach (RoadSpan span in surfaceSpans)
            {
                var candidates = NearbySpans(span.bounds, 1.8f);
                candidates.RemoveAll(s => s.id == span.id || !Expanded(span.bounds, 1.8f).Overlaps(s.bounds));
                bool junction = candidates.Exists(s => (s.route != span.route || Mathf.Abs(s.step-span.step)>4) && PolygonsMeet(span.outline, s.outline, 1.8f));
                if (junction) MergedIntersectionSpans++;
                var masks = candidates.FindAll(s => s.id < span.id && span.bounds.Overlaps(s.bounds));
                if(span.folded)
                {
                    // At a very tight bend the inner offset can fold back on itself.
                    // Use a single bevel instead of overlapping, reversed ribbon triangles.
                    var bevel=new List<SurfacePoint>();
                    foreach(Vector2 p in span.outline) bevel.Add(new SurfacePoint(new Vector3(p.x,span.a.y,p.y),new Vector2(.81f,p.y/span.repeat)));
                    EmitClipped(bevel,masks,true,vertices,normals,uv,triangles);
                    continue;
                }
                int columns=Mathf.Max(2,Mathf.CeilToInt(span.width/TerrainMeshSpacing));
                if (columns%2 != 0) columns++;
                for (int column=0; column<columns; column++)
                {
                    float u0=column/(float)columns, u1=(column+1)/(float)columns;
                    var polygon = new List<SurfacePoint> { Point(span.a,span.ra,u0,span.distance),
                        Point(span.a,span.ra,u1,span.distance), Point(span.b,span.rb,u1,span.endDistance),
                        Point(span.b,span.rb,u0,span.endDistance) };
                    EmitClipped(polygon,masks,false,vertices,normals,uv,triangles);
                }
                // Only exposed boundaries have thickness; no walls run across intersections.
                AddSurfaceEdge(span.a-span.ra*span.width*.5f,span.b-span.rb*span.width*.5f,candidates,vertices,normals,uv,triangles);
                AddSurfaceEdge(span.b+span.rb*span.width*.5f,span.a+span.ra*span.width*.5f,candidates,vertices,normals,uv,triangles);

                SurfacePoint Point(Vector3 center,Vector3 right,float across,float along)
                {
                    Vector3 p=center+right*((across-.5f)*span.width);
                    float u=useImportedLaneAtlas ? (junction ? .77f+Mathf.Repeat(p.x/16f,1f)*.08f : Mathf.Lerp(.6005f,.999f,Mathf.Abs(across*2f-1f))) : across*span.width/span.repeat;
                    return new SurfacePoint(p,new Vector2(u,along/span.repeat));
                }
            }
        }

        private void EmitClipped(List<SurfacePoint> polygon,List<RoadSpan> masks,bool terrainTessellation,
            List<Vector3> vertices,List<Vector3> normals,List<Vector2> uv,List<int> triangles)
        {
            var pieces=new List<List<SurfacePoint>> { polygon };
            foreach(RoadSpan mask in masks)
            {
                var next=new List<List<SurfacePoint>>();
                foreach(var piece in pieces) SubtractConvex(piece,mask.outline,next);
                pieces=next;
                if(pieces.Count==0) break;
            }
            foreach(var piece in pieces)
            {
                if(!terrainTessellation) EmitSurface(piece,vertices,normals,uv,triangles);
                else for(int i=1;i<piece.Count-1;i++)
                    AddTerrainTriangle(piece[0].position,piece[i+1].position,piece[i].position,vertices,normals,uv,triangles);
            }
        }

        private static Vector2[] ConvexSurfaceHull(Vector2[] source)
        {
            var points=new List<Vector2>(source);
            points.Sort((a,b)=>a.x==b.x ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            var hull=new List<Vector2>();
            foreach(var p in points)
            {
                while(hull.Count>=2 && Cross2(hull[hull.Count-1]-hull[hull.Count-2],p-hull[hull.Count-1])<=0) hull.RemoveAt(hull.Count-1);
                hull.Add(p);
            }
            int lower=hull.Count;
            for(int i=points.Count-2;i>=0;i--)
            {
                Vector2 p=points[i];
                while(hull.Count>lower && Cross2(hull[hull.Count-1]-hull[hull.Count-2],p-hull[hull.Count-1])<=0) hull.RemoveAt(hull.Count-1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count-1);
            return hull.ToArray();
        }

        private static Rect Expanded(Rect bounds,float margin) => Rect.MinMaxRect(bounds.xMin-margin,bounds.yMin-margin,bounds.xMax+margin,bounds.yMax+margin);

        private static IEnumerable<Vector2Int> SurfaceCells(Rect bounds)
        {
            for(int x=Mathf.FloorToInt(bounds.xMin/RoadHashCell); x<=Mathf.FloorToInt(bounds.xMax/RoadHashCell); x++)
                for(int y=Mathf.FloorToInt(bounds.yMin/RoadHashCell); y<=Mathf.FloorToInt(bounds.yMax/RoadHashCell); y++) yield return new Vector2Int(x,y);
        }

        private List<RoadSpan> NearbySpans(Rect bounds,float margin)
        {
            var ids=new HashSet<int>();
            foreach(var key in SurfaceCells(Expanded(bounds,margin)))
                if(surfaceHash.TryGetValue(key,out var bucket)) foreach(int id in bucket) ids.Add(id);
            var result=new List<RoadSpan>();
            foreach(int id in ids) result.Add(surfaceSpans[id]);
            result.Sort((a,b)=>a.id.CompareTo(b.id));
            return result;
        }

        private static bool PolygonsMeet(Vector2[] a,Vector2[] b,float margin)
        {
            return !Separated(a,b) && !Separated(b,a);
            bool Separated(Vector2[] source,Vector2[] other)
            {
                for(int i=0;i<source.Length;i++)
                {
                    Vector2 edge=source[(i+1)%source.Length]-source[i];
                    bool outside=true;
                    foreach(var p in other) if(Cross2(edge,p-source[i])>=-margin*edge.magnitude) { outside=false; break; }
                    if(outside) return true;
                }
                return false;
            }
        }

        // Subtract a convex ribbon quad. At each clipping plane, retain its exterior
        // partition and continue clipping the interior; the output pieces never overlap.
        private static void SubtractConvex(List<SurfacePoint> subject,Vector2[] mask,List<List<SurfacePoint>> output)
        {
            var inside=subject;
            for(int edge=0;edge<mask.Length && inside.Count>=3;edge++)
            {
                Vector2 a=mask[edge], direction=mask[(edge+1)%mask.Length]-a;
                var next=new List<SurfacePoint>(); var outside=new List<SurfacePoint>();
                SurfacePoint previous=inside[inside.Count-1];
                float previousD=Cross2(direction,XZ(previous.position)-a);
                foreach(SurfacePoint current in inside)
                {
                    float d=Cross2(direction,XZ(current.position)-a);
                    if((d>=0)!=(previousD>=0))
                    {
                        SurfacePoint crossing=SurfacePoint.Lerp(previous,current,previousD/(previousD-d));
                        next.Add(crossing); outside.Add(crossing);
                    }
                    if(d>=0) next.Add(current); else outside.Add(current);
                    previous=current; previousD=d;
                }
                if(outside.Count>=3) output.Add(outside);
                inside=next;
            }
        }

        private void EmitSurface(List<SurfacePoint> polygon,List<Vector3> vertices,List<Vector3> normals,List<Vector2> uv,List<int> triangles)
        {
            for(int i=1;i<polygon.Count-1;i++)
            {
                SurfacePoint a=polygon[0], b=polygon[i], c=polygon[i+1];
                if(Cross2(XZ(b.position-a.position),XZ(c.position-a.position))<.000001f) continue;
                int first=vertices.Count;
                vertices.Add(ProjectToTerrain(a.position)); vertices.Add(ProjectToTerrain(c.position)); vertices.Add(ProjectToTerrain(b.position));
                normals.Add(Vector3.up); normals.Add(Vector3.up); normals.Add(Vector3.up);
                uv.Add(a.uv); uv.Add(c.uv); uv.Add(b.uv);
                triangles.Add(first); triangles.Add(first+1); triangles.Add(first+2);
            }
        }

        private void AddSurfaceEdge(Vector3 a,Vector3 b,List<RoadSpan> candidates,List<Vector3> vertices,List<Vector3> normals,List<Vector2> uv,List<int> triangles)
        {
            var intervals=new List<Vector2> { new Vector2(0,1) };
            foreach(RoadSpan candidate in candidates)
            {
                float enter=0,exit=1;
                for(int edge=0;edge<candidate.outline.Length && enter<=exit;edge++)
                {
                    Vector2 origin=candidate.outline[edge], direction=candidate.outline[(edge+1)%candidate.outline.Length]-origin;
                    float da=Cross2(direction,XZ(a)-origin), db=Cross2(direction,XZ(b)-origin);
                    if(da<0 && db<0) { enter=2; break; }
                    if(da<0) enter=Mathf.Max(enter,da/(da-db));
                    if(db<0) exit=Mathf.Min(exit,da/(da-db));
                }
                if(enter>=exit) continue;
                var next=new List<Vector2>();
                foreach(Vector2 interval in intervals)
                {
                    if(exit<=interval.x || enter>=interval.y) next.Add(interval);
                    else { if(enter>interval.x) next.Add(new Vector2(interval.x,enter)); if(exit<interval.y) next.Add(new Vector2(exit,interval.y)); }
                }
                intervals=next;
            }
            foreach(Vector2 interval in intervals)
            {
                Vector3 p=ProjectToTerrain(Vector3.Lerp(a,b,interval.x)), q=ProjectToTerrain(Vector3.Lerp(a,b,interval.y));
                if((p-q).sqrMagnitude<.000001f) continue;
                Vector3 down=Vector3.down*roadThickness;
                AddQuad(vertices,normals,uv,triangles,p,p+down,q+down,q,new Vector2(.82f,0),new Vector2(.83f,0),new Vector2(.83f,1),new Vector2(.82f,1));
            }
        }
    }
}
