using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Splines;

namespace AlphaProject
{
    /// <summary>
    /// Turns the splines in this object's SplineContainer into a road surface.
    /// Open spline ends at the same position are joined by a flat junction.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(SplineContainer), typeof(MeshFilter), typeof(MeshRenderer))]
    [RequireComponent(typeof(MeshCollider))]
    public sealed partial class SplineRoadNetwork : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float roadWidth = 7f;
        [SerializeField, Tooltip("Optional width for each spline in container order. Missing entries use Road Width.")]
        private float[] splineWidths = new float[0];
        [SerializeField, Min(0.01f), Tooltip("Depth below the spline surface, in Unity units.")]
        private float roadThickness = 0.25f;
        [SerializeField, Range(0.25f, 8f)] private float segmentsPerMeter = 1.5f;
        [SerializeField, Min(0.1f)] private float textureRepeatMeters = 5f;
        [SerializeField, Tooltip("Optional texture repeat distance for each spline in container order.")]
        private float[] splineTextureRepeatMeters = new float[0];
        [SerializeField, Tooltip("Mirror the 0.6–1.0 road strip in the Modular Lowpoly Streets lane atlas across the road centre.")]
        private bool useImportedLaneAtlas;
        [SerializeField, Tooltip("Combine crossing and joining road strips into a single non-overlapping surface.")]
        private bool mergeIntersections;
        [SerializeField, Min(0.01f)] private float junctionSnapDistance = 0.25f;
        [Header("Visual Damage")]
        [SerializeField, Tooltip("Transparent broken-asphalt patch placed on top of the road. Leave empty to disable patches.")]
        private Material damageMaterial;
        [SerializeField, Tooltip("Optional crack decals mixed with the broken-asphalt patch.")]
        private Material[] crackMaterials = new Material[0];
        [SerializeField, Min(5f), Tooltip("Average distance between damaged spots, in Unity units.")]
        private float damageSpacing = 34f;
        [Header("Collision")]
        [SerializeField] private bool generateCollider = true;
        [SerializeField] private PhysicsMaterial collisionMaterial;

        private SplineContainer container;
        private MeshFilter meshFilter;
        private MeshCollider meshCollider;
        private Mesh generatedMesh;
        private GameObject damageObject;
        private Mesh damageMesh;
        private Terrain[] terrainTiles = Array.Empty<Terrain>();
        // The surface sits inside its own 0.25 m skirt, so the skirt still meets the terrain.
        // A small lift prevents terrain LOD triangles from cutting through the road surface.
        private const float TerrainClearance = 0.25f;
        private const float TerrainMeshSpacing = 2.5f;
        private bool rebuildRequested = true;

        private sealed class Endpoint
        {
            public int splineIndex;
            public bool atStart;
            public Vector3 position;
            public float trimDistance;
            public float trimT;
            public Vector3 cornerA;
            public Vector3 cornerB;
            public bool hasCorners;
        }

        private sealed class Junction
        {
            public readonly List<Endpoint> ends = new List<Endpoint>();
            public Vector3 center;
        }

        private struct Corner
        {
            public Vector3 point;
            public float angle;
            public Endpoint endpoint;
        }

        private void OnEnable()
        {
            CacheComponents();
            Spline.Changed += OnSplineChanged;
            SplineContainer.SplineAdded += OnSplineAdded;
            SplineContainer.SplineRemoved += OnSplineRemoved;
            SplineContainer.SplineReordered += OnSplineReordered;
            Rebuild();
        }

        private void OnDisable()
        {
            Spline.Changed -= OnSplineChanged;
            SplineContainer.SplineAdded -= OnSplineAdded;
            SplineContainer.SplineRemoved -= OnSplineRemoved;
            SplineContainer.SplineReordered -= OnSplineReordered;

            if (meshFilter != null && meshFilter.sharedMesh == generatedMesh)
                meshFilter.sharedMesh = null;
            if (meshCollider != null && meshCollider.sharedMesh == generatedMesh)
                meshCollider.sharedMesh = null;
            if (generatedMesh != null)
            {
                if (Application.isPlaying) Destroy(generatedMesh);
                else DestroyImmediate(generatedMesh);
                generatedMesh = null;
            }
            DestroyDamageObject();
        }

