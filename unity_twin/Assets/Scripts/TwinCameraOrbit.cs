using UnityEngine;

namespace AgvTwin
{
    /// <summary>
    /// 右键或空白区域左键拖动旋转、滚轮缩放；鼠标位于上下 HUD 面板内时忽略左键拖动，
    /// 避免点击 Play / Work 等按钮时误转相机。
    /// </summary>
    public class TwinCameraOrbit : MonoBehaviour
    {
        public Vector3 target = new Vector3(22f, 1.2f, 14f);
        public float distance = 54f;
        public float yaw = 0f;
        public float pitch = 38f;
        public float minDistance = 14f;
        public float maxDistance = 95f;

        private void LateUpdate()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            Vector3 mouse = Input.mousePosition;
            Vector2 guiPosition = new Vector2(mouse.x, Screen.height - mouse.y);
            bool overHud = TwinSceneBuilder.HudTopScreenRect.Contains(guiPosition) ||
                           TwinSceneBuilder.HudBottomScreenRect.Contains(guiPosition);
            bool dragging = Input.GetMouseButton(1) || (Input.GetMouseButton(0) && !overHud);
            if (dragging)
            {
                yaw += Input.GetAxis("Mouse X") * 3f;
                pitch -= Input.GetAxis("Mouse Y") * 3f;
                pitch = Mathf.Clamp(pitch, 15f, 85f);
            }

            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (Mathf.Abs(scroll) > 0.0001f)
            {
                distance = Mathf.Clamp(distance - scroll * 22f, minDistance, maxDistance);
            }
#endif
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 offset = rotation * new Vector3(0f, 0f, -distance);
            transform.position = target + offset;
            transform.rotation = Quaternion.LookRotation(target - transform.position, Vector3.up);
        }
    }
}
