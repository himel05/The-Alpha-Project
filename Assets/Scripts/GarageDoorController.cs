using UnityEngine;

namespace AlphaProject
{
    public sealed class GarageDoorController : MonoBehaviour, IBuildingDoor
    {
        private const string MotionPath = "BuildingAnimations/door animation";
        private const string SourcePanelPath =
            "basic_wall_garage_door/garage_door/polySurface2";
        private const string SourceFramePath =
            "basic_wall_garage_door/garage_door/polySurface1";

        private static GameObject motionSource;
        private static Transform sourcePanel;
        private static AnimationClip motionClip;
        private static Renderer[] sourceRenderers;
        private static Vector3 sourceClosedPosition;
        private static Quaternion sourceClosedRotation;
        private static float sourceFrameHeight;

        private Transform panel;
        private Vector3 closedPosition;
        private Quaternion closedRotation;
        private float positionScale;
        private float playbackTime;
        private bool shouldOpen;

        public bool IsOpen => shouldOpen;
        public Transform DoorTransform => transform;
        public bool DoorIsOpen => shouldOpen;
        public void ToggleDoor() => Toggle();

        [ContextMenu("Toggle Garage Door")]
        public void Toggle()
        {
            shouldOpen = !shouldOpen;
            GameplayFeedback.Sound(shouldOpen ? "DoorOpen" : "DoorClose", transform.position, false, 1.15f);
        }

        private void Awake()
        {
            panel = transform.Find("Garage Door Panel/polySurface2");
            if (panel == null)
            {
                enabled = false;
                return;
            }
            closedPosition = panel.localPosition;
            closedRotation = panel.localRotation;
            EnsureMotionSource();
            Transform frame = transform.Find("Garage Door Frame/polySurface1");
            Renderer frameRenderer = frame != null ? frame.GetComponent<Renderer>() : null;
            float parentScaleY = Mathf.Abs(panel.parent.lossyScale.y);
            positionScale = frameRenderer != null && sourceFrameHeight > 0.0001f
                ? frameRenderer.bounds.size.y
                    / (Mathf.Max(0.0001f, parentScaleY) * sourceFrameHeight) : 1f;
        }

        private void OnEnable()
        {
            BuildingDoorInteraction.Register(this);
        }

        private void OnDisable()
        {
            BuildingDoorInteraction.Unregister(this);
        }

        private void Update()
        {
            if (GameMenu.IsBlockingGameplay) return;
            if (panel == null) return;
            if (BuildingDoorInteraction.WasPressed(this)) Toggle();

            if (motionClip == null || sourcePanel == null) return;
            float target = shouldOpen ? motionClip.length : 0f;
            playbackTime = Mathf.MoveTowards(playbackTime, target, Time.deltaTime);
            motionClip.SampleAnimation(motionSource, playbackTime);
            panel.localPosition = closedPosition
                + (sourcePanel.localPosition - sourceClosedPosition) * positionScale;
            panel.localRotation = sourcePanel.localRotation
                * Quaternion.Inverse(sourceClosedRotation) * closedRotation;
            HideSourceRenderers();
        }

        private void OnGUI()
        {
            if (GameMenu.IsBlockingGameplay) return;
            BuildingDoorInteraction.DrawPrompt(this, "garage door");
        }

        private static void EnsureMotionSource()
        {
            if (motionSource != null && motionClip != null && sourcePanel != null)
                return;

            GameObject model = Resources.Load<GameObject>(MotionPath);
            AnimationClip[] clips = Resources.LoadAll<AnimationClip>(MotionPath);
            if (model == null || clips.Length == 0)
            {
                Debug.LogError("Garage door animation FBX was not loaded: " + MotionPath);
                return;
            }

            motionClip = null;
            foreach (AnimationClip clip in clips)
                if (clip != null && clip.length > 0f
                    && (motionClip == null || clip.name == "door animation"))
                    motionClip = clip;
            if (motionClip == null) return;

            motionSource = Instantiate(model);
            motionSource.name = "Garage Door Animation Source";
            motionSource.hideFlags = HideFlags.HideAndDontSave;
            motionSource.transform.position = Vector3.down * 10000f;
            sourceRenderers = motionSource.GetComponentsInChildren<Renderer>();
            HideSourceRenderers();
            sourcePanel = motionSource.transform.Find(SourcePanelPath);
            if (sourcePanel == null)
            {
                Debug.LogError("Garage door animation does not contain " + SourcePanelPath);
                Destroy(motionSource);
                motionSource = null;
                motionClip = null;
                return;
            }

            motionClip.SampleAnimation(motionSource, 0f);
            sourceClosedPosition = sourcePanel.localPosition;
            sourceClosedRotation = sourcePanel.localRotation;
            Transform sourceFrame = motionSource.transform.Find(SourceFramePath);
            Renderer sourceRenderer = sourceFrame != null
                ? sourceFrame.GetComponent<Renderer>() : null;
            sourceFrameHeight = sourceRenderer != null
                ? sourceRenderer.bounds.size.y : 0f;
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
