using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// Unity 旧 Input API 的 IPlayerInput 实现（2026-12-02 阶段 3-5）。
    /// fresh-key 屏蔽逻辑从 PlayerController 搬到这里——Core 不再知道 KeyCode。
    /// </summary>
    public sealed class UnityPlayerInput : IPlayerInput
    {
        private int heldMoveMask;

        public Vector2 Move
        {
            get
            {
                float h, v;
                if (heldMoveMask == 0)
                {
                    h = Input.GetAxisRaw("Horizontal");
                    v = Input.GetAxisRaw("Vertical");
                }
                else
                {
                    h = MaskedKey(KeyCode.D, 1) - MaskedKey(KeyCode.A, 2);
                    v = MaskedKey(KeyCode.W, 4) - MaskedKey(KeyCode.S, 8);
                }
                return new Vector2(h, v);
            }
        }

        public bool CancelPressed => Input.GetKeyDown(KeyCode.Escape);
        public bool RetryPressed => Input.GetKeyDown(KeyCode.R);
        public bool NextLevelPressed => Input.GetKeyDown(KeyCode.N);
        public bool InteractPressed => Input.GetKeyDown(KeyCode.E);

        public bool AttackDown(int actionIndex) =>
            actionIndex == 0 ? Input.GetMouseButtonDown(0) : Input.GetMouseButtonDown(1);

        public bool AttackUp(int actionIndex) =>
            actionIndex == 0 ? Input.GetMouseButtonUp(0) : Input.GetMouseButtonUp(1);

        public void SuppressHeldMovementUntilRelease()
        {
            heldMoveMask = 0;
            if (Input.GetKey(KeyCode.D)) heldMoveMask |= 1;
            if (Input.GetKey(KeyCode.A)) heldMoveMask |= 2;
            if (Input.GetKey(KeyCode.W)) heldMoveMask |= 4;
            if (Input.GetKey(KeyCode.S)) heldMoveMask |= 8;
        }

        private int MaskedKey(KeyCode key, int bit)
        {
            if ((heldMoveMask & bit) == 0) return Input.GetKey(key) ? 1 : 0;
            if (!Input.GetKey(key)) heldMoveMask &= ~bit; // 松开即解除该键屏蔽
            return 0;
        }
    }

    /// <summary>俯视相机瞄准投影：光标打到过玩家腰部的水平面，取水平方向。</summary>
    public sealed class CameraAimProjector : IAimProjector
    {
        public Vector3 ProjectAim(Vector3 playerPosition, float aimHeight)
        {
            Camera cam = Camera.main;
            if (cam == null) return Vector3.forward;

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            Vector3 planePoint = playerPosition + Vector3.up * aimHeight;
            var plane = new Plane(Vector3.up, planePoint);
            if (!plane.Raycast(ray, out float enter)) return Vector3.forward;

            Vector3 dir = ray.GetPoint(enter) - planePoint;
            dir.y = 0f;
            return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
        }
    }
}
