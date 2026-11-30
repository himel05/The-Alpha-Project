using UnityEngine;

namespace AlphaProject
{
    public sealed class SlidingDoorController : MonoBehaviour, IBuildingDoor
    {
        private const string MotionPath = "BuildingAnimations/door animation";
        private const string SourceDoorPath = "basic_wall_with_door/slide_door";

        private static GameObject motionSource;
        private static AnimationClip motionClip;
        private static Transform sourceDoor;
        private static Renderer[] sourceRenderers;
        private static Vector3 sourceClosedPosition;
        private static float sourceTravel;

        private Transform door;
        private Vector3 closedPosition;
        private float travelScale;
        private float fallbackTravel;
        private float playbackTime;
        private bool shouldOpen;

        public Transform DoorTransform => transform;
        public bool DoorIsOpen => shouldOpen;
        public void ToggleDoor() => Toggle();

        [ContextMenu("Toggle Sliding Door")]
        public void Toggle()
        {
            shouldOpen = !shouldOpen;
            GameplayFeedback.Sound(shouldOpen ? "DoorOpen" : "DoorClose", transform.position);
        }

        private void Awake()
        {
            door = transform.Find("Sliding Door/slide_door");
            if (door == null)
            {
                enabled = false;
                return;
            }
            closedPosition = door.localPosition;
            MeshFilter filter = door.GetComponent<MeshFilter>();
            float width = filter != null && filter.sharedMesh != null
                ? filter.sharedMesh.bounds.size.z * door.localScale.z : 0.75f;
            float wallWidth = BuildingFootprint.Measure(transform).y;
            fallbackTravel = Mathf.Max(0f, (wallWidth - width) * 0.5f);
            EnsureMotionSource();
            travelScale = Mathf.Abs(sourceTravel) > 0.0001f
                ? fallbackTravel / Mathf.Abs(sourceTravel) : 1f;
        }

        private void OnEnable() => BuildingDoorInteraction.Register(this);
        private void OnDisable() => BuildingDoorInteraction.Unregister(this);

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (door == null) return;
            if (BuildingDoorInteraction.WasPressed(this)) Toggle();

            float duration = motionClip != null ? motionClip.length : 1f;
            playbackTime = Mathf.MoveTowards(playbackTime,
                shouldOpen ? duration : 0f, Time.deltaTime);
            if (motionClip != null && sourceDoor != null)
            {
                motionClip.SampleAnimation(motionSource, playbackTime);
                door.localPosition = closedPosition
                    + (sourceDoor.localPosition - sourceClosedPosition) * travelScale;
                HideSourceRenderers();
            }
            else
            {
                door.localPosition = closedPosition + Vector3.forward
                    * (fallbackTravel * Mathf.Clamp01(playbackTime));
            }
        }

        private void OnGUI() => BuildingDoorInteraction.DrawPrompt(this, "sliding door");

        private static void EnsureMotionSource()
        {
            if (motionSource != null && motionClip != null && sourceDoor != null) return;
            GameObject model = Resources.Load<GameObject>(MotionPath);
            AnimationClip[] clips = Resources.LoadAll<AnimationClip>(MotionPath);
            if (model == null)
            {
                Debug.LogError("Sliding door animation FBX was not loaded: " + MotionPath);
                return;
            }
            motionClip = null;
            foreach (AnimationClip clip in clips)
                if (clip != null && clip.name == "door animation") motionClip = clip;
            if (motionClip == null)
            {
                Debug.LogError("Sliding door animation clip was not found: " + MotionPath);
                return;
            }
            motionSource = Instantiate(model);
            motionSource.name = "Sliding Door Animation Source";
            motionSource.hideFlags = HideFlags.HideAndDontSave;
            motionSource.transform.position = Vector3.down * 10000f;
            sourceRenderers = motionSource.GetComponentsInChildren<Renderer>();
            sourceDoor = motionSource.transform.Find(SourceDoorPath);
            if (sourceDoor == null)
            {
                Debug.LogError("Sliding door animation does not contain " + SourceDoorPath);
                Destroy(motionSource);
                motionSource = null;
                motionClip = null;
                return;
            }
            motionClip.SampleAnimation(motionSource, 0f);
            sourceClosedPosition = sourceDoor.localPosition;
            motionClip.SampleAnimation(motionSource, motionClip.length);
            sourceTravel = sourceDoor.localPosition.z - sourceClosedPosition.z;
            motionClip.SampleAnimation(motionSource, 0f);
            HideSourceRenderers();
        }

        private static void HideSourceRenderers()
        {
            if (sourceRenderers == null) return;
            foreach (Renderer renderer in sourceRenderers)
                if (renderer != null) renderer.enabled = false;
        }
    }
}
