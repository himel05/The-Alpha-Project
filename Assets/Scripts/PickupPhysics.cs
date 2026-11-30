using UnityEngine;

namespace AlphaProject
{
    public static class PickupPhysics
    {
        public static void Ensure(GameObject pickup)
        {
            Transform visual = pickup.transform.Find("Item Visual");
            if (visual == null) visual = pickup.transform.Find("Ammo Visual");
            if (visual == null) visual = pickup.transform.Find("Crate Visual");
            if (visual == null) visual = pickup.transform;

            Bounds bounds = new Bounds();
            bool found = false;
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }

            BoxCollider box = pickup.GetComponent<BoxCollider>();
            if (box == null) box = pickup.AddComponent<BoxCollider>();
            if (found)
            {
                box.center = pickup.transform.InverseTransformPoint(bounds.center);
                Vector3 scale = pickup.transform.lossyScale;
                box.size = new Vector3(
                    Mathf.Max(.12f, bounds.size.x / Mathf.Max(.001f, Mathf.Abs(scale.x))),
                    Mathf.Max(.12f, bounds.size.y / Mathf.Max(.001f, Mathf.Abs(scale.y))),
                    Mathf.Max(.12f, bounds.size.z / Mathf.Max(.001f, Mathf.Abs(scale.z))));
            }
            else
            {
                box.center = Vector3.up * .175f;
                box.size = Vector3.one * .35f;
            }
            box.isTrigger = false;

            foreach (Collider child in pickup.GetComponentsInChildren<Collider>(true))
                if (child != box) child.enabled = false;

            Rigidbody body = pickup.GetComponent<Rigidbody>();
            if (body == null) body = pickup.AddComponent<Rigidbody>();
            body.mass = pickup.GetComponent<WeaponPickup>() != null ? 5f : 1f;
            body.useGravity = true;
            body.isKinematic = false;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        }
    }
}
