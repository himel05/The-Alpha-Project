using UnityEngine;

namespace AlphaProject
{
    // Runs on the Animator object so its IK callback can pose the hands around the existing weapon.
    public sealed class HostileAnimationFeedback : MonoBehaviour
    {
        private Animator animator;
        private Transform gun;
        private Vector3 gunRest;
        private bool rifle;
        private bool dead;
        private float recoil;
        private float aim;
        private float reloadUntil;

        public static HostileAnimationFeedback Attach(Transform visual, bool twoHanded)
        {
            if (visual == null || GameplayFeedback.Library == null) return null;
            Animator animator = visual.GetComponentInChildren<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return null;
            animator.runtimeAnimatorController = GameplayFeedback.Library.hostileController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var feedback = animator.gameObject.AddComponent<HostileAnimationFeedback>();
            feedback.animator = animator;
            feedback.gun = visual.Find("Equipped Weapon");
            feedback.rifle = twoHanded;
            if (feedback.gun != null) feedback.gunRest = feedback.gun.localPosition;
            return feedback;
        }

        public void Move(float speed, bool combat)
        {
            animator.SetFloat("MoveSpeed", speed, .15f, Time.deltaTime);
            aim = Mathf.MoveTowards(aim, combat && !dead ? 1f : .3f, Time.deltaTime * 6f);
        }

        public void Fire() { recoil = .06f; }
        public void Reload(float seconds) { reloadUntil = Time.time + seconds; }
        public void Hit() { if (!dead) animator.SetTrigger("Hit"); }
        public void Die()
        {
            dead = true;
            animator.ResetTrigger("Hit");
            animator.SetBool("Dead", true);
            // Keep the weapon attached to the hand as the body falls; the loot lookup is recursive.
            if (gun != null)
            {
                Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (hand != null) gun.SetParent(hand, true);
            }
        }

        private void LateUpdate()
        {
            if (gun == null || dead) return;
            recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * .5f);
            gun.localPosition = gunRest + Vector3.back * recoil
                + Vector3.down * (Time.time < reloadUntil ? .18f : 0f);
        }

        private void OnAnimatorIK(int layer)
        {
            if (animator == null || gun == null || dead) return;
            float weight = Time.time < reloadUntil ? aim * .3f : aim;
            animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
            animator.SetIKPosition(AvatarIKGoal.RightHand, gun.position);
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, rifle ? weight : 0f);
            animator.SetIKPosition(AvatarIKGoal.LeftHand, gun.position + transform.forward * .25f);
        }
    }
}
