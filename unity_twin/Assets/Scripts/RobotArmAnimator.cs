using UnityEngine;

namespace AgvTwin
{
    /// <summary>给机械臂三个关节加缓慢的往复摆动，让场景有“在运转”的感觉。</summary>
    public class RobotArmAnimator : MonoBehaviour
    {
        public Transform turret;
        public Transform upperPivot;
        public Transform forePivot;
        public float baseYaw;
        public float baseUpperPitch = -22f;
        public float baseForePitch = 62f;
        public float phase;

        private void Update()
        {
            float t = Time.time;
            if (turret != null)
            {
                turret.localRotation = Quaternion.Euler(
                    0f, baseYaw + Mathf.Sin(t * 0.55f + phase) * 10f, 0f
                );
            }
            if (upperPivot != null)
            {
                upperPivot.localRotation = Quaternion.Euler(
                    baseUpperPitch + Mathf.Sin(t * 0.80f + phase) * 6f, 0f, 0f
                );
            }
            if (forePivot != null)
            {
                forePivot.localRotation = Quaternion.Euler(
                    baseForePitch + Mathf.Sin(t * 0.95f + phase + 1.2f) * 9f, 0f, 0f
                );
            }
        }
    }
}
