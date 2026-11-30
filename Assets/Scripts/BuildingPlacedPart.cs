using UnityEngine;

namespace AlphaProject
{
    public enum BuildingPartKind
    {
        Foundation,
        Wall,
        Roof,
        Door,
        Free,
        Armor,
        GarageDoor
    }

    public sealed class BuildingPlacedPart : MonoBehaviour
    {
        public const float FoundationBuriedFraction = 0.75f;

        [SerializeField] private BuildingPartKind kind;
        [SerializeField] private BuildingPlacedPart support;
        [SerializeField] private BuildingPlacedPart secondarySupport;
        [SerializeField] private int wallSide = -1;
        [SerializeField] private Vector2 footprint;
        [SerializeField] private bool hasDoorOpening;

        public BuildingPartKind Kind => kind;
        public BuildingPlacedPart Support => support;
        public BuildingPlacedPart SecondarySupport => secondarySupport;
        public BuildingPlacedPart Foundation => kind == BuildingPartKind.Foundation
            ? this : kind == BuildingPartKind.Wall || kind == BuildingPartKind.Roof
                || kind == BuildingPartKind.GarageDoor
                ? support : kind == BuildingPartKind.Door && support != null
                    ? support.Foundation : null;
        public int WallSide => wallSide;
        public Vector2 Footprint => footprint;
        public bool HasDoorOpening => hasDoorOpening;

        private void Start()
        {
            if (kind == BuildingPartKind.GarageDoor
                && GetComponent<GarageDoorController>() == null)
                gameObject.AddComponent<GarageDoorController>();
            if (kind == BuildingPartKind.Wall && hasDoorOpening
                && transform.Find("Sliding Door/slide_door") != null
                && GetComponent<SlidingDoorController>() == null)
                gameObject.AddComponent<SlidingDoorController>();
            // Built gun workbench: E opens the gun mod window.
            if (name == GunWorkbench.PartName && gameObject.layer != 2
                && GetComponent<GunWorkbench>() == null)
                gameObject.AddComponent<GunWorkbench>();
        }

        public void Initialize(BuildingPartKind partKind, BuildingPlacedPart anchor,
            int side, Vector2 size, bool doorOpening,
            BuildingPlacedPart secondAnchor = null)
        {
            kind = partKind;
            support = anchor;
            secondarySupport = secondAnchor;
            wallSide = side;
            footprint = size;
            hasDoorOpening = doorOpening;
        }
    }
}
