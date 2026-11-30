using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlphaProject.Editor
{
    public static partial class SmallRuinedDistrict
    {
        private const string RootName = "06 Small Ruined District";
        private const string AssetsRoot = "Assets/Environment/SmallRuinedDistrict";
        private const string Output = "Tools/SmallRuinedDistrict";
        private static Transform anchor, district;
        private static Terrain[] terrains;
        private static Material masonry, oliveWall, charredWall, concrete, asphalt, rust, dark, paint, weeds;
        private static int meshId;
        private static readonly System.Random random = new System.Random(197903);

        private static void Bind()
        {
            if (SceneManager.GetActiveScene().path != PostApocalypticTerrainPainter.ScenePath) throw new InvalidOperationException("Open ExplorationBlockout.");
            GameObject existing = GameObject.Find("Exploration Map");
            if(existing==null) throw new InvalidOperationException("The existing structure group is missing.");
            anchor=existing.transform;
            if(anchor.lossyScale!=Vector3.one) throw new InvalidOperationException("Existing structure group must have unit scale.");
            terrains=TerrainLandformTools.GetTerrains();
            Directory.CreateDirectory(Output);
        }

        [MenuItem("Alpha Project/Ruined District/Inspect Existing Site")]
        public static void Inspect()
        {
            Bind();
            var report=new StringBuilder("Existing site anchor: "+anchor.position+" rotation: "+anchor.eulerAngles+"\n");
            foreach(Renderer renderer in anchor.GetComponentsInChildren<Renderer>())
                report.AppendLine(renderer.name+" | position="+renderer.transform.position+" | bounds="+renderer.bounds);
            foreach(Vector2 p in new[]{new Vector2(-18,-25),new Vector2(17,12),new Vector2(-31,8),new Vector2(0,68)})
                report.AppendLine("Proposed plot "+p+" ground="+Ground(p.x,p.y));
            File.WriteAllText(Output+"/site-audit.txt",report.ToString());
        }

        [MenuItem("Alpha Project/Ruined District/Build Around Existing Structures")]
        public static void Build()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode) return;
            Bind();
            if(anchor.Find(RootName)!=null) { Frame(); Debug.Log("Small ruined district already exists; preserved existing edits."); return; }
            string[] heightHashes=terrains.Select(t=>HashHeights(t.terrainData)).ToArray();
            var existingTransforms=anchor.GetComponentsInChildren<Transform>(true).ToDictionary(t=>t,t=>t.localToWorldMatrix);
            GameObject player=GameObject.Find("Player");
            Vector3 playerPosition=player!=null?player.transform.position:Vector3.zero;
            // Preserve any edits already present in the open scene before making a separate backup.
            AssetDatabase.SaveAssets(); EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            string backup="Backups/SmallRuinedDistrict-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".unity";
            Directory.CreateDirectory("Backups"); File.Copy(SceneManager.GetActiveScene().path,backup);
            PrepareMaterials();
            Undo.IncrementCurrentGroup(); int undo=Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Create small ruined district");
            district=Group(anchor,RootName);
            Undo.RegisterCreatedObjectUndo(district.gameObject,"Create small ruined district");
            meshId=0;
            try
            {
                EditorUtility.DisplayProgressBar("Small ruined district","Weathering the existing structures",.1f);
                DressExistingStructures();
                EditorUtility.DisplayProgressBar("Small ruined district","Building four small ruined buildings",.3f);
                Building("01 Ruined Corner Shop",new Vector2(-18f,-25f),17f,14f,4.3f,masonry,1,2);
                Building("02 Collapsed Two Storey House",new Vector2(17f,12f),16f,18f,7.8f,oliveWall,2,3);
                Building("03 Abandoned Workshop",new Vector2(-31f,8f),19f,18f,4.6f,charredWall,1,0);
                Building("04 Ruined Northern Storehouse",new Vector2(0f,68f),22f,12f,6.5f,masonry,2,0);
                EditorUtility.DisplayProgressBar("Small ruined district","Laying broken streets and small debris",.65f);
                BuildStreets(); BuildDebrisAndProps();
                AssetDatabase.SaveAssets(); Physics.SyncTransforms();
                var report=new StringBuilder();
                report.AppendLine("Small ruined district — existing Exploration Map site");
                report.AppendLine("Scene backup: "+backup);
                report.AppendLine("Existing structure anchor: "+anchor.position);
                report.AppendLine("Added buildings: 4 (1–2 storeys, maximum wall height 7.8 m)");
                Bounds bounds=new Bounds(anchor.position,Vector3.zero);
                foreach(Renderer renderer in anchor.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(renderer.bounds);
                report.AppendLine("District including existing structures: "+bounds.size);
                for(int i=0;i<terrains.Length;i++) if(heightHashes[i]!=HashHeights(terrains[i].terrainData)) throw new InvalidOperationException("Terrain heights unexpectedly changed.");
                foreach(var pair in existingTransforms) if(pair.Key.localToWorldMatrix!=pair.Value) throw new InvalidOperationException("Existing structure moved: "+pair.Key.name);
                if(player!=null && player.transform.position!=playerPosition) throw new InvalidOperationException("Player position changed.");
                ValidateStreets(report);
                report.AppendLine("New mesh renderers: "+district.GetComponentsInChildren<MeshRenderer>().Length);
                report.AppendLine("New colliders: "+district.GetComponentsInChildren<Collider>().Length);
                report.AppendLine("PASS: original heights, structure placement and player position preserved; road corridor clear.");
                File.WriteAllText(Output+"/validation.txt",report.ToString());
                Undo.CollapseUndoOperations(undo);
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene()); EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
                Frame(); Debug.Log("Small ruined district built around the existing structures. "+Output+"/validation.txt");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static void PrepareMaterials()
        {
            Directory.CreateDirectory(AssetsRoot+"/Materials"); Directory.CreateDirectory(AssetsRoot+"/Meshes"); AssetDatabase.Refresh();
            string wallPath=AssetsRoot+"/Textures/WeatheredMasonry.png";
            var importer=(TextureImporter)AssetImporter.GetAtPath(wallPath);
            importer.wrapMode=TextureWrapMode.Repeat; importer.filterMode=FilterMode.Trilinear; importer.anisoLevel=8;
            importer.sRGBTexture=true; importer.alphaSource=TextureImporterAlphaSource.None; importer.mipmapEnabled=true;
            importer.npotScale=TextureImporterNPOTScale.ToNearest; importer.maxTextureSize=2048; importer.textureCompression=TextureImporterCompression.CompressedHQ; importer.SaveAndReimport();
            Texture2D wall=AssetDatabase.LoadAssetAtPath<Texture2D>(wallPath);
            Texture2D road=AssetDatabase.LoadAssetAtPath<Texture2D>(PostApocalypticTerrainPainter.Root+"/Textures/BrokenConcrete.png");
            Texture2D gravel=AssetDatabase.LoadAssetAtPath<Texture2D>(PostApocalypticTerrainPainter.Root+"/Textures/CrackedEarth.png");
            masonry=Material("Weathered Masonry",new Color(.95f,.93f,.86f),wall);
            oliveWall=Material("Grey Olive Plaster",new Color(.83f,.88f,.80f),wall);
            charredWall=Material("Soot Stained Walls",new Color(.68f,.68f,.64f),wall);
            concrete=Material("Broken Grey Concrete",new Color(.97f,1f,.97f),road);
            asphalt=Material("Old Asphalt",new Color(.48f,.50f,.48f),road);
            rust=Material("Oxidized Steel",new Color(.44f,.26f,.14f),gravel);
            dark=Material("Charred Metal",new Color(.15f,.17f,.16f),road);
            paint=Material("Faded Road Paint",new Color(.67f,.62f,.39f),null);
            weeds=Material("Dusty Dry Weeds",new Color(.20f,.24f,.13f),null);
            weeds.SetFloat("_Cull",0); EditorUtility.SetDirty(weeds);
        }

        private static Material Material(string name,Color color,Texture texture)
        {
            string path=AssetsRoot+"/Materials/"+name+".mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null) { material=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name}; AssetDatabase.CreateAsset(material,path); }
            material.SetColor("_BaseColor",color); material.SetTexture("_BaseMap",texture); material.SetFloat("_Smoothness",.07f); material.SetFloat("_Metallic",0f);
            EditorUtility.SetDirty(material); return material;
        }

        private static Transform Group(Transform parent,string name)
        { var go=new GameObject(name); go.transform.SetParent(parent,false); return go.transform; }

        private static GameObject Bake(Transform parent,string name,RuinsMeshBuilder builder,Material material,bool collision)
        {
            if(builder.VertexCount==0) return null;
            Mesh mesh=builder.Finish(name);
            string file=(meshId++).ToString("D3")+"-"+string.Concat(name.Select(c=>char.IsLetterOrDigit(c)?c:'_'))+".asset";
            AssetDatabase.CreateAsset(mesh,AssetsRoot+"/Meshes/"+file);
            Transform go=Group(parent,name); go.gameObject.isStatic=true;
            go.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.gameObject.AddComponent<MeshRenderer>().sharedMaterial=material;
            if(collision) go.gameObject.AddComponent<MeshCollider>().sharedMesh=mesh;
            return go.gameObject;
        }

        private static float Ground(float localX,float localZ)
        {
            Vector3 world=anchor.TransformPoint(new Vector3(localX,0,localZ));
            Terrain terrain=terrains.FirstOrDefault(t=>world.x>=t.transform.position.x && world.x<=t.transform.position.x+t.terrainData.size.x && world.z>=t.transform.position.z && world.z<=t.transform.position.z+t.terrainData.size.z);
            if(terrain==null) throw new InvalidOperationException("District plot is outside the terrain.");
            return terrain.SampleHeight(world)+terrain.transform.position.y-anchor.position.y;
        }
        private static float R(float min,float max) { return Mathf.Lerp(min,max,(float)random.NextDouble()); }

        private static string HashHeights(TerrainData data)
        {
            float[,] h=data.GetHeights(0,0,data.heightmapResolution,data.heightmapResolution);
            byte[] b=new byte[h.Length*4]; Buffer.BlockCopy(h,0,b,0,b.Length);
            using(SHA256 hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(b));
        }

        private static void DressExistingStructures()
        {
            foreach(MeshRenderer renderer in anchor.GetComponentsInChildren<MeshRenderer>())
            {
                if(renderer.transform.IsChildOf(district)) continue;
                string name=renderer.name;
                Material selected=name.Contains("Road")||name.Contains("Spur")||name.Contains("Garage Pad")?asphalt:
                    name.Contains("Wall")||name.Contains("Frame")?masonry:
                    name.Contains("Crate")||name.Contains("Stack")||name.Contains("Roof")||name.Contains("Fence")?rust:concrete;
                Undo.RecordObject(renderer,"Weather existing structure"); renderer.sharedMaterial=selected;
                MeshFilter filter=renderer.GetComponent<MeshFilter>(); if(filter==null || filter.sharedMesh==null) continue;
                Mesh mesh=UnityEngine.Object.Instantiate(filter.sharedMesh);
                Vector3[] points=mesh.vertices, normals=mesh.normals; Vector2[] uv=new Vector2[points.Length];
                Vector3 scale=filter.transform.lossyScale;
                for(int i=0;i<points.Length;i++)
                {
                    Vector3 p=Vector3.Scale(points[i],scale); Vector3 n=normals[i];
                    uv[i]=(Mathf.Abs(n.y)>.6f?new Vector2(p.x,p.z):Mathf.Abs(n.x)>.6f?new Vector2(p.z,p.y):new Vector2(p.x,p.y))/3f;
                }
                mesh.uv=uv; mesh.name=name+" World Scale UV";
                AssetDatabase.CreateAsset(mesh,AssetsRoot+"/Meshes/"+(meshId++).ToString("D3")+"-ExistingSurface.asset");
                Undo.RecordObject(filter,"Weather existing structure UV"); filter.sharedMesh=mesh;
            }
        }

        private static void BuildStreets()
        {
            Transform roads=Group(district,"05 Broken Streets and Sidewalks");
            var surface=new RuinsMeshBuilder(); var curb=new RuinsMeshBuilder(); var markings=new RuinsMeshBuilder();
            Road(surface,curb,new Vector2(0,-43),new Vector2(0,61),7.5f);
            Road(surface,curb,new Vector2(-43,-8),new Vector2(35,-8),6.5f);
            Road(surface,curb,new Vector2(-30,58),new Vector2(31,58),6f);
            for(float z=-39;z<54;z+=7f)
            {
                if(Mathf.Abs(z+8)<6 || z>28 && z<34) continue;
                for(int piece=0;piece<3;piece++)
                {
                    float zz=z+piece*.65f;
                    markings.Box(new Vector3(.15f+R(-.05f,.05f),Ground(0,zz)+.145f,zz),new Vector3(.12f,.006f,R(.28f,.55f)));
                }
            }
            // Broken pedestrian crossing at the original salvage-yard junction.
            for(int i=0;i<6;i++) markings.Box(new Vector3(-2.8f+i*1.05f,Ground(0,-14)+.145f,-14f),new Vector3(.48f,.006f,1.6f));
            Bake(roads,"Frayed Asphalt and Side Streets",surface,asphalt,true);
            Bake(roads,"Broken Kerbs",curb,concrete,true);
            Bake(roads,"Worn Lane Markings",markings,paint,false);
        }

        private static void Road(RuinsMeshBuilder road,RuinsMeshBuilder curb,Vector2 start,Vector2 end,float width)
        {
            Vector2 dir=(end-start).normalized, side=new Vector2(-dir.y,dir.x);
            int steps=Mathf.CeilToInt(Vector2.Distance(start,end)/2f);
            for(int s=0;s<steps;s++)
            {
                Vector2 a=Vector2.Lerp(start,end,(float)s/steps), b=Vector2.Lerp(start,end,(float)(s+1)/steps);
                float wa=width*.5f-(Mathf.PerlinNoise(a.x*.6f+23,a.y*.6f+13)*.5f), wb=width*.5f-(Mathf.PerlinNoise(b.x*.6f+23,b.y*.6f+13)*.5f);
                Vector2 p0=a-side*wa,p1=b-side*wb,p2=b+side*wb,p3=a+side*wa;
                road.Quad(OnRoad(p0),OnRoad(p3),OnRoad(p2),OnRoad(p1));
                // Keep the junction mouths clear rather than enclosing streets with continuous kerbs.
                Vector2 mid=(a+b)*.5f;
                if(s%7==3 || Mathf.Abs(mid.y+8)<5 || Mathf.Abs(mid.y-58)<5 || Mathf.Abs(mid.x)<5 && Mathf.Abs(dir.x)>.5f) continue;
                foreach(float sign in new[]{-1f,1f})
                {
                    Vector2 p=mid+side*sign*(width*.5f+.2f);
                    curb.Box(new Vector3(p.x,Ground(p.x,p.y)+.13f,p.y),new Vector3(.30f,.24f,Vector2.Distance(a,b)*.87f),Quaternion.Euler(0,Mathf.Atan2(dir.x,dir.y)*Mathf.Rad2Deg,0));
                }
            }
        }
        private static Vector3 OnRoad(Vector2 p) { return new Vector3(p.x,Ground(p.x,p.y)+.13f,p.y); }

        private static void ValidateStreets(StringBuilder report)
        {
            int checkedSamples=0;
            for(float z=-40;z<=59;z+=2f)
            foreach(float x in new[]{-1.2f,0f,1.2f})
            {
                Vector3 feet=anchor.TransformPoint(new Vector3(x,Ground(x,z)+.18f,z));
                Collider[] blockers=Physics.OverlapCapsule(feet+Vector3.up*.45f,feet+Vector3.up*1.45f,.32f);
                if(blockers.Any(c=>c.transform.IsChildOf(district))) throw new InvalidOperationException("New geometry blocks the main road at "+x+", "+z);
                checkedSamples++;
            }
            report.AppendLine("Clear walking corridor: "+checkedSamples+" capsule samples along main street");
        }

        [MenuItem("Alpha Project/Ruined District/Frame District")]
        public static void Frame()
        {
            Bind(); Selection.activeGameObject=null;
            if(SceneView.lastActiveSceneView!=null) SceneView.lastActiveSceneView.LookAtDirect(anchor.TransformPoint(new Vector3(0f,2f,5f)),Quaternion.Euler(38f,-28f,0f),82f);
        }

        [MenuItem("Alpha Project/Ruined District/Export Previews")]
        public static void CapturePreviews()
        {
            Bind();
            Capture("overview",new Vector3(89,88,-101),new Vector3(0,1,8),1800,1200,54f);
            Capture("street",new Vector3(-2,2.0f,-38),new Vector3(0,3.0f,38),1800,1100,68f);
            Capture("courtyard",new Vector3(-31,16,66),new Vector3(7,2,29),1600,1000,65f);
        }

        // Offline visual verification of the saved scene; does not save or rebuild scene content.
        public static void CaptureForBatch()
        {
            EditorSceneManager.OpenScene(PostApocalypticTerrainPainter.ScenePath);
            CapturePreviews();
            Debug.Log("Ruined district previews exported successfully.");
        }
        private static void Capture(string name,Vector3 position,Vector3 target,int width,int height,float fov)
        {
            var go=new GameObject("Temporary Ruins Preview"){hideFlags=HideFlags.HideAndDontSave}; Camera camera=go.AddComponent<Camera>();
            RenderTexture rt=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32), previous=RenderTexture.active; Texture2D image=null;
            try
            {
                camera.transform.position=anchor.TransformPoint(position); camera.transform.LookAt(anchor.TransformPoint(target));
                camera.fieldOfView=fov; camera.nearClipPlane=.1f; camera.farClipPlane=6000f; camera.clearFlags=CameraClearFlags.Skybox; camera.targetTexture=rt;
                camera.Render(); RenderTexture.active=rt; image=new Texture2D(width,height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,width,height),0,0); image.Apply(); File.WriteAllBytes(Output+"/"+name+".png",image.EncodeToPNG());
            }
            finally { RenderTexture.active=previous; camera.targetTexture=null; RenderTexture.ReleaseTemporary(rt); if(image!=null) UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
