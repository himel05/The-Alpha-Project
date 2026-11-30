using UnityEngine;

namespace AlphaProject
{
    public static class BuildingFootprint
    {
        public static Vector2 Measure(Transform root)
        {
            Transform doorWall = root.Find("basic_wall_door");
            Transform garageLeft = root.Find("Garage Door Left/garage_door_left");
            Transform garageRight = root.Find("Garage Door Right/garage_door_right");
            Vector3 min = Vector3.zero;
            Vector3 max = Vector3.zero;
            bool found = false;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                if (doorWall != null && filter.transform != doorWall) continue;
                if (garageLeft != null && garageRight != null
                    && filter.transform != garageLeft
                    && filter.transform != garageRight) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f,
                            (i & 2) == 0 ? -1f : 1f,
                            (i & 4) == 0 ? -1f : 1f));
                    Vector3 local = Quaternion.Inverse(root.rotation)
                        * (filter.transform.TransformPoint(corner) - root.position);
                    if (!found)
                    {
                        min = max = local;
                        found = true;
                    }
                    else
                    {
                        min = Vector3.Min(min, local);
                        max = Vector3.Max(max, local);
                    }
                }
            }
            return found ? new Vector2(max.x - min.x, max.z - min.z)
                : Vector2.one;
        }
    }
}
