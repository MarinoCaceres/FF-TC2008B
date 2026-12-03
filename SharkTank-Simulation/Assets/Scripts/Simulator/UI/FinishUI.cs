using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SharkTank.UI
{
    /// <summary>
    /// Shows the final stats and finish controls once the session is over.
    /// </summary>
    public sealed class FinishUI : MonoBehaviour
    {
        [Header("Finish UI")]
        [Tooltip("Canvas group used to fade the finish UI.")]
        [SerializeField] private CanvasGroup rootGroup;
        [Tooltip("Text body containing the final stats.")]
        [SerializeField] private TMP_Text statsText;
        [Tooltip("Button that ends the session.")]
        [SerializeField] private Button endButton;
        [Tooltip("Button that restarts the simulator.")]
        [SerializeField] private Button restartButton;

        [Header("Finish Camera")]
        [Tooltip("Camera moved to the finish camera point and orbited around the center point.")]
        [SerializeField] private Camera finishCamera;
        [Tooltip("Starting position and radius for the finish camera orbit.")]
        [SerializeField] private Transform finishCameraPoint;
        [Tooltip("Point the finish camera continuously looks at.")]
        [SerializeField] private Transform finishCenterPoint;
        [Tooltip("Orbit speed in degrees per second.")]
        [Min(0.1f)]
        [SerializeField] private float finishCameraOrbitSpeed = 8f;
        [Tooltip("Aim offset in degrees; positive values shift the scene left in the frame.")]
        [Range(0f, 30f)]
        [SerializeField] private float finishCameraRightAimOffsetDegrees = 8f;

        [Header("Animation")]
        [Tooltip("Duration of the finish UI fade in seconds.")]
        [SerializeField] private float fadeDuration = 0.25f;

        /// <summary>
        /// Occurs when the player presses the END button.
        /// </summary>
        public event Action OnEndPressed;

        /// <summary>
        /// Occurs when the player presses the RESTART button.
        /// </summary>
        public event Action OnRestartPressed;

        private Coroutine cameraOrbitCoroutine;

        private void Awake()
        {
            ResolveRestartButton();
            ResolveFinishCameraReferences();

            if (rootGroup != null)
            {
                rootGroup.alpha = 0f;
                rootGroup.interactable = false;
                rootGroup.blocksRaycasts = false;
            }

            if (endButton != null)
            {
                endButton.onClick.AddListener(HandleEndPressed);
                endButton.interactable = false;
            }

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(HandleRestartPressed);
                restartButton.interactable = false;
            }
        }

        private void OnDestroy()
        {
            StopCameraOrbit();

            if (endButton != null)
            {
                endButton.onClick.RemoveListener(HandleEndPressed);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveListener(HandleRestartPressed);
            }
        }

        private void OnDisable()
        {
            StopCameraOrbit();
        }

        /// <summary>
        /// Fills in the stats, fades in the UI, and enables the finish buttons.
        /// </summary>
        /// <param name="stats">The stats text shown in the panel.</param>
        public IEnumerator ShowStats(string stats)
        {
            if (rootGroup == null)
            {
                Debug.LogWarning("FinishUI cannot show because its CanvasGroup reference is missing.", this);
                yield break;
            }

            gameObject.SetActive(true);
            rootGroup.gameObject.SetActive(true);
            StartCameraOrbit();

            if (statsText != null)
            {
                statsText.text = stats ?? string.Empty;
            }

            rootGroup.interactable = true;
            rootGroup.blocksRaycasts = true;
            if (endButton != null)
            {
                endButton.interactable = true;
            }

            if (restartButton != null)
            {
                restartButton.interactable = true;
            }

            yield return FadeRootTo(1f);
        }

        /// <summary>
        /// Fades out the finish UI and disables its raycasts.
        /// </summary>
        public IEnumerator Hide()
        {
            StopCameraOrbit();

            if (rootGroup == null)
            {
                Debug.LogWarning("FinishUI cannot hide because its CanvasGroup reference is missing.", this);
                yield break;
            }

            yield return FadeRootTo(0f);
            rootGroup.interactable = false;
            rootGroup.blocksRaycasts = false;
            SetButtonsInteractable(false);
        }

        private IEnumerator FadeRootTo(float targetAlpha)
        {
            float startAlpha = rootGroup.alpha;
            float duration = Mathf.Max(0f, fadeDuration);
            float elapsed = 0f;

            if (duration <= 0f || Mathf.Approximately(startAlpha, targetAlpha))
            {
                rootGroup.alpha = targetAlpha;
                yield break;
            }

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / duration);
                rootGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, Mathf.SmoothStep(0f, 1f, progress));
                yield return null;
            }

            rootGroup.alpha = targetAlpha;
        }

        private void HandleEndPressed()
        {
            if (endButton == null || !endButton.interactable)
            {
                return;
            }

            SetButtonsInteractable(false);
            OnEndPressed?.Invoke();
        }

        private void HandleRestartPressed()
        {
            if (restartButton == null || !restartButton.interactable)
            {
                return;
            }

            SetButtonsInteractable(false);
            OnRestartPressed?.Invoke();
        }

        private void ResolveRestartButton()
        {
            if (restartButton != null || rootGroup == null)
            {
                return;
            }

            foreach (Button button in rootGroup.GetComponentsInChildren<Button>(true))
            {
                if (button.gameObject.name == "RestartButton")
                {
                    restartButton = button;
                    return;
                }
            }
        }

        private void SetButtonsInteractable(bool value)
        {
            if (endButton != null)
            {
                endButton.interactable = value;
            }

            if (restartButton != null)
            {
                restartButton.interactable = value;
            }
        }

        private void ResolveFinishCameraReferences()
        {
            if (finishCamera == null)
            {
                finishCamera = Camera.main;
            }

            if (finishCameraPoint == null)
            {
                GameObject pointObject = GameObject.Find("FinishCameraPoint");
                if (pointObject != null)
                {
                    finishCameraPoint = pointObject.transform;
                }
            }

            if (finishCenterPoint == null)
            {
                GameObject centerObject = GameObject.Find("FinishCenterPoint");
                if (centerObject != null)
                {
                    finishCenterPoint = centerObject.transform;
                }
            }
        }

        private void StartCameraOrbit()
        {
            StopCameraOrbit();
            ResolveFinishCameraReferences();

            if (finishCamera == null || finishCameraPoint == null || finishCenterPoint == null)
            {
                Debug.LogWarning(
                    "FinishUI cannot start the finish camera orbit because its camera or finish points are missing.",
                    this);
                return;
            }

            Vector3 offset = finishCameraPoint.position - finishCenterPoint.position;
            if (offset.sqrMagnitude <= Mathf.Epsilon)
            {
                Debug.LogWarning(
                    "FinishUI cannot start the finish camera orbit because FinishCameraPoint overlaps FinishCenterPoint.",
                    this);
                return;
            }

            finishCamera.transform.position = finishCameraPoint.position;
            AimCameraAtFinishCenter(finishCenterPoint.up);
            cameraOrbitCoroutine = StartCoroutine(OrbitFinishCamera(offset, finishCenterPoint.up));
        }

        private IEnumerator OrbitFinishCamera(Vector3 offset, Vector3 orbitAxis)
        {
            float orbitSpeed = Mathf.Max(0.1f, finishCameraOrbitSpeed);
            while (true)
            {
                float angle = orbitSpeed * Time.deltaTime;
                offset = Quaternion.AngleAxis(angle, orbitAxis) * offset;
                finishCamera.transform.position = finishCenterPoint.position + offset;
                AimCameraAtFinishCenter(orbitAxis);
                yield return null;
            }
        }

        private void AimCameraAtFinishCenter(Vector3 orbitAxis)
        {
            Vector3 directionToCenter = finishCenterPoint.position - finishCamera.transform.position;
            Quaternion centeredRotation = Quaternion.LookRotation(directionToCenter, orbitAxis);
            Vector3 right = centeredRotation * Vector3.right;
            float aimOffset = Mathf.Clamp(finishCameraRightAimOffsetDegrees, 0f, 30f);
            float rightOffset = directionToCenter.magnitude *
                                Mathf.Tan(aimOffset * Mathf.Deg2Rad);
            Vector3 shiftedAimPoint = finishCenterPoint.position + right * rightOffset;
            finishCamera.transform.LookAt(shiftedAimPoint, orbitAxis);
        }

        private void StopCameraOrbit()
        {
            if (cameraOrbitCoroutine == null)
            {
                return;
            }

            StopCoroutine(cameraOrbitCoroutine);
            cameraOrbitCoroutine = null;
        }
    }
}