        private void OnValidate()
        {
            rebuildRequested = true;
        }

        private void Update()
        {
            if (!rebuildRequested && Terrain.activeTerrains.Length != terrainTiles.Length)
                rebuildRequested = true;
            if (rebuildRequested) Rebuild();
        }

        private void OnSplineChanged(Spline spline, int knotIndex, SplineModification modification)
        {
            if (container == null) return;
            foreach (Spline ownedSpline in container.Splines)
            {
                if (ReferenceEquals(ownedSpline, spline))
                {
                    rebuildRequested = true;
                    break;
                }
            }
        }

        private void OnSplineAdded(SplineContainer owner, int index)
        {
            if (owner == container) rebuildRequested = true;
        }

        private void OnSplineRemoved(SplineContainer owner, int index)
        {
            if (owner == container) rebuildRequested = true;
        }

        private void OnSplineReordered(SplineContainer owner, int previous, int current)
        {
            if (owner == container) rebuildRequested = true;
        }

        private void CacheComponents()
        {
            if (container == null) container = GetComponent<SplineContainer>();
            if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
            if (meshCollider == null) meshCollider = GetComponent<MeshCollider>();
        }

        private float GetRoadWidth(int splineIndex)
        {
            return splineWidths != null && splineIndex < splineWidths.Length && splineWidths[splineIndex] >= 0.1f
                ? splineWidths[splineIndex] : roadWidth;
        }

        private float GetTextureRepeatMeters(int splineIndex)
        {
            return splineTextureRepeatMeters != null && splineIndex < splineTextureRepeatMeters.Length &&
                splineTextureRepeatMeters[splineIndex] >= 0.1f
                ? splineTextureRepeatMeters[splineIndex] : textureRepeatMeters;
        }

        [ContextMenu("Rebuild Road Mesh")]
        public void Rebuild()
        {
            CacheComponents();
            rebuildRequested = false;
            if (container == null || meshFilter == null) return;

            if (generatedMesh == null)
            {
                generatedMesh = new Mesh { name = "Generated Spline Road", hideFlags = HideFlags.HideAndDontSave };
            }

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var endpoints = new List<Endpoint>();
            var junctions = new List<Junction>();

            terrainTiles = Terrain.activeTerrains;
            if (mergeIntersections)
                BuildMergedSurface(vertices, normals, uv, triangles);
            else
            {
                CollectEndpoints(endpoints, junctions);
                for (int i = 0; i < container.Splines.Count; i++)
                    BuildRoad(i, endpoints, vertices, normals, uv, triangles);
                foreach (Junction junction in junctions)
                    BuildJunction(junction, vertices, normals, uv, triangles);
            }

            generatedMesh.Clear();
            generatedMesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            generatedMesh.SetVertices(vertices);
            generatedMesh.SetNormals(normals);
            generatedMesh.SetUVs(0, uv);
            generatedMesh.SetTriangles(triangles, 0);
            generatedMesh.RecalculateNormals();
            if (useImportedLaneAtlas) generatedMesh.RecalculateTangents();
            generatedMesh.RecalculateBounds();
            meshFilter.sharedMesh = generatedMesh;

            RebuildDamagePatches();

            if (meshCollider != null)
            {
                meshCollider.sharedMesh = null;
                meshCollider.convex = false;
                meshCollider.sharedMaterial = collisionMaterial;
                if (generateCollider && triangles.Count > 0)
                    meshCollider.sharedMesh = generatedMesh;
                meshCollider.enabled = generateCollider && triangles.Count > 0;
            }
        }

