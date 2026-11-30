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
    public sealed class SplineRoadNetwork : MonoBehaviour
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

            CollectEndpoints(endpoints, junctions);
            for (int i = 0; i < container.Splines.Count; i++)
                BuildRoad(i, endpoints, vertices, normals, uv, triangles);
            foreach (Junction junction in junctions)
                BuildJunction(junction, vertices, normals, uv, triangles);

            generatedMesh.Clear();
            generatedMesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            generatedMesh.SetVertices(vertices);
            generatedMesh.SetNormals(normals);
            generatedMesh.SetUVs(0, uv);
            generatedMesh.SetTriangles(triangles, 0);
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
            float snapSquared = junctionSnapDistance * junctionSnapDistance;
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
                    end.trimDistance = Mathf.Min(GetRoadWidth(end.splineIndex) * 0.65f,
                        spline.GetLength() * 0.35f);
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
            int steps = Mathf.Max(1, Mathf.CeilToInt(usableLength * segmentsPerMeter));
            float traveled = start != null ? start.trimDistance : 0f;
            Vector3 previousCenter = Vector3.zero;
            Vector3 previousLeft = Vector3.zero;
            Vector3 previousRight = Vector3.zero;
            int previousLeftIndex = -1;
            int previousRightIndex = -1;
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
                Vector3 leftPoint = center - right * (width * 0.5f);
                Vector3 rightPoint = center + right * (width * 0.5f);
                float previousTraveled = traveled;
                if (i > 0) traveled += Vector3.Distance(previousCenter, center);
                previousCenter = center;

                int leftIndex = vertices.Count;
                int rightIndex = leftIndex + 1;
                vertices.Add(leftPoint);
                vertices.Add(rightPoint);
                normals.Add(Vector3.up);
                normals.Add(Vector3.up);
                uv.Add(new Vector2(0f, traveled / repeatMeters));
                uv.Add(new Vector2(width / repeatMeters, traveled / repeatMeters));

                if (i == 0 && start != null && start.trimDistance > 0f)
                {
                    start.cornerA = leftPoint;
                    start.cornerB = rightPoint;
                    start.hasCorners = true;
                }
                if (i == steps && end != null && end.trimDistance > 0f)
                {
                    end.cornerA = leftPoint;
                    end.cornerB = rightPoint;
                    end.hasCorners = true;
                }
                if (i == 0)
                {
                    if (!spline.Closed && (start == null || start.trimDistance <= 0f))
                        AddQuad(vertices, normals, uv, triangles,
                            leftPoint, rightPoint, rightPoint + down, leftPoint + down,
                            new Vector2(0f, 0f), new Vector2(1f, 0f),
                            new Vector2(1f, roadThickness / repeatMeters),
                            new Vector2(0f, roadThickness / repeatMeters));
                    previousLeft = leftPoint;
                    previousRight = rightPoint;
                    previousLeftIndex = leftIndex;
                    previousRightIndex = rightIndex;
                    continue;
                }
                triangles.Add(previousLeftIndex);
                triangles.Add(leftIndex);
                triangles.Add(previousRightIndex);
                triangles.Add(previousRightIndex);
                triangles.Add(leftIndex);
                triangles.Add(rightIndex);

                float u0 = previousTraveled / repeatMeters;
                float u1 = traveled / repeatMeters;
                float v = roadThickness / repeatMeters;
                AddQuad(vertices, normals, uv, triangles,
                    previousLeft, previousLeft + down, leftPoint + down, leftPoint,
                    new Vector2(u0, 0f), new Vector2(u0, v),
                    new Vector2(u1, v), new Vector2(u1, 0f));
                AddQuad(vertices, normals, uv, triangles,
                    previousRight, rightPoint, rightPoint + down, previousRight + down,
                    new Vector2(u0, 0f), new Vector2(u1, 0f),
                    new Vector2(u1, v), new Vector2(u0, v));
                AddQuad(vertices, normals, uv, triangles,
                    previousLeft + down, previousRight + down, rightPoint + down, leftPoint + down,
                    new Vector2(0f, u0), new Vector2(1f, u0),
                    new Vector2(1f, u1), new Vector2(0f, u1));

                if (i == steps && !spline.Closed && (end == null || end.trimDistance <= 0f))
                    AddQuad(vertices, normals, uv, triangles,
                        rightPoint, leftPoint, leftPoint + down, rightPoint + down,
                        new Vector2(1f, 0f), new Vector2(0f, 0f),
                        new Vector2(0f, v), new Vector2(1f, v));

                previousLeft = leftPoint;
                previousRight = rightPoint;
                previousLeftIndex = leftIndex;
                previousRightIndex = rightIndex;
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

        private static void AddDamagePatch(Spline spline, float distance, float width, float length,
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

            Vector3 raised = Vector3.up * 0.035f;
            int first = vertices.Count;
            vertices.Add((Vector3)startPosition + startRight * (lateral - width * 0.5f) + raised);
            vertices.Add((Vector3)startPosition + startRight * (lateral + width * 0.5f) + raised);
            vertices.Add((Vector3)endPosition + endRight * (lateral - width * 0.5f) + raised);
            vertices.Add((Vector3)endPosition + endRight * (lateral + width * 0.5f) + raised);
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
            var corners = new List<Corner>();
            foreach (Endpoint end in junction.ends)
            {
                if (!end.hasCorners) return;
                AddCorner(end.cornerA, end);
                AddCorner(end.cornerB, end);
            }
            if (corners.Count < 3) return;
            corners.Sort((a, b) => a.angle.CompareTo(b.angle));

            int centerIndex = vertices.Count;
            vertices.Add(junction.center);
            normals.Add(Vector3.up);
            uv.Add(new Vector2(junction.center.x, junction.center.z) / textureRepeatMeters);
            foreach (Corner corner in corners)
            {
                vertices.Add(corner.point);
                normals.Add(Vector3.up);
                uv.Add(new Vector2(corner.point.x, corner.point.z) / textureRepeatMeters);
            }
            for (int i = 0; i < corners.Count; i++)
            {
                int current = centerIndex + 1 + i;
                int next = centerIndex + 1 + (i + 1) % corners.Count;
                triangles.Add(centerIndex);
                triangles.Add(next);
                triangles.Add(current);
            }

            Vector3 down = Vector3.down * roadThickness;
            int bottomCenterIndex = vertices.Count;
            vertices.Add(junction.center + down);
            normals.Add(Vector3.down);
            uv.Add(new Vector2(junction.center.x, junction.center.z) / textureRepeatMeters);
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
                AddQuad(vertices, normals, uv, triangles,
                    a.point, b.point, b.point + down, a.point + down,
                    new Vector2(a.point.x, a.point.z) / textureRepeatMeters,
                    new Vector2(b.point.x, b.point.z) / textureRepeatMeters,
                    new Vector2(b.point.x, b.point.z) / textureRepeatMeters + Vector2.up * (roadThickness / textureRepeatMeters),
                    new Vector2(a.point.x, a.point.z) / textureRepeatMeters + Vector2.up * (roadThickness / textureRepeatMeters));
            }

            void AddCorner(Vector3 point, Endpoint endpoint)
            {
                foreach (Corner existing in corners)
                    if ((existing.point - point).sqrMagnitude < 0.0001f) return;
                Vector3 offset = point - junction.center;
                corners.Add(new Corner { point = point,
                    angle = Mathf.Atan2(offset.z, offset.x), endpoint = endpoint });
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
