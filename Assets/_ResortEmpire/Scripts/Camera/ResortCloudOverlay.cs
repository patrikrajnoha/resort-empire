using UnityEngine;

namespace ResortEmpire
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ResortCloudOverlay : MonoBehaviour
    {
        [SerializeField] private ResortTouchCameraController cameraController;
        [SerializeField, Range(0f, 0.99f)] private float fadeStartZoom = 0.62f;
        [SerializeField, Range(0.01f, 1f)] private float fullOpacityZoom = 0.95f;

        private CanvasRenderer cloudRenderer;

        private void OnEnable()
        {
            cloudRenderer = GetComponent<CanvasRenderer>();
            LateUpdate();
        }

        private void LateUpdate()
        {
            float zoom = cameraController != null ? cameraController.OrthographicZoomFraction : 0f;
            float fadeEnd = Mathf.Max(fullOpacityZoom, fadeStartZoom + 0.01f);
            float opacity = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeStartZoom, fadeEnd, zoom));

            if (cloudRenderer.GetAlpha() != opacity)
                cloudRenderer.SetAlpha(opacity);
        }

        private void OnDisable()
        {
            cloudRenderer.SetAlpha(0f);
        }
    }
}
