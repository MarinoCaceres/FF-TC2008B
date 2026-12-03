using System;
using SharkTank.Simulator;
using UnityEngine;
using UnityEngine.UI;

namespace SharkTank.UI
{
    /// <summary>
    /// Controls the simulator pause menu and restores global pause state on exit.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class PauseMenuUI : MonoBehaviour
    {
        [Header("Pause Menu")]
        [SerializeField] private CanvasGroup rootGroup;
        [SerializeField] private Button pauseButton;
        [SerializeField] private Button continueButton;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private BGMManager bgmManager;
        [SerializeField] private SFXManager sfxManager;
        [SerializeField] private UserInputScreen userInputScreen;

        private float previousTimeScale = 1f;
        private bool hasSavedPauseState;
        private bool isPaused;
        private bool pauseButtonAvailable;
        private bool transitionPending;

        public event Action OnRestartRequested;
        public event Action OnQuitRequested;

        public bool IsPauseButtonAvailable => pauseButtonAvailable;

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

            if (sfxManager == null)
            {
                sfxManager = FindAnyObjectByType<SFXManager>();
            }

            if (sfxManager == null)
            {
                Debug.LogWarning("PauseMenuUI could not find an SFXManager; judge voice sounds will not pause with the menu.", this);
            }

            if (userInputScreen == null)
            {
                userInputScreen = FindAnyObjectByType<UserInputScreen>();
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

            userInputScreen?.PreserveInputForPause();
            previousTimeScale = Time.timeScale;
            hasSavedPauseState = true;
            isPaused = true;
            Time.timeScale = 0f;
            if (bgmManager != null)
            {
                bgmManager.SetPauseMenuOpen(true);
            }

            sfxManager?.SetJudgeSpeechPaused(true);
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
            userInputScreen?.RestoreInputAfterPause();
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

            sfxManager?.SetJudgeSpeechPaused(false);
            hasSavedPauseState = false;
            isPaused = false;
        }
    }
}
