using UnityEngine;

namespace AgvTwin
{
    /// <summary>让世界空间文字始终朝向相机。</summary>
    public class Billboard : MonoBehaviour
    {
        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            transform.rotation = Quaternion.LookRotation(
                transform.position - cam.transform.position,
                Vector3.up
            );
        }
    }
}