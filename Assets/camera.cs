using UnityEngine;

public class camera : MonoBehaviour {
    [Header("Target")]
    [SerializeField] private Transform target;

    [Header("Vertical Framing")]
    [Tooltip("0.333 places the target 1/3 up from the bottom of the viewport.")]
    [Range(0.05f, 0.95f)]
    [SerializeField] private float verticalViewportAnchor = 1f / 3f;

    [Header("Smoothing")]
    [Tooltip("0 = instant lock, higher values = smoother lag.")]
    [SerializeField] private float smoothTime = 0.12f;

    [Header("Optional Vertical Bounds")]
    [SerializeField] private bool clampVertical = false;
    [SerializeField] private float minCameraY = -10f;
    [SerializeField] private float maxCameraY = 50f;

    private Camera cam;
    private float verticalVelocity;

    private void Awake() {
        cam = GetComponent<Camera>();
    }

    private void LateUpdate() {
        if (target == null) return;

        if (!cam.orthographic) {
            Debug.LogWarning("VerticalCameraFollow is designed for an Orthographic camera.", this);
            return;
        }

        float orthoSize = cam.orthographicSize;
        float anchorOffsetFromCenter = (0.5f - verticalViewportAnchor) * (2f * orthoSize);
        float desiredY = target.position.y + anchorOffsetFromCenter;

        if (clampVertical) {
            desiredY = Mathf.Clamp(desiredY, minCameraY, maxCameraY);
        }

        float newY = smoothTime <= 0f
            ? desiredY
            : Mathf.SmoothDamp(transform.position.y, desiredY, ref verticalVelocity, smoothTime);

        transform.position = new Vector3(transform.position.x, newY, transform.position.z);
    }
}