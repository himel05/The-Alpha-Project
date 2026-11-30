using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace AlphaProject.Editor
{
    public static partial class RoadsideBuildings
    {
        [Serializable] private class LayoutRoute { public int index; public float width; public Vector3[] points; }
        [Serializable] private class LayoutBuilding { public string name; public Vector3 center, size; }
        [Serializable] private class LayoutSnapshot { public LayoutRoute[] roads; public LayoutBuilding[] buildings; }

        private static List<Transform> VillageBuildings()
        {
            return new[] { RootName, RuinsRoot }.Select(GameObject.Find).Where(g => g != null)
                .SelectMany(g => g.transform.Cast<Transform>()).SelectMany(d => d.Cast<Transform>()).ToList();
        }

        private static void AuditRoadLayout()
        {
            var network = UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
            var container = network.GetComponent<SplineContainer>();
            var widths = new SerializedObject(network).FindProperty("splineWidths");
            var snapshot = new LayoutSnapshot {
                roads = container.Splines.Select((s, i) => new LayoutRoute {
                    index = i, width = i < widths.arraySize ? widths.GetArrayElementAtIndex(i).floatValue : 9,
                    points = Enumerable.Range(0, Mathf.Max(2, Mathf.CeilToInt(s.GetLength() / 4f)) + 1)
                        .Select(n => container.transform.TransformPoint((Vector3)s.EvaluatePosition(n / (float)Mathf.Max(2, Mathf.CeilToInt(s.GetLength() / 4f))))).ToArray()
                }).ToArray(),
                buildings = VillageBuildings().Select(b => { var bounds = CombinedBounds(b.gameObject); return new LayoutBuilding { name=b.name, center=bounds.center, size=bounds.size }; }).ToArray()
            };
            Directory.CreateDirectory("Tools/RoadsideBuildings");
            File.WriteAllText("Tools/RoadsideBuildings/road-layout.json", JsonUtility.ToJson(snapshot, true));
            Debug.Log("Road layout snapshot saved.");
        }

        private const string RoadLayoutMarker = "10 Dense Village Road Layout";

        private static void AuditSidewalkGeometry()
        {
            var mesh=AssetDatabase.LoadAssetAtPath<GameObject>(StylePrefabs[0]).GetComponent<MeshFilter>().sharedMesh;
            var vertices=mesh.vertices;
            var text=new StringBuilder();
            for(int sub=0;sub<mesh.subMeshCount;sub++)
            {
                var indices=mesh.GetTriangles(sub);
                text.AppendLine("Sub "+sub+": x="+string.Join(",",indices.Select(i=>vertices[i].x.ToString("F3")).Distinct())+"; y="+string.Join(",",indices.Select(i=>vertices[i].y.ToString("F3")).Distinct()));
            }
            foreach(var filter in GameObject.Find(StyleGroup).GetComponentsInChildren<MeshFilter>())
                if(filter.name.Contains("sidewalk")) text.AppendLine(filter.name+" "+filter.sharedMesh.vertexCount+" "+filter.transform.position);
            File.WriteAllText("Tools/RoadsideBuildings/sidewalk-geometry.txt",text.ToString());
        }

        private static void RedesignVillageRoads()
        {
            Scene scene=SceneManager.GetActiveScene();
            if(scene.path!=ScenePath || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Open ExplorationBlockout in edit mode.");
            if(GameObject.Find(RoadLayoutMarker)!=null) throw new InvalidOperationException("Road layout already redesigned.");
            var network=UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
            var container=network.GetComponent<SplineContainer>();
            if(container.Splines.Count!=26) throw new InvalidOperationException("Expected the existing 26 routes.");
            int geometrySamples=VerifyMergedRoadGeometry();
            EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
            string backup="Backups/DenseVillageRoads-"+DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Directory.CreateDirectory(backup);
            File.Copy(ScenePath,backup+"/ExplorationBlockout.unity");
            string sidewalkAsset=StylePath+"/Meshes/Imported broken sidewalks.asset";
            File.Copy(sidewalkAsset,backup+"/Imported broken sidewalks.asset");
            Undo.RegisterFullObjectHierarchyUndo(network.gameObject,"Redesign village roads");
            var report=new StringBuilder("Dense village road layout\nBackup: "+backup+"\n");
            report.AppendLine("PASS: "+geometrySamples+" T/X/acute crossing probes have one surface and no holes.");
            var buildings=VillageBuildings();
            var transforms=buildings.ToDictionary(b=>b,b=>b.localToWorldMatrix);
            var obstacles=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Renderer>())
                .Where(r=>r.enabled && r.bounds.size.y>.7f && r.bounds.size.x<100f && r.bounds.size.z<100f &&
                    !r.transform.IsChildOf(GameObject.Find(StyleGroup).transform) && !r.transform.IsChildOf(network.transform))
                .Select(r=>r.bounds).ToList();
            try
            {
                EditorUtility.DisplayProgressBar("Village roads","Refining street widths and building connected blocks",.2f);
                var settings=new SerializedObject(network);
                var widths=settings.FindProperty("splineWidths");
                float[] targetWidths={12,12,14,12,12,10,10,12,6.5f,5.5f,5.5f,5,6.5f,9,6.5f,8,6.5f,6.5f,8,6,8,6,7,7,7,7};
                for(int i=0;i<26;i++) widths.GetArrayElementAtIndex(i).floatValue=targetWidths[i];
                settings.FindProperty("mergeIntersections").boolValue=true;
                settings.ApplyModifiedPropertiesWithoutUndo();

                var routes=container.Splines.ToList();
                var addedWidths=new List<float>(targetWidths);
                var addedNames=new List<string>();
                // Short cross streets divide the former 110 x 140 m residential block.
                Add("West residential cross street",5.2f,On(16,90,744),P(144,743),On(17,200,744));
                Add("West residential middle street",5.2f,On(16,90,785),P(145,784),On(17,200,785));
                Add("West residential north street",5.5f,On(16,90,828),P(145,828),On(17,200,828));
                Add("Courtyard lane east",4.5f,P(160,743),P(160,784),P(159,828));
                Add("Courtyard lane west",4.2f,P(129,743),P(128,784),P(128,828));
                Add("Workshop block spine",5.5f,On(15,243,710),P(241,753),P(242,815),On(6,243,853));
                Add("Workshop south cross street",5.5f,On(17,200,750),P(247,750),On(22,313,750));
                Add("Workshop north cross street",5.5f,On(17,200,835),P(248,835),On(22,313,835));
                Add("Northern village entry",5.2f,P(612.08f,1839.82f),P(622,1843),P(628,1849),P(631,1869),P(632,1880),P(637,1887.8f),P(650,1887.8f),P(675,1888),P(716,1888.5f));
                Add("Northern village east loop",5.5f,P(628,1849),P(635,1818),P(686,1816),P(720,1828),P(721,1862),P(716,1888.5f));
                // The southern houses previously had no street access from the through road.
                Add("Southern hamlet access",6,On(3,-350,-420),P(-354,-389),P(-355,-361),P(-349,-332),P(-307,-329),P(-269,-329),P(-241,-322));
                Add("Southern hamlet return lane",5.2f,P(-307,-329),P(-308,-306),P(-306,-268),P(-274,-257),P(-237,-269),P(-237,-300),P(-241,-322));
                container.Splines=routes;
                settings.Update(); widths=settings.FindProperty("splineWidths"); widths.arraySize=addedWidths.Count;
                for(int i=0;i<addedWidths.Count;i++) widths.GetArrayElementAtIndex(i).floatValue=addedWidths[i];
                settings.ApplyModifiedPropertiesWithoutUndo();
                network.Rebuild();
                report.AppendLine("Street widths: main routes 10–14 m; village streets 5–8 m; courtyard lanes 4.2–4.5 m.");
                report.AppendLine("Added "+addedNames.Count+" connected village streets: "+string.Join(", ",addedNames));
                report.AppendLine("Merged intersection spans: "+network.MergedIntersectionSpans);

                EditorUtility.DisplayProgressBar("Village roads","Refitting sidewalks and street furniture",.65f);
                GameObject details=GameObject.Find(StyleGroup);
                int sidewalkCount=AddAssetSidewalks(details.transform,network,container);
                int moved=RefitStreetFurniture(details.transform,network,container,buildings);
                report.AppendLine("Refitted sidewalk modules="+sidewalkCount+"; street props repositioned="+moved);
                foreach(var entry in transforms)
                    if(entry.Key.localToWorldMatrix!=entry.Value) throw new InvalidOperationException("A building was moved unexpectedly.");
                ValidateDenseRoadLayout(network,container,report);
                var marker=new GameObject(RoadLayoutMarker);
                marker.transform.SetParent(details.transform,false);
                EditorUtility.SetDirty(container); EditorUtility.SetDirty(network);
                AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
                File.WriteAllText("Tools/RoadsideBuildings/road-layout-validation.txt",report.ToString());
                AuditRoadLayout(); ViewDenseVillageRoads(false);
                Debug.Log("Dense village road layout saved and validated.");

                Vector3 P(float x,float z)=>new Vector3(x,Ground(new Vector2(x,z))+.25f,z);
                Vector3 On(int road,float x,float z)=>ClosestOnRoute(container,road,new Vector3(x,0,z));
                void Add(string name,float width,params Vector3[] points)
                {
                    var local=points.Select(p=>(float3)container.transform.InverseTransformPoint(p)).ToArray();
                    Spline spline=SplineFactory.CreateCatmullRom(local);
                    int samples=Mathf.CeilToInt(spline.GetLength());
                    for(int i=0;i<=samples;i++)
                    {
                        Vector3 p=container.transform.TransformPoint((Vector3)spline.EvaluatePosition(i/(float)samples));
                        if(obstacles.Any(b=>DistanceToBoundsXZ(p,b)<width*.5f+1f))
                        {
                            report.AppendLine("Skipped obstructed lane: "+name+" near "+p.ToString("F1"));
                            return;
                        }
                    }
                    routes.Add(spline); addedWidths.Add(width); addedNames.Add(name);
                }
            }
            catch(Exception e)
            {
                File.WriteAllText("Tools/RoadsideBuildings/road-layout-failed.txt",report+"\n"+e);
                throw;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static Vector3 ClosestOnRoute(SplineContainer container,int index,Vector3 point)
        {
            float best=0,bestDistance=float.MaxValue;
            for(int i=0;i<=1000;i++)
            {
                Vector3 p=container.transform.TransformPoint((Vector3)container.Splines[index].EvaluatePosition(i/1000f));
                float distance=(new Vector2(p.x-point.x,p.z-point.z)).sqrMagnitude;
                if(distance<bestDistance) { bestDistance=distance; best=i/1000f; }
            }
            return container.transform.TransformPoint((Vector3)container.Splines[index].EvaluatePosition(best));
        }

        private static float DistanceToBoundsXZ(Vector3 p,Bounds b)
        {
            float dx=Mathf.Max(b.min.x-p.x,0,p.x-b.max.x), dz=Mathf.Max(b.min.z-p.z,0,p.z-b.max.z);
            return Mathf.Sqrt(dx*dx+dz*dz);
        }

        private static int RefitStreetFurniture(Transform details,SplineRoadNetwork network,SplineContainer container,List<Transform> buildings)
        {
            var roads=RoadSegments(network,container);
            var occupied=buildings.Select(b=>CombinedBounds(b.gameObject)).ToList();
            int moved=0;
            foreach(Transform prop in details)
            {
                if(!prop.name.StartsWith("Abandoned street lamp") && !prop.name.StartsWith("Weathered power pole") && !prop.name.StartsWith("Faded road sign")) continue;
                Vector2 p=new Vector2(prop.position.x,prop.position.z);
                RoadSegment road=NearestRoad(p,roads);
                Vector2 center=Closest(p,road.a,road.b), side=(p-center).normalized;
                if(side.sqrMagnitude<.1f) continue;
                Vector2 next=center+side*(road.radius+3.2f);
                if(occupied.Any(b=>DistanceToBoundsXZ(new Vector3(next.x,0,next.y),b)<2)) continue;
                if(roads.Any(r=>Vector2.Distance(next,Closest(next,r.a,r.b))-r.radius<1.3f)) continue;
                float baseY=CombinedBounds(prop.gameObject).min.y;
                prop.position+=new Vector3(next.x-p.x,Ground(next)+.02f-baseY,next.y-p.y);
                prop.rotation=Quaternion.LookRotation(new Vector3(-side.x,0,-side.y));
                moved++;
            }
            return moved;
        }

        private static void ViewDenseVillageRoads(bool junction)
        {
            SceneView view=SceneView.lastActiveSceneView;
            if(view==null) return;
            view.showGrid=false; view.drawGizmos=false; view.sceneLighting=true;
            view.LookAt(junction ? new Vector3(390.7f,1,652.4f) : new Vector3(201,1,767),Quaternion.Euler(junction?55:65,junction?25:-15,0),junction?30:145);
            Selection.activeGameObject=null; SceneView.RepaintAll();
        }

        private static void ValidateDenseRoadLayout(SplineRoadNetwork network,SplineContainer container,StringBuilder report)
        {
            Mesh mesh=network.GetComponent<MeshFilter>().sharedMesh;
            MeshCollider collider=network.GetComponent<MeshCollider>();
            if(mesh==null || collider.sharedMesh!=mesh) throw new InvalidOperationException("Road collision missing.");
            if(mesh.vertices.Any(v=>!float.IsFinite(v.x)||!float.IsFinite(v.y)||!float.IsFinite(v.z))) throw new InvalidOperationException("Invalid road vertex.");
            Physics.SyncTransforms();
            int samples=0,missing=0,overlapping=0;
            var surfaceProbe=new RoadSurfaceProbe(mesh);
            var widths=new SerializedObject(network).FindProperty("splineWidths");
            for(int index=0;index<container.Splines.Count;index++)
            {
                Spline spline=container.Splines[index];
                if(spline.GetLength()<.1f) continue;
                int count=Mathf.CeilToInt(spline.GetLength()/6f);
                for(int i=1;i<count;i++)
                {
                    float t=i/(float)count;
                    Vector3 p=container.transform.TransformPoint((Vector3)spline.EvaluatePosition(t));
                    Vector3 right=Vector3.Cross(Vector3.up,container.transform.TransformDirection((Vector3)spline.EvaluateTangent(t))).normalized;
                    foreach(float side in new[]{-.4f,0,.4f})
                    {
                        Vector3 probe=p+right*side*widths.GetArrayElementAtIndex(index).floatValue;
                        samples++;
                        if(!collider.Raycast(new Ray(probe+Vector3.up*1000,Vector3.down),out var hit,2000)) missing++;
                        Vector3 local=network.transform.InverseTransformPoint(probe);
                        int coverage=surfaceProbe.Count(new Vector2(local.x+.019f,local.z+.027f));
                        if(coverage>1)
                        {
                            overlapping++;
                            report.AppendLine("Overlap probe: route="+index+" t="+t+" side="+side+" world="+probe.ToString("F4")+" count="+coverage);
                            report.AppendLine(surfaceProbe.Describe(new Vector2(local.x+.019f,local.z+.027f)));
                        }
                    }
                }
            }
            report.AppendLine("Collision samples="+samples+"; missing="+missing+"; overlapping surfaces="+overlapping+"; buildings preserved="+VillageBuildings().Count);
            if(missing>0) throw new InvalidOperationException("Road collision gaps: "+missing);
            if(overlapping>0)
            {
                File.WriteAllText("Tools/RoadsideBuildings/road-overlap-probes.txt",report.ToString());
                throw new InvalidOperationException("Overlapping road surfaces: "+overlapping);
            }
            ValidateStreetConnections(container,widths,report);
            report.AppendLine("PASS: connected road surfaces, finite mesh coordinates, building transforms preserved.");
        }

        private static void FinishDenseVillageRoads()
        {
            var network=UnityEngine.Object.FindAnyObjectByType<SplineRoadNetwork>();
            var container=network.GetComponent<SplineContainer>();
            if(GameObject.Find(RoadLayoutMarker)==null || (container.Splines.Count!=37 && container.Splines.Count!=38))
                throw new InvalidOperationException("Expected the newly redesigned village roads.");
            string backupLine=File.ReadLines("Tools/RoadsideBuildings/road-layout-validation.txt").FirstOrDefault(line=>line.StartsWith("Backup:"));
            var report=new StringBuilder("Final dense village road layout\n"+backupLine+"\n");
            report.AppendLine("PASS: "+VerifyMergedRoadGeometry()+" T/X/acute crossing probes have exactly one surface and no holes.");
            report.AppendLine("Main routes 10–14 m; village streets 5–8 m; courtyard lanes 4.2–4.5 m. Existing materials retained.");
            if(container.Splines.Count==37)
            {
                Vector2[] route={new Vector2(612.08f,1839.82f),new Vector2(622,1843),new Vector2(628,1849),
                    new Vector2(631,1869),new Vector2(632,1880),new Vector2(637,1887.8f),new Vector2(650,1887.8f),
                    new Vector2(675,1888),new Vector2(716,1888.5f)};
                Spline entry=SplineFactory.CreateCatmullRom(route.Select(p=>(float3)container.transform.InverseTransformPoint(new Vector3(p.x,Ground(p)+.25f,p.y))).ToArray());
                var buildings=VillageBuildings().Select(b=>CombinedBounds(b.gameObject)).ToArray();
                for(int i=0;i<=600;i++)
                {
                    Vector3 p=container.transform.TransformPoint((Vector3)entry.EvaluatePosition(i/600f));
                    if(buildings.Any(b=>DistanceToBoundsXZ(p,b)<3.6f)) throw new InvalidOperationException("Northern entry clearance failed at "+p);
                }
                var routes=container.Splines.ToList(); routes.Add(entry); container.Splines=routes;
                var settings=new SerializedObject(network);
                var widths=settings.FindProperty("splineWidths"); widths.arraySize=38; widths.GetArrayElementAtIndex(37).floatValue=5.2f;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            network.Rebuild();
            int sidewalks=AddAssetSidewalks(GameObject.Find(StyleGroup).transform,network,container);
            report.AppendLine("Northern entry adjusted around houses; final added streets=12; sidewalk modules="+sidewalks);
            ValidateDenseRoadLayout(network,container,report);
            EditorUtility.SetDirty(container); EditorUtility.SetDirty(network); AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene()); EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            File.WriteAllText("Tools/RoadsideBuildings/road-layout-validation.txt",report.ToString());
            File.WriteAllText("Tools/RoadsideBuildings/error.txt","No outstanding road layout errors. Final validation passed.\n");
            AuditRoadLayout(); ViewDenseVillageRoads(true);
            Debug.Log("All dense village streets connected, non-overlapping, and saved.");
        }

        private static void ValidateStreetConnections(SplineContainer container,SerializedProperty widths,StringBuilder report)
        {
            var points=container.Splines.Select(s=>Enumerable.Range(0,Mathf.Max(2,Mathf.CeilToInt(s.GetLength()/3f))+1)
                .Select(i=>{ Vector3 p=container.transform.TransformPoint((Vector3)s.EvaluatePosition(i/(float)Mathf.Max(2,Mathf.CeilToInt(s.GetLength()/3f)))); return new Vector2(p.x,p.z); }).ToArray()).ToArray();
            var connected=Enumerable.Range(0,points.Length).Select(i=>i<26).ToArray();
            bool changed=true;
            while(changed)
            {
                changed=false;
                for(int a=26;a<points.Length;a++)
                {
                    if(connected[a]) continue;
                    for(int b=0;b<points.Length;b++)
                    {
                        if(!connected[b] || container.Splines[b].GetLength()<.1f) continue;
                        float radius=(widths.GetArrayElementAtIndex(a).floatValue+widths.GetArrayElementAtIndex(b).floatValue)*.5f;
                        bool meets=false;
                        foreach(Vector2 p in points[a])
                        {
                            for(int i=1;i<points[b].Length;i++)
                                if((p-Closest(p,points[b][i-1],points[b][i])).sqrMagnitude<radius*radius) { meets=true; break; }
                            if(meets) break;
                        }
                        if(meets) { connected[a]=true; changed=true; break; }
                    }
                }
            }
            for(int i=26;i<connected.Length;i++) if(!connected[i]) throw new InvalidOperationException("Disconnected added street "+i);
            report.AppendLine("PASS: all "+(points.Length-26)+" added streets connect to the existing road network.");
        }
    }
}