        private void CollectEndpoints(List<Endpoint> endpoints, List<Junction> junctions)
        {
            for (int i = 0; i < container.Splines.Count; i++)
            {
                Spline spline = container.Splines[i];
                if (spline == null || spline.Count < 2 || spline.Closed || spline.GetLength() < 0.01f)
                    continue;

                endpoints.Add(new Endpoint { splineIndex = i, atStart = true,
                    position = spline.EvaluatePosition(0f) });
                endpoints.Add(new Endpoint { splineIndex = i, atStart = false,
                    position = spline.EvaluatePosition(1f) });
            }

            var grouped = new HashSet<Endpoint>();
            // Imported routes can end a little apart even when they describe the same junction.
            float effectiveSnapDistance = Mathf.Max(junctionSnapDistance, 2f);
            float snapSquared = effectiveSnapDistance * effectiveSnapDistance;
            foreach (Endpoint endpoint in endpoints)
            {
                if (grouped.Contains(endpoint)) continue;
                var junction = new Junction();
                junction.ends.Add(endpoint);
                grouped.Add(endpoint);
                foreach (Endpoint other in endpoints)
                {
                    if (grouped.Contains(other) || other.splineIndex == endpoint.splineIndex) continue;
                    if ((other.position - endpoint.position).sqrMagnitude > snapSquared) continue;
                    junction.ends.Add(other);
                    grouped.Add(other);
                }

                // Only shared ends need trimming and a junction surface.
                if (junction.ends.Count < 2) continue;
                foreach (Endpoint end in junction.ends)
                {
                    junction.center += end.position;
                    Spline spline = container.Splines[end.splineIndex];
                    // Keep almost all of each road strip. A wide trim leaves uncovered
                    // wedges where three roads meet at different angles.
                    end.trimDistance = Mathf.Min(0.05f, spline.GetLength() * 0.1f);
                    spline.GetPointAtLinearDistance(end.atStart ? 0f : 1f,
                        end.atStart ? end.trimDistance : -end.trimDistance, out end.trimT);
                }
                junction.center /= junction.ends.Count;
                junctions.Add(junction);
            }
        }

