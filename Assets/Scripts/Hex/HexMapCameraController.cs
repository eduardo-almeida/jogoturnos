using UnityEngine;
using UnityEngine.InputSystem;

public sealed class HexMapCameraController : MonoBehaviour
{
    [SerializeField] private float panSpeed = 14f;
    [SerializeField] private float zoomSpeed = 5f;
    [SerializeField] private float minZoom = 8f;
    [SerializeField] private float maxZoom = 160f;
    [SerializeField] private float tilt = 48f;
    [SerializeField] private float turnSpeed = 100f;

    private Camera targetCamera;
    private Vector3 pivot;
    private float yaw;

    public void Initialize(Camera cameraToControl, Vector3 mapCenter, float initialZoom)
    {
        targetCamera = cameraToControl;
        pivot = mapCenter;
        targetCamera.orthographic = true;
        targetCamera.orthographicSize = Mathf.Clamp(initialZoom, minZoom, maxZoom);
        ApplyTransform();
    }

    private void LateUpdate()
    {
        if (targetCamera == null)
            return;

        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;

        Vector2 movement = Vector2.zero;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed) movement.y += 1f;
            if (keyboard.sKey.isPressed) movement.y -= 1f;
            if (keyboard.dKey.isPressed) movement.x += 1f;
            if (keyboard.aKey.isPressed) movement.x -= 1f;
            if (keyboard.qKey.isPressed) yaw -= turnSpeed * Time.deltaTime;
            if (keyboard.eKey.isPressed) yaw += turnSpeed * Time.deltaTime;
        }

        Vector3 flatForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 flatRight = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        pivot += (flatForward * movement.y + flatRight * movement.x) *
                 (panSpeed * Mathf.Max(1f, targetCamera.orthographicSize / 12f) * Time.deltaTime);

        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                targetCamera.orthographicSize = Mathf.Clamp(
                    targetCamera.orthographicSize - scroll * zoomSpeed * 0.01f,
                    minZoom,
                    maxZoom
                );
            }

            if (mouse.rightButton.isPressed && mouse.delta.ReadValue().sqrMagnitude > 0f)
                yaw += mouse.delta.ReadValue().x * turnSpeed * 0.015f;
        }

        ApplyTransform();
    }

    public void FrameMap(Vector3 mapCenter, float zoom)
    {
        pivot = mapCenter;
        targetCamera.orthographicSize = Mathf.Clamp(zoom, minZoom, maxZoom);
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        Quaternion rotation = Quaternion.Euler(tilt, yaw, 0f);
        targetCamera.transform.SetPositionAndRotation(
            pivot - rotation * Vector3.forward * (targetCamera.orthographicSize * 2f),
            rotation
        );
    }
}
