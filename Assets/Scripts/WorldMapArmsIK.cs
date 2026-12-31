using UnityEngine;

public sealed class WorldMapArmsIK : MonoBehaviour
{
    private Animator animator;
    private bool isWalking;

    public void Initialize(Animator targetAnimator)
    {
        animator = targetAnimator;
    }

    public void SetWalking(bool walking)
    {
        isWalking = walking;
    }

    private void Awake()
    {
        if (animator == null)
            animator = GetComponent<Animator>();
    }

    private void OnAnimatorIK(int layerIndex)
    {
        if (animator == null || !animator.isHuman)
            return;

        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (hips == null)
            return;

        Vector3 right = animator.transform.right;
        Vector3 forward = animator.transform.forward;
        float swing = isWalking ? Mathf.Sin(Time.time * 8f) * 0.035f : 0f;
        Vector3 hipPosition = hips.position;

        SetHandTarget(AvatarIKGoal.LeftHand,
            hipPosition - right * 0.27f + Vector3.down * 0.16f + forward * swing,
            hipPosition - right * 0.42f + Vector3.up * 0.06f - forward * 0.12f);
        SetHandTarget(AvatarIKGoal.RightHand,
            hipPosition + right * 0.27f + Vector3.down * 0.16f - forward * swing,
            hipPosition + right * 0.42f + Vector3.up * 0.06f - forward * 0.12f);
    }

    private void SetHandTarget(AvatarIKGoal hand, Vector3 handPosition, Vector3 elbowPosition)
    {
        animator.SetIKPositionWeight(hand, 1f);
        animator.SetIKPosition(hand, handPosition);
        animator.SetIKRotationWeight(hand, 0f);

        AvatarIKHint elbow = hand == AvatarIKGoal.LeftHand ? AvatarIKHint.LeftElbow : AvatarIKHint.RightElbow;
        animator.SetIKHintPositionWeight(elbow, 0.65f);
        animator.SetIKHintPosition(elbow, elbowPosition);
    }
}