        private void BuildRoad(int splineIndex, List<Endpoint> endpoints,
            List<Vector3> vertices, List<Vector3> normals, List<Vector2> uv, List<int> triangles)
        {
            Spline spline = container.Splines[splineIndex];
            if (spline == null || spline.Count < 2 || spline.GetLength() < 0.01f) return;

            float width = GetRoadWidth(splineIndex);
            float repeatMeters = GetTextureRepeatMeters(splineIndex);

            Endpoint start = endpoints.Find(e => e.splineIndex == splineIndex && e.atStart);
            Endpoint end = endpoints.Find(e => e.splineIndex == splineIndex && !e.atStart);
            float startT = start != null ? start.trimT : 0f;
            float endT = end != null && end.trimDistance > 0f ? end.trimT : 1f;
            if (startT >= endT) return;

            float usableLength = spline.GetLength() - (start != null ? start.trimDistance : 0f)
                - (end != null ? end.trimDistance : 0f);
            float sampleDensity = terrainTiles.Length > 0 ? Mathf.Min(segmentsPerMeter, 0.6f) : segmentsPerMeter;
            int steps = Mathf.Max(1, Mathf.CeilToInt(usableLength * sampleDensity));
            int columns = Mathf.Max(1, Mathf.CeilToInt(width / TerrainMeshSpacing));
            if (useImportedLaneAtlas && columns % 2 != 0) columns++;
            float traveled = start != null ? start.trimDistance : 0f;
            Vector3 previousCenter = Vector3.zero;
            var previousPoints = new Vector3[columns + 1];
            var currentPoints = new Vector3[columns + 1];
            var previousIndices = new int[columns + 1];
            var currentIndices = new int[columns + 1];
            Vector3 down = Vector3.down * roadThickness;

            for (int i = 0; i <= steps; i++)
            {
                float t = Mathf.Lerp(startT, endT, (float)i / steps);
                spline.Evaluate(t, out var position, out var direction, out _);
                Vector3 center = position;
                Vector3 forward = direction;
                if (forward.sqrMagnitude < 0.000001f)
                {
                    float before = Mathf.Max(0f, t - 0.001f);
                    float after = Mathf.Min(1f, t + 0.001f);
                    forward = (Vector3)spline.EvaluatePosition(after) - (Vector3)spline.EvaluatePosition(before);
                }
                Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
                if (right.sqrMagnitude < 0.000001f) right = Vector3.right;
                float previousTraveled = traveled;
                if (i > 0) traveled += Vector3.Distance(previousCenter, center);
                previousCenter = center;

                for (int column = 0; column <= columns; column++)
                {
                    float across = (float)column / columns;
                    Vector3 point = center + right * ((across - 0.5f) * width);
                    point = ProjectToTerrain(point);
                    currentPoints[column] = point;
                    currentIndices[column] = vertices.Count;
                    vertices.Add(point);
                    normals.Add(Vector3.up);
                    uv.Add(new Vector2(useImportedLaneAtlas
                        ? Mathf.Lerp(.6005f, .999f, Mathf.Abs(across * 2f - 1f))
                        : across * width / repeatMeters, traveled / repeatMeters));
                }

                if (i == 0 && start != null && start.trimDistance > 0f)
                {
                    start.cornerA = currentPoints[0];
                    start.cornerB = currentPoints[columns];
                    start.hasCorners = true;
                }
                if (i == steps && end != null && end.trimDistance > 0f)
                {
                    end.cornerA = currentPoints[0];
                    end.cornerB = currentPoints[columns];
                    end.hasCorners = true;
                }
                if (i == 0)
                {
                    if (!spline.Closed && (start == null || start.trimDistance <= 0f))
                    {
                        for (int column = 0; column < columns; column++)
                            AddQuad(vertices, normals, uv, triangles,
                                currentPoints[column], currentPoints[column + 1],
                                currentPoints[column + 1] + down, currentPoints[column] + down,
                                new Vector2((float)column / columns * width / repeatMeters, 0f),
                                new Vector2((float)(column + 1) / columns * width / repeatMeters, 0f),
                                new Vector2((float)(column + 1) / columns * width / repeatMeters, roadThickness / repeatMeters),
                                new Vector2((float)column / columns * width / repeatMeters, roadThickness / repeatMeters));
                    }
                }
                else
                {
                    float u0 = previousTraveled / repeatMeters;
                    float u1 = traveled / repeatMeters;
                    float depthUv = roadThickness / repeatMeters;
                    for (int column = 0; column < columns; column++)
                    {
                        triangles.Add(previousIndices[column]);
                        triangles.Add(currentIndices[column]);
                        triangles.Add(previousIndices[column + 1]);
                        triangles.Add(previousIndices[column + 1]);
                        triangles.Add(currentIndices[column]);
                        triangles.Add(currentIndices[column + 1]);

                        float across0 = (float)column / columns * width / repeatMeters;
                        float across1 = (float)(column + 1) / columns * width / repeatMeters;
                        AddQuad(vertices, normals, uv, triangles,
                            previousPoints[column] + down, previousPoints[column + 1] + down,
                            currentPoints[column + 1] + down, currentPoints[column] + down,
                            new Vector2(across0, u0), new Vector2(across1, u0),
                            new Vector2(across1, u1), new Vector2(across0, u1));
                    }
                    AddQuad(vertices, normals, uv, triangles,
                        previousPoints[0], previousPoints[0] + down,
                        currentPoints[0] + down, currentPoints[0],
                        new Vector2(u0, 0f), new Vector2(u0, depthUv),
                        new Vector2(u1, depthUv), new Vector2(u1, 0f));
                    AddQuad(vertices, normals, uv, triangles,
                        previousPoints[columns], currentPoints[columns],
                        currentPoints[columns] + down, previousPoints[columns] + down,
                        new Vector2(u0, 0f), new Vector2(u1, 0f),
                        new Vector2(u1, depthUv), new Vector2(u0, depthUv));

                    if (i == steps && !spline.Closed && (end == null || end.trimDistance <= 0f))
                    {
                        for (int column = 0; column < columns; column++)
                            AddQuad(vertices, normals, uv, triangles,
                                currentPoints[column + 1], currentPoints[column],
                                currentPoints[column] + down, currentPoints[column + 1] + down,
                                new Vector2((float)(column + 1) / columns * width / repeatMeters, 0f),
                                new Vector2((float)column / columns * width / repeatMeters, 0f),
                                new Vector2((float)column / columns * width / repeatMeters, depthUv),
                                new Vector2((float)(column + 1) / columns * width / repeatMeters, depthUv));
                    }
                }

                Array.Copy(currentPoints, previousPoints, columns + 1);
                Array.Copy(currentIndices, previousIndices, columns + 1);
            }
        }

