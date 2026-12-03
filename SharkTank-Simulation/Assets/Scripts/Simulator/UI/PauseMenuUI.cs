using System;
using SharkTank.Simulator;
using UnityEngine;
using UnityEngine.UI;

namespace SharkTank.UI
{
    /// <summary>
    /// Controls the simulator pause menu and restores global pause state on exit.
    /// </summary>
    public sealed class PauseMenuUI : MonoBehaviour
    {
        [Header("Pause Menu")]
        [SerializeField] private CanvasGroup rootGroup;
        [SerializeField] private Button pauseButton;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private BGMManager bgmManager;

        private float previousTimeScale = 1f;
        private bool hasSavedPauseState;
        private bool isPaused;
        private bool pauseButtonAvailable;
        private bool transitionPending;

        public event Action OnRestartRequested;
        public event Action OnQuitRequested;

        private void Awake()
        {
            if (rootGroup == null)
            {
                rootGroup = GetComponent<CanvasGroup>();
            }

            if (bgmManager == null)
            {
                bgmManager = FindAnyObjectByType<BGMManager>();
            }

            if (bgmManager == null)
            {
                Debug.LogWarning("PauseMenuUI could not find a BGMManager; background music will not be lowered while paused.", this);
            }

            SetMenuVisible(false);
            UpdatePauseButtonVisibility();
        }

        private void OnEnable()
        {
            if (pauseButton != null)
            {
                pauseButton.onClick.AddListener(OpenPauseMenu);
            }

            if (continueButton != null)
            {
                continueButton.onClick.AddListener(Resume);
            }

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(HandleRestartPressed);
            }

            if (quitButton != null)
            {
                quitButton.onClick.AddListener(HandleQuitPressed);
            }

            UpdatePauseButtonVisibility();
        }

        private void OnDisable()
        {
            if (pauseButton != null)
            {
                pauseButton.onClick.RemoveListener(OpenPauseMenu);
            }

            if (continueButton != null)
            {
                continueButton.onClick.RemoveListener(Resume);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveListener(HandleRestartPressed);
            }

            if (quitButton != null)
            {
                quitButton.onClick.RemoveListener(HandleQuitPressed);
            }

            RestorePauseState();
            transitionPending = false;
            SetMenuVisible(false);
            if (pauseButton != null)
            {
                pauseButton.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (!Input.GetKeyDown(KeyCode.Escape) || transitionPending)
            {
                return;
            }

            if (isPaused)
            {
                Resume();
            }
            else if (pauseButtonAvailable)
            {
                OpenPauseMenu();
            }
        }

        private void OpenPauseMenu()
        {
            if (isPaused || !pauseButtonAvailable)
            {
                return;
            }

            if (rootGroup == null)
            {
                Debug.LogError("PauseMenuUI cannot open because its CanvasGroup reference is missing.", this);
                return;
            }

            previousTimeScale = Time.timeScale;
            hasSavedPauseState = true;
            isPaused = true;
            Time.timeScale = 0f;
            if (bgmManager != null)
            {
                bgmManager.SetPauseMenuOpen(true);
            }

            SetMenuVisible(true);
            UpdatePauseButtonVisibility();
        }

        private void Resume()
        {
            if (!isPaused || transitionPending)
            {
                return;
            }

            RestorePauseState();
            SetMenuVisible(false);
            UpdatePauseButtonVisibility();
        }

        public void SetPauseButtonAvailable(bool isAvailable)
        {
            pauseButtonAvailable = isAvailable;
            UpdatePauseButtonVisibility();
        }

        private void HandleRestartPressed()
        {
            RequestTransition(OnRestartRequested, "restart");
        }

        private void HandleQuitPressed()
        {
            RequestTransition(OnQuitRequested, "quit");
        }

        private void RequestTransition(Action callback, string action)
        {
            if (!isPaused || transitionPending)
            {
                return;
            }

            if (callback == null)
            {
                Debug.LogError("PauseMenuUI cannot " + action + " because no handler is registered.", this);
                return;
            }

            transitionPending = true;
            SetMenuButtonsInteractable(false);
            callback.Invoke();
        }

        /// <summary>
        /// Restores time and audio before the simulator changes scenes.
        /// </summary>
        public void CompleteSceneTransition()
        {
            transitionPending = false;
            pauseButtonAvailable = false;
            RestorePauseState();
            SetMenuVisible(false);
            if (pauseButton != null)
            {
                pauseButton.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Re-enables the menu controls after a requested transition fails.
        /// </summary>
        public void CancelPendingTransition()
        {
            transitionPending = false;
            SetMenuButtonsInteractable(true);
        }

        private void SetMenuVisible(bool isVisible)
        {
            if (rootGroup == null)
            {
                return;
            }

            rootGroup.alpha = isVisible ? 1f : 0f;
            rootGroup.interactable = isVisible;
            rootGroup.blocksRaycasts = isVisible;
        }

        private void UpdatePauseButtonVisibility()
        {
            if (pauseButton != null)
            {
                pauseButton.gameObject.SetActive(pauseButtonAvailable && !isPaused);
            }
        }

        private void SetMenuButtonsInteractable(bool isInteractable)
        {
            if (continueButton != null)
            {
                continueButton.interactable = isInteractable;
            }

            if (restartButton != null)
            {
                restartButton.interactable = isInteractable;
            }

            if (quitButton != null)
            {
                quitButton.interactable = isInteractable;
            }
        }

        private void RestorePauseState()
        {
            if (!hasSavedPauseState)
            {
                return;
            }

            Time.timeScale = previousTimeScale;
            if (bgmManager != null)
            {
                bgmManager.SetPauseMenuOpen(false);
            }

            hasSavedPauseState = false;
            isPaused = false;
        }
    }
}
