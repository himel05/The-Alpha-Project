using UnityEngine;

namespace AlphaProject
{
    public static class GarageDoorAssembly
    {
        private const float FrameProjection = 0.02f;
        private const float PanelInset = 0.1f;
        private static readonly string[] StructuralParts =
            { "Garage Door Left", "Garage Door Right", "Garage Door Frame" };

        public static GameObject Create(GameObject left, GameObject right,
            GameObject frame, GameObject panel, float wallWidth)
        {
            if (left == null || right == null || frame == null || panel == null)
                return null;

            GameObject root = new GameObject("Garage Door Wall");
            Add(root.transform, left, 0f, wallWidth * 0.5f);
            Add(root.transform, right, 0f, -wallWidth * 0.5f);
            Add(root.transform, frame, -0.1f, 0f);
            Add(root.transform, panel, 0f, 0f);
            AlignFrame(root);
            AlignPanel(root);
            return root;
        }

        public static bool AlignSideWalls(GameObject root)
        {
            if (root == null) return false;
            Transform left = root.transform.Find("Garage Door Left");
            Transform right = root.transform.Find("Garage Door Right");
            if (left == null || right == null) return false;

            float leftZ = left.localPosition.z;
            float rightZ = right.localPosition.z;
            if (leftZ > rightZ) return false;
            left.localPosition = new Vector3(left.localPosition.x,
                left.localPosition.y, rightZ);
            right.localPosition = new Vector3(right.localPosition.x,
                right.localPosition.y, leftZ);
            return true;
        }

        public static bool AlignFrame(GameObject root)
        {
            if (root == null) return false;
            Transform wall = root.transform.Find("Garage Door Left");
            Transform frame = root.transform.Find("Garage Door Frame");
            if (wall == null || frame == null) return false;

            float wallFront = LocalMinX(root.transform, wall);
            float frameFront = LocalMinX(root.transform, frame);
            if (wallFront == float.MaxValue || frameFront == float.MaxValue)
                return false;
            float shift = wallFront - FrameProjection - frameFront;
            if (Mathf.Abs(shift) < 0.001f) return false;
            frame.localPosition += new Vector3(shift, 0f, 0f);
            return true;
        }

        public static bool AlignPanel(GameObject root)
        {
            if (root == null) return false;
            Transform frame = root.transform.Find("Garage Door Frame");
            Transform panel = root.transform.Find("Garage Door Panel");
            if (frame == null || panel == null) return false;

            float frameFront = LocalMinX(root.transform, frame);
            float panelFront = LocalMinX(root.transform, panel);
            if (frameFront == float.MaxValue || panelFront == float.MaxValue)
                return false;
            float shift = frameFront + PanelInset - panelFront;
            if (Mathf.Abs(shift) < 0.001f) return false;
            panel.localPosition += new Vector3(shift, 0f, 0f);
            return true;
        }

        public static float StructuralTop(GameObject root)
        {
            float top = float.MinValue;
            foreach (string name in StructuralParts)
            {
                Transform part = root.transform.Find(name);
                if (part == null) continue;
                foreach (Renderer renderer in part.GetComponentsInChildren<Renderer>())
                    top = Mathf.Max(top, renderer.bounds.max.y);
            }
            return top == float.MinValue ? root.transform.position.y : top;
        }

        private static float LocalMinX(Transform root, Transform child)
        {
            float min = float.MaxValue;
            foreach (MeshFilter filter in child.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Bounds bounds = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f,
                            (i & 2) == 0 ? -1f : 1f,
                            (i & 4) == 0 ? -1f : 1f));
                    float x = root.InverseTransformPoint(
                        filter.transform.TransformPoint(corner)).x;
                    min = Mathf.Min(min, x);
                }
            }
            return min;
        }

        private static void Add(Transform parent, GameObject prefab, float x, float z)
        {
            GameObject part = Object.Instantiate(prefab, parent);
            part.name = prefab.name;
            part.transform.localPosition = new Vector3(x, 0f, z);
            part.transform.localRotation = Quaternion.identity;
        }
    }
}