        private void RebuildDamagePatches()
        {
            var materials = new List<Material>();
            if (damageMaterial != null) materials.Add(damageMaterial);
            if (crackMaterials != null)
            {
                foreach (Material crackMaterial in crackMaterials)
                    if (crackMaterial != null) materials.Add(crackMaterial);
            }
            if (materials.Count == 0)
            {
                DestroyDamageObject();
                return;
            }

            if (damageObject == null)
            {
                damageObject = new GameObject("Generated Road Damage")
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                damageObject.transform.SetParent(transform, false);
                damageObject.AddComponent<MeshFilter>();
                damageObject.AddComponent<MeshRenderer>();
            }
            if (damageMesh == null)
                damageMesh = new Mesh { name = "Generated Road Damage", hideFlags = HideFlags.HideAndDontSave };

            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>[materials.Count];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = new List<int>();
            for (int splineIndex = 0; splineIndex < container.Splines.Count; splineIndex++)
            {
                Spline spline = container.Splines[splineIndex];
                if (spline == null || spline.Count < 2) continue;
                float length = spline.GetLength();
                float width = GetRoadWidth(splineIndex);
                if (length < 14f || width < 2f) continue;

                // Stable variation: rebuilding or editing a spline will not reshuffle every patch.
                var random = new System.Random(1031 + splineIndex * 7919);
                float distance = 9f + (float)random.NextDouble() * damageSpacing * 0.45f;
                while (distance < length - 9f)
                {
                    int materialIndex = random.Next(materials.Count);
                    float patchWidth = Mathf.Min(width * 0.55f, 2.2f + (float)random.NextDouble() * 5.5f);
                    float patchLength = 2.5f + (float)random.NextDouble() * 6.5f;
                    float sideRoom = Mathf.Max(0f, (width - patchWidth) * 0.4f);
                    float lateral = ((float)random.NextDouble() * 2f - 1f) * sideRoom;
                    AddDamagePatch(spline, distance, patchWidth, patchLength, lateral,
                        random.Next(2) == 0, random.Next(2) == 0,
                        vertices, uvs, triangles[materialIndex]);
                    distance += damageSpacing * (0.75f + (float)random.NextDouble() * 0.5f);
                }
            }

            damageMesh.Clear();
            damageMesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            damageMesh.SetVertices(vertices);
            damageMesh.SetUVs(0, uvs);
            damageMesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++)
                damageMesh.SetTriangles(triangles[i], i);
            damageMesh.RecalculateNormals();
            damageMesh.RecalculateBounds();
            damageObject.GetComponent<MeshFilter>().sharedMesh = damageMesh;
            MeshRenderer renderer = damageObject.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
        }

        private void AddDamagePatch(Spline spline, float distance, float width, float length,
            float lateral, bool flipHorizontal, bool flipVertical,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            spline.GetPointAtLinearDistance(0f, distance - length * 0.5f, out float startT);
            spline.GetPointAtLinearDistance(0f, distance + length * 0.5f, out float endT);
            spline.Evaluate(startT, out var startPosition, out var startDirection, out _);
            spline.Evaluate(endT, out var endPosition, out var endDirection, out _);
            Vector3 startRight = Vector3.Cross(Vector3.up, (Vector3)startDirection).normalized;
            Vector3 endRight = Vector3.Cross(Vector3.up, (Vector3)endDirection).normalized;
            if (startRight.sqrMagnitude < 0.01f || endRight.sqrMagnitude < 0.01f) return;

            Vector3 raised = Vector3.up * 0.015f;
            int first = vertices.Count;
            vertices.Add(ProjectToTerrain((Vector3)startPosition + startRight * (lateral - width * 0.5f)) + raised);
            vertices.Add(ProjectToTerrain((Vector3)startPosition + startRight * (lateral + width * 0.5f)) + raised);
            vertices.Add(ProjectToTerrain((Vector3)endPosition + endRight * (lateral - width * 0.5f)) + raised);
            vertices.Add(ProjectToTerrain((Vector3)endPosition + endRight * (lateral + width * 0.5f)) + raised);
            float u0 = flipHorizontal ? 1f : 0f;
            float u1 = flipHorizontal ? 0f : 1f;
            float v0 = flipVertical ? 1f : 0f;
            float v1 = flipVertical ? 0f : 1f;
            uvs.Add(new Vector2(u0, v0));
            uvs.Add(new Vector2(u1, v0));
            uvs.Add(new Vector2(u0, v1));
            uvs.Add(new Vector2(u1, v1));
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 1);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }

        private void DestroyDamageObject()
        {
            if (damageObject != null)
            {
                if (Application.isPlaying) Destroy(damageObject);
                else DestroyImmediate(damageObject);
                damageObject = null;
            }
            if (damageMesh != null)
            {
                if (Application.isPlaying) Destroy(damageMesh);
                else DestroyImmediate(damageMesh);
            }
            damageMesh = null;
        }

        private void BuildJunction(Junction junction, List<Vector3> vertices,
            List<Vector3> normals, List<Vector2> uv, List<int> triangles)
        {
            Vector3 center = ProjectToTerrain(junction.center);
            var corners = new List<Corner>();
            foreach (Endpoint end in junction.ends)
            {
                if (!end.hasCorners) return;
                AddCorner(end.cornerA, end);
                AddCorner(end.cornerB, end);
            }
            if (corners.Count < 3) return;
            corners.Sort((a, b) => a.angle.CompareTo(b.angle));

            for (int i = 0; i < corners.Count; i++)
            {
                AddTerrainTriangle(center, corners[(i + 1) % corners.Count].point,
                    corners[i].point, vertices, normals, uv, triangles);
            }

            Vector3 down = Vector3.down * roadThickness;
            int bottomCenterIndex = vertices.Count;
            vertices.Add(center + down);
            normals.Add(Vector3.down);
            uv.Add(new Vector2(center.x, center.z) / textureRepeatMeters);
            foreach (Corner corner in corners)
            {
                vertices.Add(corner.point + down);
                normals.Add(Vector3.down);
                uv.Add(new Vector2(corner.point.x, corner.point.z) / textureRepeatMeters);
            }
            for (int i = 0; i < corners.Count; i++)
            {
                int current = bottomCenterIndex + 1 + i;
                int next = bottomCenterIndex + 1 + (i + 1) % corners.Count;
                triangles.Add(bottomCenterIndex);
                triangles.Add(current);
                triangles.Add(next);

                // The edge across a road mouth is internal; only exposed junction edges need walls.
                Corner a = corners[i];
                Corner b = corners[(i + 1) % corners.Count];
                if (a.endpoint == b.endpoint) continue;
                int wallSteps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a.point, b.point) / TerrainMeshSpacing));
                Vector3 previous = a.point;
                for (int step = 1; step <= wallSteps; step++)
                {
                    Vector3 edgePoint = step == wallSteps ? b.point :
                        ProjectToTerrain(Vector3.Lerp(a.point, b.point, (float)step / wallSteps));
                    AddQuad(vertices, normals, uv, triangles,
                        previous, edgePoint, edgePoint + down, previous + down,
                        new Vector2(previous.x, previous.z) / textureRepeatMeters,
                        new Vector2(edgePoint.x, edgePoint.z) / textureRepeatMeters,
                        new Vector2(edgePoint.x, edgePoint.z) / textureRepeatMeters + Vector2.up * (roadThickness / textureRepeatMeters),
                        new Vector2(previous.x, previous.z) / textureRepeatMeters + Vector2.up * (roadThickness / textureRepeatMeters));
                    previous = edgePoint;
                }
            }

            void AddCorner(Vector3 point, Endpoint endpoint)
            {
                foreach (Corner existing in corners)
                    if ((existing.point - point).sqrMagnitude < 0.0001f) return;
                Vector3 offset = point - center;
                corners.Add(new Corner { point = point,
                    angle = Mathf.Atan2(offset.z, offset.x), endpoint = endpoint });
            }
        }

        private Vector3 ProjectToTerrain(Vector3 point)
        {
            Vector3 world = transform.TransformPoint(point);
            Terrain nearest = null;
            float nearestDistanceSquared = float.PositiveInfinity;
            float nearestX = 0f;
            float nearestZ = 0f;
            foreach (Terrain terrain in terrainTiles)
            {
                if (terrain == null || terrain.terrainData == null) continue;
                Vector3 origin = terrain.GetPosition();
                Vector3 size = terrain.terrainData.size;
                float x = (world.x - origin.x) / size.x;
                float z = (world.z - origin.z) / size.z;
                if (x >= 0f && x <= 1f && z >= 0f && z <= 1f)
                {
                    world.y = origin.y + terrain.terrainData.GetInterpolatedHeight(x, z) + TerrainClearance;
                    return transform.InverseTransformPoint(world);
                }

                float clampedX = Mathf.Clamp01(x);
                float clampedZ = Mathf.Clamp01(z);
                float deltaX = world.x - (origin.x + clampedX * size.x);
                float deltaZ = world.z - (origin.z + clampedZ * size.z);
                float distanceSquared = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSquared >= nearestDistanceSquared) continue;
                nearestDistanceSquared = distanceSquared;
                nearest = terrain;
                nearestX = clampedX;
                nearestZ = clampedZ;
            }
            // A road width can straddle the edge of a terrain tile. Keep that strip level with
            // the tile edge instead of falling back abruptly to the old spline knot height.
            if (nearest != null && nearestDistanceSquared <= 50f * 50f)
            {
                float edgeY = nearest.GetPosition().y +
                    nearest.terrainData.GetInterpolatedHeight(nearestX, nearestZ) + TerrainClearance;
                float blend = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((Mathf.Sqrt(nearestDistanceSquared) - 25f) / 25f));
                world.y = Mathf.Lerp(edgeY, world.y, blend);
                return transform.InverseTransformPoint(world);
            }
            return point;
        }

        private void AddTerrainTriangle(Vector3 a, Vector3 b, Vector3 c,
            List<Vector3> vertices, List<Vector3> normals, List<Vector2> uv, List<int> triangles)
        {
            if (Vector3.Cross(b - a, c - a).sqrMagnitude < 0.0000001f) return;
            int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(
                Vector3.Distance(a, b), Vector3.Distance(b, c), Vector3.Distance(c, a)) /
                TerrainMeshSpacing), 1, 32);
            var indices = new int[steps + 1, steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                for (int j = 0; j <= steps - i; j++)
                {
                    Vector3 point = a + (b - a) * ((float)i / steps) + (c - a) * ((float)j / steps);
                    point = ProjectToTerrain(point);
                    indices[i, j] = vertices.Count;
                    vertices.Add(point);
                    normals.Add(Vector3.up);
                    // Junctions sample unmarked asphalt from the same imported atlas.
                    uv.Add(useImportedLaneAtlas
                        ? new Vector2(.72f + Mathf.Repeat(point.x / textureRepeatMeters, 1f) * .18f, point.z / textureRepeatMeters)
                        : new Vector2(point.x, point.z) / textureRepeatMeters);
                }
            }
            for (int i = 0; i < steps; i++)
            {
                for (int j = 0; j < steps - i; j++)
                {
                    triangles.Add(indices[i, j]);
                    triangles.Add(indices[i + 1, j]);
                    triangles.Add(indices[i, j + 1]);
                    if (i + j >= steps - 1) continue;
                    triangles.Add(indices[i + 1, j]);
                    triangles.Add(indices[i + 1, j + 1]);
                    triangles.Add(indices[i, j + 1]);
                }
            }
        }

        private static void AddQuad(List<Vector3> vertices, List<Vector3> normals,
            List<Vector2> uv, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < 0.0000001f) return;
            normal.Normalize();
            int first = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (int i = 0; i < 4; i++) normals.Add(normal);
            uv.Add(uvA); uv.Add(uvB); uv.Add(uvC); uv.Add(uvD);
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
        }
    }
}
