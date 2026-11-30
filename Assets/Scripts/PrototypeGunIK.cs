using UnityEngine;

namespace AlphaProject
{
    [RequireComponent(typeof(Animator))]
    public sealed class PrototypeGunIK : MonoBehaviour
    {
        private Animator soldierAnimator;
        private PrototypeWeapon weapon;
        private Transform gun;
        private bool twoHanded = true;
        private float barrelDirection = 1f;

        public void Configure(PrototypeWeapon owner, Transform thirdPersonGun,
            bool useBothHands = true, float forwardSign = 1f)
        {
            weapon = owner;
            gun = thirdPersonGun;
            twoHanded = useBothHands;
            barrelDirection = forwardSign;
            soldierAnimator = GetComponent<Animator>();
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (soldierAnimator == null || !soldierAnimator.isHuman)
                return;

            float weight = weapon != null && gun != null ? weapon.ThirdPersonAimWeight : 0f;
            soldierAnimator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
            soldierAnimator.SetIKPositionWeight(AvatarIKGoal.LeftHand, twoHanded ? weight : 0f);
            if (weight <= 0f) return;

            soldierAnimator.SetIKPosition(AvatarIKGoal.RightHand,
                gun.TransformPoint(new Vector3(0f, -0.06f, 0.02f)));
            if (twoHanded)
                soldierAnimator.SetIKPosition(AvatarIKGoal.LeftHand,
                    gun.TransformPoint(new Vector3(0f, -0.04f, 0.29f * barrelDirection)));
        }
    }
}
