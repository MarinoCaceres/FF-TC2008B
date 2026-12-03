using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using SharkTank.UI;

namespace SharkTank.Simulator
{
    /// <summary>
    /// Coordinates the simulation intro, player input, and judge feedback flow.
    /// </summary>
    public sealed class SimulatorController : MonoBehaviour
    {
        private enum TestStage
        {
            Idle,
            Intro,
            PitchInput,
            PitchFeedback,
            ScriptedQuestionOfferTest,
            DecisionRound,
            JudgeResponseRound,
            OfferDecision,
            AnswerInput,
            Summary,
            Complete
        }

        [Header("Scene references")]
        [Tooltip("Existing screen used for player pitch and answer input.")]
        [SerializeField] private UserInputScreen userInputScreen;
        [Tooltip("Pause menu available during simulator gameplay.")]
        [SerializeField] private PauseMenuUI pauseMenuUI;
        [Tooltip("Existing judge feedback sequence.")]
        [SerializeField] private JudgeFeedbackSequence judgeFeedbackSequence;
        [Tooltip("Manages the background music for player and judge turns.")]
        [SerializeField] private BGMManager bgmManager;
        [Tooltip("Manages the sound effect played while the player platform rises.")]
        [SerializeField] private SFXManager sfxManager;
        [Tooltip("Top-down camera pose shown while the player platform rises.")]
        [SerializeField] private Transform topDownCameraPose;
        [Tooltip("Camera pose used for the player's input turn.")]
        [SerializeField] private Transform playerCameraPose;
        [Tooltip("Platform the player stands on.")]
        [SerializeField] private Transform playerPlatform;
        [Tooltip("Distance the platform starts below its final position, in world units.")]
        [Min(0.1f)]
        [SerializeField] private float platformRiseDistance = 20f;
        [Tooltip("Duration of the platform rise, in seconds.")]
        [Min(0.1f)]
        [SerializeField] private float platformRiseDuration = 3f;

        [Header("Agent API")]
        [SerializeField] private string apiBaseUrl = "https://ff.901290.xyz";
        [Min(1)]
        [SerializeField] private int apiTimeoutSeconds = 45;
        [Tooltip("Writes API request metadata and raw round responses to the Unity Console.")]
        [SerializeField] private bool logApiTraffic = true;
        [Tooltip("Maximum number of answered questions allowed per judge before requiring an offer or exit.")]
        [Min(1)]
        [SerializeField] private int maxQuestionRounds = 3;
        [Tooltip("Fallback profiles used only when GameManager customization is unavailable.")]
        [SerializeField]
        private SharkTankApiClient.SharkSetup[] agentProfiles =
        {
            new SharkTankApiClient.SharkSetup { name = "Master Shark", modifier1 = 3, modifier2 = 3 },
            new SharkTankApiClient.SharkSetup { name = "Don Capital", modifier1 = 3, modifier2 = 3 },
            new SharkTankApiClient.SharkSetup { name = "Dr. Sabor", modifier1 = 3, modifier2 = 3 }
        };
        [Tooltip("Existing dialogue UI used to present the API's final evaluation.")]
        [SerializeField] private JudgeSpeechUI sessionSummaryUI;
        [Header("Offer and finish screens")]
        [Tooltip("Screen where the player accepts or declines each judge's offer.")]
        [SerializeField] private OfferUI offerUI;
        [Tooltip("Final screen with the stats and the END button.")]
        [SerializeField] private FinishUI finishUI;

        private TestStage currentStage;
        private TestStage questionReturnStage;
        private Coroutine introCoroutine;
        private Coroutine responseCoroutine;
        private string currentQuestionJudgeName;
        private string currentQuestionText;
        private string currentQuestionHint;
        private int decisionRoundIndex;
        private int currentQuestionJudgeIndex = -1;
        [Tooltip("Use only Judge 1's API profile; Judges 2 and 3 use hardcoded test feedback.")]
        [SerializeField] private bool useSingleAgentTestMode;
        private bool scriptedQuestionsOfferTestMode;
        private SharkTankApiClient.SharkResponse scriptedAgentInitialResponse;
        private readonly List<string> scriptedQuestionAnswers = new List<string>();
        private readonly List<string> pendingQuestionAnswers = new List<string>();
        private readonly int[] questionRoundsCompletedByJudge = new int[3];
        private readonly List<KeyValuePair<string, string>> collectedOffers =
            new List<KeyValuePair<string, string>>();
        private string acceptedJudge;
        private string acceptedOfferText;
        private bool offerDecided;
        private bool offerAccepted;
        private bool finishEndPressed;
        private bool finishRestartPressed;
        private bool finishFlowTestMode;
        private string apiSessionId;
        private SharkTankApiClient.SharkSetup[] activeAgentProfiles;
        private bool[] apiJudgesDecided;
        private SharkTankApiClient apiClient;
        private bool playerFeedbackCameraPositioned;
        private bool apiWaitActive;
        private bool pauseButtonAvailableBeforeApiWait;
        private Vector3 platformFinalPosition;
        private bool hasCapturedPlatformFinalPosition;

        private void Awake()
        {
            if (bgmManager == null)
            {
                bgmManager = GetComponent<BGMManager>();
            }

            if (bgmManager == null)
            {
                Debug.LogWarning("SimulatorController is missing its BGMManager reference.", this);
            }

            if (pauseMenuUI == null)
            {
                pauseMenuUI = FindAnyObjectByType<PauseMenuUI>();
            }

            if (pauseMenuUI == null)
            {
                Debug.LogWarning("SimulatorController is missing its PauseMenuUI reference.", this);
            }

            if (sfxManager == null)
            {
                sfxManager = GetComponent<SFXManager>();
            }

            apiClient = new SharkTankApiClient(apiBaseUrl, apiTimeoutSeconds, logApiTraffic);
            apiJudgesDecided = new bool[3];
            maxQuestionRounds = Mathf.Max(1, maxQuestionRounds);
            if (sessionSummaryUI == null && judgeFeedbackSequence != null)
            {
                sessionSummaryUI = judgeFeedbackSequence.SpeechUI;
            }

            if (playerPlatform != null)
            {
                platformFinalPosition = playerPlatform.position;
                hasCapturedPlatformFinalPosition = true;
                PositionPlatformAtIntroStart();
            }

            if (userInputScreen != null && topDownCameraPose != null)
            {
                userInputScreen.CutCameraToPose(topDownCameraPose);
            }
        }

        private void Start()
        {
            BeginSimulatorFlow();
        }

        private void OnEnable()
        {
            if (userInputScreen != null)
            {
                userInputScreen.OnSubmitted -= HandleResponseSubmitted;
                userInputScreen.OnSubmitted += HandleResponseSubmitted;
            }

            if (pauseMenuUI != null)
            {
                pauseMenuUI.OnRestartRequested -= HandlePauseRestartRequested;
                pauseMenuUI.OnRestartRequested += HandlePauseRestartRequested;
                pauseMenuUI.OnQuitRequested -= HandlePauseQuitRequested;
                pauseMenuUI.OnQuitRequested += HandlePauseQuitRequested;
            }

            if (judgeFeedbackSequence != null)
            {
                judgeFeedbackSequence.OnFeedbackFinished -= HandleFeedbackFinished;
                judgeFeedbackSequence.OnFeedbackFinished += HandleFeedbackFinished;
                judgeFeedbackSequence.OnJudgeQuestionAsked -= HandleJudgeQuestionAsked;
                judgeFeedbackSequence.OnJudgeQuestionAsked += HandleJudgeQuestionAsked;
                judgeFeedbackSequence.OnJudgeSpeakingStarted -= HandleJudgeSpeakingStarted;
                judgeFeedbackSequence.OnJudgeSpeakingStarted += HandleJudgeSpeakingStarted;
            }

            if (offerUI != null)
            {
                offerUI.OnDecision -= HandleOfferDecision;
                offerUI.OnDecision += HandleOfferDecision;
            }

            if (finishUI != null)
            {
                finishUI.OnEndPressed -= HandleFinishEndPressed;
                finishUI.OnEndPressed += HandleFinishEndPressed;
                finishUI.OnRestartPressed -= HandleFinishRestartPressed;
                finishUI.OnRestartPressed += HandleFinishRestartPressed;
            }
        }

        private void OnDisable()
        {
            EndApiWait();

            if (userInputScreen != null)
            {
                userInputScreen.OnSubmitted -= HandleResponseSubmitted;
            }

            if (pauseMenuUI != null)
            {
                pauseMenuUI.OnRestartRequested -= HandlePauseRestartRequested;
                pauseMenuUI.OnQuitRequested -= HandlePauseQuitRequested;
            }

            if (judgeFeedbackSequence != null)
            {
                judgeFeedbackSequence.OnFeedbackFinished -= HandleFeedbackFinished;
                judgeFeedbackSequence.OnJudgeQuestionAsked -= HandleJudgeQuestionAsked;
                judgeFeedbackSequence.OnJudgeSpeakingStarted -= HandleJudgeSpeakingStarted;
            }

            if (offerUI != null)
            {
                offerUI.OnDecision -= HandleOfferDecision;
            }

            if (finishUI != null)
            {
                finishUI.OnEndPressed -= HandleFinishEndPressed;
                finishUI.OnRestartPressed -= HandleFinishRestartPressed;
            }

            if (responseCoroutine != null)
            {
                StopCoroutine(responseCoroutine);
                responseCoroutine = null;
                currentStage = TestStage.Idle;
            }

            if (introCoroutine != null)
            {
                StopCoroutine(introCoroutine);
                introCoroutine = null;
                sfxManager?.StopPlatformRiseSound();
                currentStage = TestStage.Idle;
            }
        }

        [ContextMenu("Test: Start Simulator Flow")]
        private void TestStartSimulatorFlow()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Start the scene in Play Mode before testing the simulator flow.", this);
                return;
            }

            BeginSimulatorFlow();
        }

        [ContextMenu("Test: Judge 1 API, Judges 2-3 Hardcoded")]
        private void TestSingleAgentMode()
        {
            if (!CanChangeAgentMode())
            {
                Debug.LogWarning("Change the agent test mode before a judge API session has been created.", this);
                return;
            }

            useSingleAgentTestMode = true;
            scriptedQuestionsOfferTestMode = false;
            Debug.Log(
                "Single-agent test enabled: only Judge 1 uses the API; Judges 2 and 3 use hardcoded feedback. The test ends after all three judges are in or out.",
                this);
        }

        [ContextMenu("Test: Hardcoded questions, one real offer")]
        private void TestScriptedQuestionsAndRealOffer()
        {
            if (!CanChangeAgentMode())
            {
                Debug.LogWarning("Enable the scripted offer test before submitting a pitch or starting a new session.", this);
                return;
            }

            bool shouldStartFlow = currentStage == TestStage.Idle || currentStage == TestStage.Complete;
            useSingleAgentTestMode = true;
            scriptedQuestionsOfferTestMode = true;
            Debug.Log(
                "Scripted offer test enabled: all judges ask hardcoded questions, then Judge 1 makes one real API offer while Judges 2 and 3 make hardcoded offers. The final API summary is requested after the offer decision.",
                this);

            if (shouldStartFlow)
            {
                BeginSimulatorFlow();
            }
        }

        [ContextMenu("Test: Use All Three API Agents")]
        private void TestAllAgentMode()
        {
            if (!CanChangeAgentMode())
            {
                Debug.LogWarning("Change the agent test mode before a judge API session has been created.", this);
                return;
            }

            useSingleAgentTestMode = false;
            scriptedQuestionsOfferTestMode = false;
            Debug.Log("All three judges will use the API.", this);
        }

        [ContextMenu("Test: Offer and Finish screens (no API)")]
        private void TestOfferAndFinishScreens()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Start the scene in Play Mode before testing the offer and finish screens.", this);
                return;
            }

            StartCoroutine(RunOfferAndFinishTest());
        }

        [ContextMenu("Test: Restart and End (no judge feedback or API)")]
        private void TestRestartAndEnd()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Start the scene in Play Mode before testing restart and end.", this);
                return;
            }

            if (finishUI == null || userInputScreen == null ||
                (currentStage != TestStage.Idle &&
                 currentStage != TestStage.PitchInput &&
                 currentStage != TestStage.Complete) ||
                !string.IsNullOrEmpty(apiSessionId) ||
                (judgeFeedbackSequence != null && judgeFeedbackSequence.IsPlaying))
            {
                Debug.LogWarning(
                    "Restart and End testing requires an idle simulator with Finish UI assigned and no active API session or judge feedback.",
                    this);
                return;
            }

            finishFlowTestMode = true;
            StartCoroutine(RunRestartAndEndTest());
        }

        private IEnumerator RunRestartAndEndTest()
        {
            if (currentStage == TestStage.PitchInput)
            {
                yield return userInputScreen.HideAndWait(false);
            }

            currentStage = TestStage.Complete;
            yield return ShowRestartAndEndTestFinish();
        }

        private IEnumerator ShowRestartAndEndTestFinish()
        {
            finishEndPressed = false;
            finishRestartPressed = false;
            bgmManager?.PlayFinishTrack();
            yield return ShowFinishStats(
                "Prueba de reinicio y salida.\n\nUsa REINICIAR para repetir esta prueba con el recorrido de cámara, o FIN para volver al menú.");
            yield return new WaitUntil(() => finishEndPressed || finishRestartPressed);
            bool restart = finishRestartPressed;
            yield return finishUI.Hide();

            if (restart)
            {
                ResetSessionProgress();
                BeginSimulatorFlow();
                yield break;
            }

            finishFlowTestMode = false;
            yield return ReturnToMenu();
        }

        private IEnumerator RunOfferAndFinishTest()
        {
            if (offerUI == null || finishUI == null)
            {
                Debug.LogWarning("Assign Offer UI and Finish UI before running this test.", this);
                yield break;
            }

            KeyValuePair<string, string>[] fakeOffers =
            {
                new KeyValuePair<string, string>("Master Shark", "Te ofrezco invertir $150,000 por el 10% de tu empresa."),
                new KeyValuePair<string, string>("Don Capital", "Te ofrezco invertir $200,000 por el 12% de tu empresa.")
            };

            string dealResult = "Rechazaste todas las ofertas.";
            foreach (KeyValuePair<string, string> offer in fakeOffers)
            {
                offerDecided = false;
                offerAccepted = false;
                yield return offerUI.ShowOffer(offer.Key, offer.Value);
                yield return new WaitUntil(() => offerDecided);
                yield return offerUI.Hide();

                if (offerAccepted)
                {
                    dealResult = "Trato cerrado con " + offer.Key + ":\n" + offer.Value;
                    break;
                }
            }

            finishEndPressed = false;
            finishRestartPressed = false;
            bgmManager?.PlayFinishTrack();
            yield return ShowFinishStats(
                "Coherencia: 8/10\nFormalidad: 7/10\nManejo de los tiburones: 9/10\nCalidad del pitch: 8/10\n\n" + dealResult);
            yield return new WaitUntil(() => finishEndPressed || finishRestartPressed);
            bool restart = finishRestartPressed;
            yield return finishUI.Hide();
            if (restart)
            {
                yield return RestartAfterFinish();
                yield break;
            }

            yield return ReturnToMenu();
            Debug.Log("Prueba de pantallas terminada.", this);
        }

        private IEnumerator ShowFinishStats(string stats)
        {
            pauseMenuUI?.SetPauseButtonAvailable(false);
            yield return finishUI.ShowStats(stats);
        }

        private bool CanChangeAgentMode()
        {
            return Application.isPlaying &&
                   string.IsNullOrEmpty(apiSessionId) &&
                   (currentStage == TestStage.Idle ||
                    currentStage == TestStage.Intro ||
                    currentStage == TestStage.PitchInput ||
                    currentStage == TestStage.Complete);
        }

        private void BeginSimulatorFlow()
        {
            if (currentStage != TestStage.Idle && currentStage != TestStage.Complete)
            {
                Debug.LogWarning("The simulator test flow is already in progress.", this);
                return;
            }

            if (!ValidateReferences())
            {
                return;
            }

            if (judgeFeedbackSequence.IsPlaying)
            {
                Debug.LogWarning("The judge feedback sequence is already playing; the simulator test cannot start.", this);
                return;
            }

            pauseMenuUI?.SetPauseButtonAvailable(false);
            PositionPlatformAtIntroStart();
            userInputScreen.CutCameraToPose(topDownCameraPose);
            currentStage = TestStage.Intro;
            introCoroutine = StartCoroutine(PlayIntroSequence());
        }

        private IEnumerator PlayIntroSequence()
        {
            sfxManager.StartPlatformRiseSound();

            Vector3 startPosition = platformFinalPosition + Vector3.down * platformRiseDistance;
            float elapsed = 0f;
            while (elapsed < platformRiseDuration)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / platformRiseDuration);
                playerPlatform.position = Vector3.Lerp(
                    startPosition,
                    platformFinalPosition,
                    Mathf.SmoothStep(0f, 1f, progress));
                yield return null;
            }

            playerPlatform.position = platformFinalPosition;
            sfxManager.StopPlatformRiseSound();

            yield return userInputScreen.MoveCameraToPose(playerCameraPose);

            if (finishFlowTestMode)
            {
                currentStage = TestStage.Complete;
                introCoroutine = null;
                yield return ShowRestartAndEndTestFinish();
                yield break;
            }

            bgmManager.PlayPlayerTrack();
            currentStage = TestStage.PitchInput;
            Debug.Log("Simulator started. Enter a pitch to begin.", this);
            userInputScreen.Show(
                "Presenta tu pitch ante los jueces.",
                "Escribe tu pitch aquí...",
                questionHint: UserInputScreen.PitchHelpHint);
            pauseMenuUI?.SetPauseButtonAvailable(true);
            introCoroutine = null;
        }

        private void PositionPlatformAtIntroStart()
        {
            if (playerPlatform != null && hasCapturedPlatformFinalPosition)
            {
                playerPlatform.position = platformFinalPosition + Vector3.down * platformRiseDistance;
            }
        }

        private void HandleResponseSubmitted(string response)
        {
            if (currentStage == TestStage.AnswerInput)
            {
                if (!judgeFeedbackSequence.IsWaitingForQuestionResponse)
                {
                    Debug.LogWarning("The response was not processed because no judge question is awaiting an answer.", this);
                    return;
                }

                bgmManager?.PlayJudgeTrack();
                userInputScreen.SetInteractable(false);
                responseCoroutine = StartCoroutine(HideQuestionAndContinue(response));
                return;
            }

            if (currentStage != TestStage.PitchInput)
            {
                return;
            }

            if (judgeFeedbackSequence.IsPlaying)
            {
                Debug.LogWarning("The response was not processed because judge feedback is already playing.", this);
                return;
            }

            bgmManager?.PlayJudgeTrack();
            currentStage = TestStage.PitchFeedback;
            userInputScreen.SetInteractable(false);
            responseCoroutine = StartCoroutine(
                scriptedQuestionsOfferTestMode
                    ? HideInputAndStartScriptedOfferTest(response)
                    : HideInputAndPlayFeedback(response));
        }

        private IEnumerator HideQuestionAndContinue(string response)
        {
            yield return userInputScreen.HideAndWait(false);

            if (scriptedQuestionsOfferTestMode &&
                questionReturnStage == TestStage.ScriptedQuestionOfferTest)
            {
                scriptedQuestionAnswers.Add(
                    currentQuestionJudgeName + ": " + currentQuestionText + "\nRespuesta: " + response);
                userInputScreen.ClearQuestionJudgeCamera();
                currentStage = questionReturnStage;

                if (scriptedQuestionAnswers.Count >= 3)
                {
                    userInputScreen.ShowStatus("Los tiburones están decidiendo si harán una oferta.");
                }

                judgeFeedbackSequence.CompleteQuestionResponse();
                responseCoroutine = null;
                yield break;
            }

            if (currentQuestionJudgeIndex < 0 ||
                currentQuestionJudgeIndex >= questionRoundsCompletedByJudge.Length)
            {
                Debug.LogError(
                    "Could not apply the question limit because the active judge index is invalid: " +
                    currentQuestionJudgeIndex + ".",
                    this);
            }
            else
            {
                questionRoundsCompletedByJudge[currentQuestionJudgeIndex]++;
            }

            pendingQuestionAnswers.Add(
                "Respuesta a (" + currentQuestionJudgeName + ")\n" + response);
            Debug.Log(
                "Saved the answer for " + currentQuestionJudgeName +
                "; it will be sent with the other judge answers after CONTINUAR.",
                this);
            userInputScreen.ClearQuestionJudgeCamera();
            currentQuestionJudgeIndex = -1;
            currentStage = questionReturnStage;
            judgeFeedbackSequence.CompleteQuestionResponse();
            responseCoroutine = null;
        }

        private IEnumerator HideInputAndStartScriptedOfferTest(string pitch)
        {
            yield return userInputScreen.HideAndWait(false);
            ShowApiWait("Registrando tu pitch con los tiburones...");

            SharkTankApiClient.SharkSetup[] profiles = BuildProfilesFromCustomization();
            SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput> sessionResult =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput>();
            yield return apiClient.CreateSession(new[] { profiles[0] }, sessionResult);
            if (!sessionResult.Succeeded)
            {
                Debug.LogError("Could not create the single-agent offer test session: " + sessionResult.Error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            activeAgentProfiles = new[] { profiles[0] };
            apiSessionId = sessionResult.Value.session_id;
            scriptedAgentInitialResponse = null;
            scriptedQuestionAnswers.Clear();
            pendingQuestionAnswers.Clear();
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
            Array.Clear(questionRoundsCompletedByJudge, 0, questionRoundsCompletedByJudge.Length);

            ShowApiWait("Registrando tu pitch con los tiburones...");

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> pitchResult =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(
                apiSessionId,
                "Pitch inicial del emprendedor:\n" + pitch +
                "\n\nInicia la conversación haciendo preguntas si necesitas aclaraciones. No tomes todavía la decisión final.",
                pitchResult);
            EndApiWait();
            if (!pitchResult.Succeeded)
            {
                FailScriptedOfferTest("Could not send the initial pitch to the offer-test agent: " + pitchResult.Error);
                yield break;
            }

            if (pitchResult.Value == null ||
                pitchResult.Value.responses == null ||
                pitchResult.Value.responses.Length != 1 ||
                pitchResult.Value.responses[0] == null ||
                !string.Equals(
                    pitchResult.Value.responses[0].shark,
                    profiles[0].name,
                    StringComparison.OrdinalIgnoreCase))
            {
                FailScriptedOfferTest("The initial pitch did not receive exactly one response from the configured agent.");
                yield break;
            }

            scriptedAgentInitialResponse = pitchResult.Value.responses[0];
            yield return userInputScreen.HideAndWait(false);
            currentStage = TestStage.ScriptedQuestionOfferTest;

            JudgeFeedbackData[] scriptedQuestions = CreateScriptedQuestionFeedback(profiles);
            if (!judgeFeedbackSequence.Play(scriptedQuestions, true, false, true, true))
            {
                FailScriptedOfferTest("The scripted questions could not be presented.");
                yield break;
            }

            responseCoroutine = null;
        }

        private IEnumerator HideInputAndPlayFeedback(string response)
        {
            yield return userInputScreen.HideAndWait(false);
            ShowApiWait("Registrando tu pitch con los tiburones...");
            playerFeedbackCameraPositioned = false;

            SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput> sessionResult =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput>();
            SharkTankApiClient.SharkSetup[] configuredProfiles = BuildProfilesFromCustomization();
            SharkTankApiClient.SharkSetup[] selectedProfiles =
                useSingleAgentTestMode ? new[] { configuredProfiles[0] } : configuredProfiles;
            Debug.Log(
                useSingleAgentTestMode
                    ? "Creating API session with exactly 1 agent: " + configuredProfiles[0].name + ". Judges 2 and 3 use hardcoded feedback."
                    : "Creating API session with all 3 configured agents.",
                this);
            yield return apiClient.CreateSession(
                selectedProfiles,
                sessionResult);
            if (!sessionResult.Succeeded)
            {
                Debug.LogError("Could not create the judge API session: " + sessionResult.Error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            activeAgentProfiles = selectedProfiles;
            apiSessionId = sessionResult.Value.session_id;
            currentQuestionJudgeIndex = -1;
            decisionRoundIndex = 0;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
            Array.Clear(questionRoundsCompletedByJudge, 0, questionRoundsCompletedByJudge.Length);
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            pendingQuestionAnswers.Clear();

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(apiSessionId, response, result);
            EndApiWait();
            if (!result.Succeeded)
            {
                Debug.LogError("Could not send the pitch to the judge API: " + result.Error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            if (!TryBuildFeedback(result.Value, out JudgeFeedbackData[] feedback, out string error))
            {
                Debug.LogError("The judge API returned unusable pitch feedback: " + error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            yield return userInputScreen.HideAndWait(false);
            if (!judgeFeedbackSequence.Play(feedback, true, true))
            {
                FailApiFlow("Pitch feedback could not start.");
                yield break;
            }

            responseCoroutine = null;
            Debug.Log("Pitch enviado a los agentes.", this);
        }

        /// <summary>
        /// Builds API profiles from GameManager customization, using Inspector profiles only as a fallback.
        /// </summary>
        private SharkTankApiClient.SharkSetup[] BuildProfilesFromCustomization()
        {
            GameManager gm = GameManager.Instance;
            if (gm == null && (agentProfiles == null || agentProfiles.Length != GameManager.JudgeCount))
            {
                throw new InvalidOperationException(
                    "Judge API profiles cannot be built because GameManager and valid fallback profiles are unavailable.");
            }

            SharkTankApiClient.SharkSetup[] profiles =
                new SharkTankApiClient.SharkSetup[GameManager.JudgeCount];
            for (int i = 0; i < GameManager.JudgeCount; i++)
            {
                SharkTankApiClient.SharkSetup fallbackProfile = gm == null ? agentProfiles[i] : null;
                profiles[i] = new SharkTankApiClient.SharkSetup
                {
                    name = gm != null ? gm.GetJudgeName(i) : fallbackProfile.name,
                    modifier1 = gm != null ? gm.GetJudgeValue(i, 0) : fallbackProfile.modifier1,
                    modifier2 = gm != null ? gm.GetJudgeValue(i, 1) : fallbackProfile.modifier2
                };
            }

            return profiles;
        }

        private void HandleFeedbackFinished()
        {
            switch (currentStage)
            {
                case TestStage.PitchFeedback:
                    if (pendingQuestionAnswers.Count == 0 && judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                        break;
                    }

                    currentStage = TestStage.DecisionRound;
                    decisionRoundIndex = 0;
                    Debug.Log("La ronda del pitch terminó. Continuando con las respuestas de los agentes.", this);
                    StartJudgeResponseRound();
                    break;

                case TestStage.ScriptedQuestionOfferTest:
                    StartScriptedTestOfferRequest();
                    break;

                case TestStage.DecisionRound:
                    if (pendingQuestionAnswers.Count == 0 && judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                    }
                    else
                    {
                        decisionRoundIndex++;
                        StartJudgeResponseRound();
                    }
                    break;

                case TestStage.JudgeResponseRound:
                    if (pendingQuestionAnswers.Count == 0 && judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                    }
                    else
                    {
                        decisionRoundIndex++;
                        StartJudgeResponseRound();
                    }
                    break;

                default:
                    break;
            }
        }

        private void HandleJudgeQuestionAsked(int judgeIndex, string judgeName, string question, string hint)
        {
            if (currentStage != TestStage.PitchFeedback &&
                currentStage != TestStage.DecisionRound &&
                currentStage != TestStage.JudgeResponseRound &&
                currentStage != TestStage.ScriptedQuestionOfferTest)
            {
                Debug.LogWarning("SimulatorController received a judge question outside a judge feedback round.", this);
                return;
            }

            questionReturnStage = currentStage;
            currentStage = TestStage.AnswerInput;
            currentQuestionJudgeIndex = judgeIndex;
            currentQuestionJudgeName = judgeName;
            currentQuestionText = question;
            currentQuestionHint = hint;
            bgmManager?.PlayPlayerTrack();
            userInputScreen.SetQuestionJudgeCamera(judgeIndex);
            string responsePrompt = question.IndexOf('?') < question.LastIndexOf('?')
                ? "Responde todas las dudas del juez: "
                : "Responde la duda del juez: ";
            userInputScreen.Show(
                responsePrompt + judgeName,
                "Escribe tu respuesta aquí...",
                question,
                hint);
        }

        private void HandleJudgeSpeakingStarted(int judgeIndex)
        {
            bgmManager?.PlayJudgeTrack();
        }

        private void StartScriptedTestOfferRequest()
        {
            if (string.IsNullOrEmpty(apiSessionId))
            {
                FailScriptedOfferTest("The scripted offer test cannot continue because its API session is missing.");
                return;
            }

            currentStage = TestStage.JudgeResponseRound;
            responseCoroutine = StartCoroutine(RequestScriptedTestOffer());
        }

        private IEnumerator RequestScriptedTestOffer()
        {
            SharkTankApiClient.SharkSetup[] profiles = BuildProfilesFromCustomization();
            SharkTankApiClient.SharkResponse response = scriptedAgentInitialResponse;
            if (response == null)
            {
                FailScriptedOfferTest("The offer-test agent did not respond to the initial pitch.");
                yield break;
            }

            if (string.Equals(response.type?.Trim(), "question", StringComparison.OrdinalIgnoreCase))
            {
                ShowApiWait("Los tiburones están preparando sus propuestas...");

                StringBuilder prompt = new StringBuilder();
                prompt.AppendLine("Respuestas del emprendedor a las preguntas hardcodeadas:");
                foreach (string answer in scriptedQuestionAnswers)
                {
                    prompt.AppendLine(answer);
                }

                prompt.AppendLine();
                prompt.AppendLine(
                    "El pitch ya fue presentado y las preguntas de esta prueba ya fueron respondidas. " +
                    "Toma tu decisión final sin hacer más preguntas. Haz una oferta concreta y responde con type 'in'; " +
                    "content debe incluir únicamente el monto, la moneda y el porcentaje ofrecidos, sin resumen ni justificación.");

                SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                    new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
                yield return apiClient.SendMessage(apiSessionId, prompt.ToString(), result);
                EndApiWait();
                if (!result.Succeeded)
                {
                    FailScriptedOfferTest("Could not request the real test offer: " + result.Error);
                    yield break;
                }

                SharkTankApiClient.RoundOutput round = result.Value;
                if (round == null || round.responses == null || round.responses.Length != 1)
                {
                    int responseCount = round == null || round.responses == null ? 0 : round.responses.Length;
                    FailScriptedOfferTest(
                        "The single-agent offer test expected exactly one API response but received " +
                        responseCount + ".");
                    yield break;
                }

                response = round.responses[0];
            }

            if (response == null)
            {
                FailScriptedOfferTest("The API returned a null response for the single-agent offer test.");
                yield break;
            }

            if (!string.Equals(response.shark, profiles[0].name, StringComparison.OrdinalIgnoreCase))
            {
                FailScriptedOfferTest(
                    "The offer response was for '" + response.shark +
                    "', but the test expected '" + profiles[0].name + "'.");
                yield break;
            }

            string responseType = response.type?.Trim().ToLowerInvariant();
            if (responseType != "in" && responseType != "out")
            {
                FailScriptedOfferTest(
                    "The API agent returned unsupported type '" + response.type +
                    "' instead of 'in' or 'out'.");
                yield break;
            }

            bool agentIsOut = responseType == "out";
            if (!agentIsOut && string.IsNullOrWhiteSpace(response.content))
            {
                FailScriptedOfferTest("The API agent returned type 'in' with empty offer content.");
                yield break;
            }
            string outSpeech = agentIsOut
                ? (string.IsNullOrWhiteSpace(response.content)
                    ? "Estoy fuera; no haré una oferta."
                    : response.content)
                : null;

            yield return userInputScreen.HideAndWait(false);
            collectedOffers.Clear();
            JudgeFeedbackData[] feedback =
            {
                agentIsOut
                    ? new JudgeFeedbackData(
                        profiles[0].name,
                        Mathf.Clamp(response.attitude, -3, 3),
                        null,
                        null,
                        isOut: true,
                        outText: outSpeech,
                        hint: response.hint,
                        isApiResponse: true,
                        speechSegments: SplitApiSpeech(outSpeech))
                    : new JudgeFeedbackData(
                        profiles[0].name,
                        Mathf.Clamp(response.attitude, -3, 3),
                        null,
                        null,
                        offerText: response.content,
                        hint: response.hint,
                        isApiResponse: true,
                        speechSegments: SplitApiSpeech(response.content)),
                new JudgeFeedbackData(
                    profiles[1].name,
                    1,
                    "La propuesta tiene potencial y el plan de crecimiento es claro.",
                    string.Empty,
                    offerText: "Te ofrezco invertir $150,000 por el 10% de tu empresa."),
                new JudgeFeedbackData(
                    profiles[2].name,
                    1,
                    "El producto puede crecer con una buena estrategia comercial.",
                    string.Empty,
                    offerText: "Te ofrezco invertir $200,000 por el 12% de tu empresa.")
            };

            apiJudgesDecided[0] = true;
            foreach (JudgeFeedbackData judgeFeedback in feedback)
            {
                if (string.IsNullOrWhiteSpace(judgeFeedback.offerText))
                {
                    continue;
                }

                collectedOffers.Add(
                    new KeyValuePair<string, string>(
                        judgeFeedback.judgeName,
                        ExtractOfferTerms(judgeFeedback.offerText)));
            }

            if (!judgeFeedbackSequence.Play(
                    feedback,
                    false,
                    true,
                    skipReturnToUserAfterOverview: true))
            {
                FailScriptedOfferTest("The real and hardcoded test offers could not be presented.");
                yield break;
            }

            responseCoroutine = null;
        }

        private bool TryBuildFeedback(
            SharkTankApiClient.RoundOutput round,
            out JudgeFeedbackData[] feedback,
            out string error)
        {
            feedback = null;
            error = null;
            if (round == null)
            {
                error = "The response could not be parsed.";
                return false;
            }

            if (activeAgentProfiles == null ||
                activeAgentProfiles.Length != (useSingleAgentTestMode ? 1 : 3))
            {
                error = "The active API agent profiles are unavailable or invalid.";
                return false;
            }

            bool[] updatedJudgeDecisions = (bool[])apiJudgesDecided.Clone();
            List<KeyValuePair<string, string>> newOffers =
                new List<KeyValuePair<string, string>>();
            HashSet<string> configuredNames =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SharkTankApiClient.SharkSetup profile in activeAgentProfiles)
            {
                configuredNames.Add(profile.name);
            }

            Dictionary<string, SharkTankApiClient.SharkResponse> responsesByName =
                new Dictionary<string, SharkTankApiClient.SharkResponse>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> invalidResponseNames =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SharkTankApiClient.SharkResponse[] responses =
                round.responses ?? new SharkTankApiClient.SharkResponse[0];
            if (round.responses == null)
            {
                Debug.LogWarning(
                    "The judge API returned a null responses list; active judges will use the fail-safe exit.",
                    this);
            }

            foreach (SharkTankApiClient.SharkResponse response in responses)
            {
                if (response == null || string.IsNullOrWhiteSpace(response.shark))
                {
                    Debug.LogWarning(
                        "The judge API returned a response without a shark name; unmatched judges will use the fail-safe exit.",
                        this);
                    continue;
                }

                if (!configuredNames.Contains(response.shark))
                {
                    Debug.LogWarning("Ignoring an API response from unconfigured judge " + response.shark + ".", this);
                    continue;
                }

                if (invalidResponseNames.Contains(response.shark))
                {
                    continue;
                }

                if (responsesByName.ContainsKey(response.shark))
                {
                    responsesByName.Remove(response.shark);
                    invalidResponseNames.Add(response.shark);
                    Debug.LogWarning(
                        "The judge API returned duplicate responses for " + response.shark +
                        "; that judge will use the fail-safe exit.",
                        this);
                    continue;
                }

                responsesByName.Add(response.shark, response);
            }

            if (round.statuses == null)
            {
                string statusError = string.IsNullOrWhiteSpace(round.statusesError)
                    ? "The response did not contain a valid statuses object."
                    : round.statusesError;
                Debug.LogWarning(
                    statusError + " Valid response types will be used for this round.",
                    this);
            }

            JudgeFeedbackData[] combinedFeedback = useSingleAgentTestMode
                ? CreateTestFeedback(currentStage == TestStage.PitchFeedback, decisionRoundIndex)
                : new JudgeFeedbackData[3];

            for (int judgeIndex = 0; judgeIndex < 3; judgeIndex++)
            {
                if (useSingleAgentTestMode && judgeIndex > 0)
                {
                    continue;
                }

                string sharkName = activeAgentProfiles[judgeIndex].name;
                if (judgeFeedbackSequence.HasJudgeAlreadyPresentedDecision(judgeIndex))
                {
                    if (responsesByName.ContainsKey(sharkName) || invalidResponseNames.Contains(sharkName))
                    {
                        Debug.LogWarning(
                            "Ignoring a later API response from judge " + sharkName +
                            " because their decision was already presented to the player.",
                            this);
                    }

                    updatedJudgeDecisions[judgeIndex] = true;
                    combinedFeedback[judgeIndex] = new JudgeFeedbackData(
                        sharkName,
                        0,
                        null,
                        null,
                        skipFeedback: true);
                    continue;
                }

                if (invalidResponseNames.Contains(sharkName))
                {
                    combinedFeedback[judgeIndex] = CreateJudgeFailSafeOut(sharkName, "duplicate responses");
                    updatedJudgeDecisions[judgeIndex] = true;
                    continue;
                }

                if (!responsesByName.TryGetValue(sharkName, out SharkTankApiClient.SharkResponse response))
                {
                    combinedFeedback[judgeIndex] = HasOutStatus(round, sharkName)
                        ? CreateJudgeOutWithoutResponse(sharkName)
                        : CreateJudgeFailSafeOut(sharkName, "missing response");
                    updatedJudgeDecisions[judgeIndex] = true;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(response.content))
                {
                    combinedFeedback[judgeIndex] = HasOutStatus(round, sharkName) ||
                                                   string.Equals(
                                                       response.type?.Trim(),
                                                       "out",
                                                       StringComparison.OrdinalIgnoreCase)
                        ? CreateJudgeOutWithoutResponse(sharkName)
                        : CreateJudgeFailSafeOut(sharkName, "empty response content");
                    updatedJudgeDecisions[judgeIndex] = true;
                    continue;
                }

                string responseType = response.type?.Trim().ToLowerInvariant();
                if (responseType != "out" && responseType != "question" && responseType != "in")
                {
                    combinedFeedback[judgeIndex] =
                        CreateJudgeFailSafeOut(sharkName, "unsupported response type '" + response.type + "'");
                    updatedJudgeDecisions[judgeIndex] = true;
                    continue;
                }

                string status = responseType;
                if (round.statuses != null)
                {
                    if (!round.statuses.TryGetValue(sharkName, out status))
                    {
                        combinedFeedback[judgeIndex] =
                            CreateJudgeFailSafeOut(sharkName, "missing status");
                        updatedJudgeDecisions[judgeIndex] = true;
                        continue;
                    }

                    status = status?.Trim().ToLowerInvariant();
                    if (status != "pending" && status != "question" && status != "in" && status != "out")
                    {
                        combinedFeedback[judgeIndex] =
                            CreateJudgeFailSafeOut(sharkName, "unsupported status '" + status + "'");
                        updatedJudgeDecisions[judgeIndex] = true;
                        continue;
                    }

                    if (responseType != status)
                    {
                        combinedFeedback[judgeIndex] =
                            CreateJudgeFailSafeOut(sharkName, "response type/status mismatch");
                        updatedJudgeDecisions[judgeIndex] = true;
                        continue;
                    }
                }

                bool isOut = status == "out";
                bool isOffer = status == "in";
                bool isQuestion = status == "question";
                if (isQuestion && questionRoundsCompletedByJudge[judgeIndex] >= maxQuestionRounds)
                {
                    combinedFeedback[judgeIndex] = CreateJudgeOutAfterQuestionLimit(sharkName);
                    updatedJudgeDecisions[judgeIndex] = true;
                    continue;
                }

                if (isOffer)
                {
                    newOffers.Add(
                        new KeyValuePair<string, string>(sharkName, ExtractOfferTerms(response.content)));
                }

                if (isOut || isOffer)
                {
                    updatedJudgeDecisions[judgeIndex] = true;
                }

                combinedFeedback[judgeIndex] = new JudgeFeedbackData(
                    sharkName,
                    Mathf.Clamp(response.attitude, -3, 3),
                    isOut || isOffer ? null : response.content,
                    null,
                    isOut: isOut,
                    outText: isOut ? response.content : null,
                    question: isQuestion ? BuildQuestionPrompt(response.content) : null,
                    offerText: isOffer ? response.content : null,
                    hint: response.hint,
                    isApiResponse: true,
                    speechSegments: SplitApiSpeech(response.content));
            }

            Array.Copy(updatedJudgeDecisions, apiJudgesDecided, apiJudgesDecided.Length);
            collectedOffers.AddRange(newOffers);
            feedback = combinedFeedback;
            return true;
        }

        private static bool HasOutStatus(SharkTankApiClient.RoundOutput round, string sharkName)
        {
            return round.statuses != null &&
                   round.statuses.TryGetValue(sharkName, out string status) &&
                   string.Equals(status?.Trim(), "out", StringComparison.OrdinalIgnoreCase);
        }

        private JudgeFeedbackData CreateJudgeOutWithoutResponse(string judgeName)
        {
            const string outSpeech = "Ya estoy fuera. No haré una oferta.";
            Debug.LogWarning(
                "Judge " + judgeName + " was marked out without a response; presenting the out-status fallback.",
                this);

            return new JudgeFeedbackData(
                judgeName,
                0,
                null,
                null,
                isOut: true,
                outText: outSpeech,
                isApiResponse: true,
                speechSegments: new[] { outSpeech });
        }

        private JudgeFeedbackData CreateJudgeOutAfterQuestionLimit(string judgeName)
        {
            const string outSpeech = "He alcanzado mi límite de preguntas. Estoy fuera y no haré una oferta.";
            Debug.LogWarning(
                "Judge " + judgeName + " asked another question after the " +
                maxQuestionRounds + "-question limit; forcing the judge out.",
                this);

            return new JudgeFeedbackData(
                judgeName,
                0,
                null,
                null,
                isOut: true,
                outText: outSpeech,
                isApiResponse: true,
                speechSegments: new[] { outSpeech });
        }

        private JudgeFeedbackData CreateJudgeFailSafeOut(string judgeName, string failureReason)
        {
            const string failSafeSpeech =
                "No puedo continuar con la evaluación por un problema técnico. Estoy fuera y no haré una oferta.";
            Debug.LogWarning(
                "Judge " + judgeName + " received the fail-safe out response due to " + failureReason + ".",
                this);

            return new JudgeFeedbackData(
                judgeName,
                0,
                null,
                null,
                isOut: true,
                outText: failSafeSpeech,
                isApiResponse: true,
                speechSegments: new[] { failSafeSpeech });
        }

        private static string[] SplitApiSpeech(string content)
        {
            List<string> segments = new List<string>();
            StringBuilder segment = new StringBuilder();
            for (int i = 0; i < content.Length; i++)
            {
                char character = content[i];
                if (segment.Length == 0 && char.IsWhiteSpace(character))
                {
                    continue;
                }

                segment.Append(character);
                if (character != '?' && !IsSentencePeriod(content, i))
                {
                    continue;
                }

                while (i + 1 < content.Length && IsQuestionClosingCharacter(content[i + 1]))
                {
                    segment.Append(content[++i]);
                }

                AddSpeechSegment(segments, segment);
            }

            AddSpeechSegment(segments, segment);
            return segments.ToArray();
        }

        private static string ExtractOfferTerms(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return string.Empty;
            }

            string[] segments = SplitApiSpeech(content);
            List<string> offerSegments = new List<string>();
            bool foundOffer = false;
            foreach (string segment in segments)
            {
                int offerStart = FindOfferPhraseIndex(segment);
                if (offerStart >= 0)
                {
                    offerSegments.Add(segment.Substring(offerStart).Trim());
                    foundOffer = true;
                }
                else if (foundOffer && HasOfferDetails(segment))
                {
                    offerSegments.Add(segment);
                }
                else if (foundOffer)
                {
                    break;
                }
            }

            return offerSegments.Count == 0
                ? content.Trim()
                : string.Join(" ", offerSegments.ToArray());
        }

        private static int FindOfferPhraseIndex(string text)
        {
            string[] offerPhrases =
            {
                "te ofrezco",
                "ofrezco",
                "te propongo",
                "propongo",
                "oferta",
                "a cambio",
                "invertir",
                "inversión",
                "inversion",
                "invest",
                "offer"
            };

            int earliestIndex = -1;
            foreach (string phrase in offerPhrases)
            {
                int phraseIndex = text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                if (phraseIndex >= 0 && (earliestIndex < 0 || phraseIndex < earliestIndex))
                {
                    earliestIndex = phraseIndex;
                }
            }

            return earliestIndex;
        }

        private static bool HasOfferDetails(string text)
        {
            return text.IndexOf('%') >= 0 ||
                   text.IndexOf("por ciento", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("participación", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("participacion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("equity", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsSentencePeriod(string content, int index)
        {
            if (content[index] != '.')
            {
                return false;
            }

            if (index > 0 &&
                index + 1 < content.Length &&
                char.IsDigit(content[index - 1]) &&
                char.IsDigit(content[index + 1]))
            {
                return false;
            }

            return index + 1 == content.Length ||
                   char.IsWhiteSpace(content[index + 1]) ||
                   IsQuestionClosingCharacter(content[index + 1]);
        }

        private static string BuildQuestionPrompt(string content)
        {
            List<string> questions = new List<string>();
            string[] segments = SplitApiSpeech(content);
            foreach (string speechSegment in segments)
            {
                int questionMarkIndex = speechSegment.LastIndexOf('?');
                if (questionMarkIndex < 0)
                {
                    continue;
                }

                string question = speechSegment.Substring(0, questionMarkIndex + 1).Trim();
                int spanishQuestionStart = question.LastIndexOf('¿');
                if (spanishQuestionStart >= 0)
                {
                    question = question.Substring(spanishQuestionStart);
                }
                else
                {
                    int sentenceBoundary = Math.Max(
                        question.LastIndexOf('.'),
                        Math.Max(question.LastIndexOf('!'), question.LastIndexOf('\n')));
                    if (sentenceBoundary >= 0)
                    {
                        question = question.Substring(sentenceBoundary + 1).Trim();
                    }
                }

                if (!string.IsNullOrWhiteSpace(question))
                {
                    questions.Add(question);
                }
            }

            return questions.Count == 0
                ? content.Trim()
                : string.Join("\n", questions.ToArray());
        }

        private static void AddSpeechSegment(List<string> segments, StringBuilder segment)
        {
            string text = segment.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                segments.Add(text);
            }

            segment.Length = 0;
        }

        private static bool IsQuestionClosingCharacter(char character)
        {
            return character == '"' ||
                   character == '\'' ||
                   character == ')' ||
                   character == ']' ||
                   character == '}';
        }

        private void StartJudgeResponseRound()
        {
            if (currentStage == TestStage.Summary || responseCoroutine != null)
            {
                return;
            }

            currentStage = TestStage.JudgeResponseRound;
            if (useSingleAgentTestMode &&
                apiJudgesDecided[0] &&
                pendingQuestionAnswers.Count == 0)
            {
                JudgeFeedbackData[] feedback = CreateTestFeedback(false, decisionRoundIndex);
                feedback[0].skipFeedback = true;
                Debug.Log("Judge 1 is already decided; finishing the single-agent test with the two hardcoded judges.", this);
                if (!judgeFeedbackSequence.Play(
                        feedback,
                        false,
                        true,
                        skipReturnToUserAfterOverview: true))
                {
                    FailApiFlow("The hardcoded final decisions could not be presented.");
                }

                return;
            }

            responseCoroutine = StartCoroutine(RequestJudgeResponseRound());
        }

        private IEnumerator RequestJudgeResponseRound()
        {
            const string judgeResponseRoundPrompt =
                "Evalúa de forma independiente la respuesta o respuestas más recientes del emprendedor. Para esta ronda, " +
                "cada tiburón activo debe elegir exactamente un type: 'question' si necesita otra aclaración, " +
                "'in' si hace una oferta concreta, o 'out' si se retira. Si eliges 'question', formula una " +
                "pregunta clara para el emprendedor y continúa activo hasta recibir su respuesta. En 'in', " +
                "incluye los términos concretos de la oferta.";
            int answerCount = pendingQuestionAnswers.Count;
            string message = BuildJudgeResponseRoundMessage(judgeResponseRoundPrompt);
            pendingQuestionAnswers.Clear();
            if (answerCount > 0)
            {
                Debug.Log(
                    "Sending " + answerCount +
                    " accumulated judge answers after the player pressed CONTINUAR.",
                    this);
            }

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            ShowApiWait("Los tiburones están preparando sus respuestas...");
            yield return apiClient.SendMessage(apiSessionId, message, result);
            if (!result.Succeeded)
            {
                FailApiFlow("Could not request the next judge response round: " + result.Error);
                yield break;
            }

            if (!TryBuildFeedback(result.Value, out JudgeFeedbackData[] feedback, out string error))
            {
                FailApiFlow("The judge response round was unusable: " + error);
                yield break;
            }

            EndApiWait();
            yield return userInputScreen.HideAndWait(false);
            if (!judgeFeedbackSequence.Play(
                    feedback,
                    false,
                    true,
                    skipReturnToUserAfterOverview: true))
            {
                FailApiFlow("The next judge response round could not be presented.");
                yield break;
            }

            responseCoroutine = null;
        }

        private string BuildJudgeResponseRoundMessage(string judgeResponseRoundPrompt)
        {
            List<string> finalDecisionJudgeNames = new List<string>();
            if (activeAgentProfiles != null)
            {
                int judgeCount = Mathf.Min(activeAgentProfiles.Length, questionRoundsCompletedByJudge.Length);
                for (int judgeIndex = 0; judgeIndex < judgeCount; judgeIndex++)
                {
                    if (questionRoundsCompletedByJudge[judgeIndex] < maxQuestionRounds ||
                        apiJudgesDecided[judgeIndex])
                    {
                        continue;
                    }

                    string judgeName = activeAgentProfiles[judgeIndex].name;
                    if (!string.IsNullOrWhiteSpace(judgeName))
                    {
                        finalDecisionJudgeNames.Add(judgeName);
                    }
                }
            }

            StringBuilder message = new StringBuilder();
            if (finalDecisionJudgeNames.Count > 0)
            {
                message.AppendLine("ESPECIFICACIÓN DE LA RONDA FINAL:");
                message.AppendLine(
                    "Los siguientes jueces alcanzaron el límite de " + maxQuestionRounds +
                    " preguntas respondidas. En esta ronda DEBEN decidir si están 'in' o 'out'; " +
                    "no pueden hacer más preguntas:");
                foreach (string judgeName in finalDecisionJudgeNames)
                {
                    message.AppendLine("- " + judgeName);
                }

                message.AppendLine();
            }

            if (pendingQuestionAnswers.Count > 0)
            {
                message.AppendLine("Respuestas del emprendedor a las preguntas de los jueces en esta ronda:");
                message.AppendLine();
                foreach (string answer in pendingQuestionAnswers)
                {
                    message.AppendLine(answer);
                    message.AppendLine();
                }
            }

            if (finalDecisionJudgeNames.Count > 0)
            {
                message.AppendLine(
                    "Para los jueces activos que no aparecen en la especificación de ronda final, elige " +
                    "exactamente un type: 'question', 'in' o 'out'. Los jueces enumerados arriba deben " +
                    "elegir 'in' o 'out' y no pueden preguntar.");
                message.AppendLine(
                    "Si un juez activo elige 'question', formula una pregunta clara y continúa activo " +
                    "hasta recibir la respuesta del emprendedor. En 'in', incluye los términos concretos de la oferta.");
            }
            else
            {
                message.AppendLine(judgeResponseRoundPrompt);
            }

            return message.ToString().TrimEnd();
        }

        private void StartSummaryRequest()
        {
            if (currentStage == TestStage.Summary || currentStage == TestStage.Complete)
            {
                return;
            }

            Debug.Log("All judges are in or out. Requesting the final session summary.", this);
            currentStage = TestStage.Summary;
            responseCoroutine = StartCoroutine(RequestSummaryAndShow());
        }

        private void StartOfferPhase()
        {
            if (currentStage == TestStage.OfferDecision ||
                currentStage == TestStage.Summary ||
                currentStage == TestStage.Complete)
            {
                return;
            }

            if (collectedOffers.Count == 0)
            {
                Debug.Log("No judges made an offer. Skipping the offer decision screen.", this);
                StartSummaryRequest();
                return;
            }

            if (offerUI == null)
            {
                FailApiFlow("Cannot present the collected offers because Offer UI is not assigned.");
                return;
            }

            currentStage = TestStage.OfferDecision;
            responseCoroutine = StartCoroutine(RunOfferDecisions());
        }

        private IEnumerator RunOfferDecisions()
        {
            yield return MoveCameraToPlayerForFeedback();

            foreach (KeyValuePair<string, string> offer in collectedOffers)
            {
                offerDecided = false;
                offerAccepted = false;
                yield return offerUI.ShowOffer(offer.Key, offer.Value);
                yield return new WaitUntil(() => offerDecided);
                yield return offerUI.Hide();

                if (offerAccepted)
                {
                    acceptedJudge = offer.Key;
                    acceptedOfferText = offer.Value;
                    break;
                }
            }

            responseCoroutine = null;
            StartSummaryRequest();
        }

        private void HandleOfferDecision(bool accepted)
        {
            offerAccepted = accepted;
            offerDecided = true;
        }

        private void HandleFinishEndPressed()
        {
            finishEndPressed = true;
        }

        private void HandleFinishRestartPressed()
        {
            bgmManager?.ResetMusic();
            finishRestartPressed = true;
        }

        private void HandlePauseRestartRequested()
        {
            StopActiveSimulatorCoroutines();
            StartCoroutine(RestartSimulatorFromPause());
        }

        private void HandlePauseQuitRequested()
        {
            StopActiveSimulatorCoroutines();
            StartCoroutine(ReturnToMenu());
        }

        private void StopActiveSimulatorCoroutines()
        {
            EndApiWait();

            if (responseCoroutine != null)
            {
                StopCoroutine(responseCoroutine);
                responseCoroutine = null;
            }

            if (introCoroutine != null)
            {
                StopCoroutine(introCoroutine);
                introCoroutine = null;
                sfxManager?.StopPlatformRiseSound();
            }
        }

        private IEnumerator RestartSimulatorFromPause()
        {
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                SharkTankApiClient.OperationResult<bool> deleteResult =
                    new SharkTankApiClient.OperationResult<bool>();
                yield return apiClient.DeleteSession(apiSessionId, deleteResult);
                if (!deleteResult.Succeeded)
                {
                    Debug.LogError(
                        "Could not delete the judge API session before restarting: " + deleteResult.Error,
                        this);
                    pauseMenuUI?.CancelPendingTransition();
                    yield break;
                }

                apiSessionId = null;
            }

            int sceneBuildIndex = SceneManager.GetActiveScene().buildIndex;
            if (sceneBuildIndex < 0)
            {
                Debug.LogError("Could not restart because the active simulator scene is not in Build Settings.", this);
                pauseMenuUI?.CancelPendingTransition();
                yield break;
            }

            bgmManager?.ResetMusic();
            pauseMenuUI?.CompleteSceneTransition();
            SceneManager.LoadScene(sceneBuildIndex);
        }

        private IEnumerator RestartAfterFinish()
        {
            while (!string.IsNullOrEmpty(apiSessionId))
            {
                SharkTankApiClient.OperationResult<bool> deleteResult =
                    new SharkTankApiClient.OperationResult<bool>();
                yield return apiClient.DeleteSession(apiSessionId, deleteResult);
                if (deleteResult.Succeeded)
                {
                    apiSessionId = null;
                    break;
                }

                Debug.LogError(
                    "Could not delete the previous judge API session before restarting: " + deleteResult.Error,
                    this);
                if (finishUI == null)
                {
                    yield break;
                }

                finishEndPressed = false;
                finishRestartPressed = false;
                bgmManager?.PlayFinishTrack();
                yield return ShowFinishStats(
                    "No se pudo cerrar la sesión anterior. Intenta REINICIAR de nuevo o usa FIN para volver al menú.");
                yield return new WaitUntil(() => finishEndPressed || finishRestartPressed);
                bool restartAgain = finishRestartPressed;
                yield return finishUI.Hide();
                if (!restartAgain)
                {
                    yield return ReturnToMenu();
                    yield break;
                }
            }

            ResetSessionProgress();
            BeginSimulatorFlow();
        }

        private void ResetSessionProgress()
        {
            currentStage = TestStage.Complete;
            questionReturnStage = TestStage.Idle;
            currentQuestionJudgeName = null;
            currentQuestionText = null;
            currentQuestionHint = null;
            decisionRoundIndex = 0;
            currentQuestionJudgeIndex = -1;
            scriptedAgentInitialResponse = null;
            scriptedQuestionAnswers.Clear();
            pendingQuestionAnswers.Clear();
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            offerDecided = false;
            offerAccepted = false;
            finishEndPressed = false;
            finishRestartPressed = false;
            playerFeedbackCameraPositioned = false;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
            Array.Clear(questionRoundsCompletedByJudge, 0, questionRoundsCompletedByJudge.Length);
        }

        private IEnumerator ReturnToMenu()
        {
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                SharkTankApiClient.OperationResult<bool> deleteResult =
                    new SharkTankApiClient.OperationResult<bool>();
                yield return apiClient.DeleteSession(apiSessionId, deleteResult);
                if (!deleteResult.Succeeded)
                {
                    Debug.LogError(
                        "Could not delete the judge API session before returning to the menu: " + deleteResult.Error,
                        this);
                }
                else
                {
                    apiSessionId = null;
                }
            }

            pauseMenuUI?.CompleteSceneTransition();
            SceneManager.LoadScene("Menu");
        }

        private string BuildFinishStats(
            SharkTankApiClient.OperationResult<SharkTankApiClient.SummaryOutput> summary)
        {
            StringBuilder text = new StringBuilder();
            if (summary.Succeeded && IsValidSummary(summary.Value))
            {
                SharkTankApiClient.SummaryOutput s = summary.Value;
                text.AppendLine("Coherencia: " + s.coherence.score + "/10");
                text.AppendLine("Formalidad: " + s.formality.score + "/10");
                text.AppendLine("Manejo de los tiburones: " + s.approach.score + "/10");
                text.AppendLine("Calidad del pitch: " + s.pitch_quality.score + "/10");
                text.AppendLine();
            }
            else if (!summary.Succeeded)
            {
                text.AppendLine("No se pudo obtener la evaluación final del coach.");
                text.AppendLine();
            }
            else
            {
                text.AppendLine("La evaluación final del coach llegó incompleta.");
                text.AppendLine();
            }

            if (acceptedJudge != null)
            {
                text.AppendLine("Trato cerrado con " + acceptedJudge + ":");
                text.AppendLine(acceptedOfferText);
            }
            else if (collectedOffers.Count > 0)
            {
                text.AppendLine("Rechazaste todas las ofertas.");
            }
            else
            {
                text.AppendLine("Ningún juez hizo una oferta.");
            }

            return text.ToString();
        }

        private IEnumerator RequestSummaryAndShow()
        {
            yield return MoveCameraToPlayerForFeedback();

            if (sessionSummaryUI == null)
            {
                Debug.LogError("SimulatorController is missing its final-evaluation dialogue UI.", this);
            }
            else
            {
                yield return sessionSummaryUI.Show();
                sessionSummaryUI.ShowText(
                    "Evaluación final",
                    "Los tiburones están procesando la evaluación de tu pitch y tus respuestas. Espera un momento.",
                    showArrowWhenFinished: false);
            }

            SharkTankApiClient.OperationResult<SharkTankApiClient.SummaryOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.SummaryOutput>();
            BeginApiWait();
            yield return apiClient.GetSummary(apiSessionId, result);
            EndApiWait();
            if (!result.Succeeded)
            {
                Debug.LogError("No se pudo obtener la evaluación final del coach. " + result.Error, this);
            }
            else if (!IsValidSummary(result.Value))
            {
                Debug.LogError("La evaluación final del coach llegó incompleta y no se puede presentar.", this);
            }

            if (sessionSummaryUI != null)
            {
                yield return sessionSummaryUI.Hide();
            }

            if (finishUI != null)
            {
                finishEndPressed = false;
                finishRestartPressed = false;
                bgmManager?.PlayFinishTrack();
                yield return ShowFinishStats(BuildFinishStats(result));
                yield return new WaitUntil(() => finishEndPressed || finishRestartPressed);
                bool restart = finishRestartPressed;
                yield return finishUI.Hide();
                responseCoroutine = null;
                if (restart)
                {
                    yield return RestartAfterFinish();
                    yield break;
                }

                yield return ReturnToMenu();
                yield break;
            }

            SharkTankApiClient.OperationResult<bool> deleteResult =
                new SharkTankApiClient.OperationResult<bool>();
            yield return apiClient.DeleteSession(apiSessionId, deleteResult);
            if (!deleteResult.Succeeded)
            {
                Debug.LogWarning("Could not delete the completed judge API session: " + deleteResult.Error, this);
            }
            else
            {
                apiSessionId = null;
            }

            currentStage = TestStage.Complete;
            responseCoroutine = null;
            Debug.Log("La sesión de agentes terminó.", this);
        }

        private IEnumerator MoveCameraToPlayerForFeedback()
        {
            if (playerFeedbackCameraPositioned)
            {
                yield break;
            }

            float rightOffset = judgeFeedbackSequence != null
                ? judgeFeedbackSequence.JudgeFeedbackRightOffset
                : 0f;
            yield return userInputScreen.MoveCameraToPose(playerCameraPose, rightOffset);
            playerFeedbackCameraPositioned = true;
        }

        private void ShowApiWait(string taskText)
        {
            BeginApiWait();
            userInputScreen.ShowStatus(taskText);
        }

        private void BeginApiWait()
        {
            if (apiWaitActive)
            {
                return;
            }

            pauseButtonAvailableBeforeApiWait =
                pauseMenuUI != null && pauseMenuUI.IsPauseButtonAvailable;
            apiWaitActive = true;
            pauseMenuUI?.SetPauseButtonAvailable(false);
        }

        private void EndApiWait()
        {
            if (!apiWaitActive)
            {
                return;
            }

            pauseMenuUI?.SetPauseButtonAvailable(pauseButtonAvailableBeforeApiWait);
            apiWaitActive = false;
        }

        private void ShowPitchRetry(string taskText = null)
        {
            EndApiWait();
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                StartCoroutine(DiscardApiSession(apiSessionId));
                apiSessionId = null;
            }

            activeAgentProfiles = null;
            pendingQuestionAnswers.Clear();
            currentQuestionJudgeIndex = -1;
            playerFeedbackCameraPositioned = false;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
            Array.Clear(questionRoundsCompletedByJudge, 0, questionRoundsCompletedByJudge.Length);
            currentStage = TestStage.PitchInput;
            bgmManager?.PlayPlayerTrack();
            userInputScreen.Show(
                taskText ?? "No se pudo procesar el pitch. Inténtalo de nuevo.",
                "Escribe tu pitch aquí...",
                questionHint: UserInputScreen.PitchHelpHint);
        }

        private IEnumerator DiscardApiSession(string sessionId)
        {
            SharkTankApiClient.OperationResult<bool> result =
                new SharkTankApiClient.OperationResult<bool>();
            yield return apiClient.DeleteSession(sessionId, result);
            if (!result.Succeeded)
            {
                Debug.LogWarning("Could not discard the incomplete judge API session: " + result.Error, this);
            }
        }

        private void FailApiFlow(string error)
        {
            Debug.LogError(error, this);
            ShowPitchRetry(
                "No se pudo completar la evaluación de los jueces. Vuelve a enviar tu pitch para intentarlo de nuevo.");
            responseCoroutine = null;
        }

        private void FailScriptedOfferTest(string error)
        {
            EndApiWait();
            Debug.LogError(error, this);
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                StartCoroutine(DiscardApiSession(apiSessionId));
                apiSessionId = null;
            }

            currentStage = TestStage.PitchInput;
            responseCoroutine = null;
            bgmManager?.PlayPlayerTrack();
            userInputScreen.Show(
                "No se pudo obtener la oferta real. Inténtalo de nuevo.",
                "Escribe tu pitch aquí...",
                questionText: string.IsNullOrWhiteSpace(error) ? "Detalle no disponible." : "Detalle: " + error,
                questionHint: UserInputScreen.PitchHelpHint);
        }

        private static bool IsValidSummary(SharkTankApiClient.SummaryOutput summary)
        {
            return summary != null &&
                   IsValidCriterion(summary.coherence) &&
                   IsValidCriterion(summary.formality) &&
                   IsValidCriterion(summary.approach) &&
                   IsValidCriterion(summary.pitch_quality) &&
                   !string.IsNullOrWhiteSpace(summary.overall) &&
                   HasItems(summary.strengths) &&
                   HasItems(summary.improvements);
        }

        private static bool IsValidCriterion(SharkTankApiClient.Criterion criterion)
        {
            return criterion != null &&
                   criterion.score >= 1 &&
                   criterion.score <= 10 &&
                   !string.IsNullOrWhiteSpace(criterion.comment);
        }

        private static bool HasItems(string[] items)
        {
            if (items == null || items.Length == 0)
            {
                return false;
            }

            foreach (string item in items)
            {
                if (string.IsNullOrWhiteSpace(item))
                {
                    return false;
                }
            }

            return true;
        }

        private bool ValidateReferences()
        {
            bool isValid = true;
            if (userInputScreen == null)
            {
                Debug.LogWarning("SimulatorController is missing its UserInputScreen reference.", this);
                isValid = false;
            }

            if (judgeFeedbackSequence == null)
            {
                Debug.LogWarning("SimulatorController is missing its JudgeFeedbackSequence reference.", this);
                isValid = false;
            }

            if (bgmManager == null)
            {
                Debug.LogWarning("SimulatorController is missing its BGMManager reference.", this);
                isValid = false;
            }

            if (sfxManager == null)
            {
                Debug.LogWarning("SimulatorController is missing its SFXManager reference.", this);
                isValid = false;
            }

            if (sessionSummaryUI == null)
            {
                Debug.LogWarning("SimulatorController is missing its final-evaluation dialogue UI.", this);
                isValid = false;
            }

            if (topDownCameraPose == null)
            {
                Debug.LogWarning("SimulatorController is missing its top-down camera pose.", this);
                isValid = false;
            }

            if (playerCameraPose == null)
            {
                Debug.LogWarning("SimulatorController is missing its player camera pose.", this);
                isValid = false;
            }

            if (playerPlatform == null || !hasCapturedPlatformFinalPosition)
            {
                Debug.LogWarning("SimulatorController is missing its player platform reference.", this);
                isValid = false;
            }

            GameManager gm = GameManager.Instance;
            if (gm == null &&
                (agentProfiles == null || agentProfiles.Length != GameManager.JudgeCount))
            {
                Debug.LogError(
                    "SimulatorController has neither GameManager customization nor three fallback judge profiles.",
                    this);
                isValid = false;
            }
            else
            {
                HashSet<string> configuredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int judgeIndex = 0; judgeIndex < GameManager.JudgeCount; judgeIndex++)
                {
                    SharkTankApiClient.SharkSetup fallbackProfile =
                        gm == null ? agentProfiles[judgeIndex] : null;
                    string judgeName = gm != null
                        ? gm.GetJudgeName(judgeIndex)
                        : fallbackProfile != null ? fallbackProfile.name : null;
                    int modifier1 = gm != null
                        ? gm.GetJudgeValue(judgeIndex, 0)
                        : fallbackProfile != null ? fallbackProfile.modifier1 : 0;
                    int modifier2 = gm != null
                        ? gm.GetJudgeValue(judgeIndex, 1)
                        : fallbackProfile != null ? fallbackProfile.modifier2 : 0;
                    if (string.IsNullOrWhiteSpace(judgeName) ||
                        modifier1 < GameManager.MinValue ||
                        modifier1 > GameManager.MaxValue ||
                        modifier2 < GameManager.MinValue ||
                        modifier2 > GameManager.MaxValue ||
                        !configuredNames.Add(judgeName))
                    {
                        Debug.LogError(
                            "SimulatorController found invalid or duplicate persisted customization for judge " +
                            (judgeIndex + 1) + ".",
                            this);
                        isValid = false;
                        break;
                    }
                }
            }

            return isValid;
        }

        internal sealed class SharkTankApiClient
        {
            [Serializable]
            public sealed class SharkSetup
            {
                public string name;
                [Range(1, 5)]
                public int modifier1;
                [Range(1, 5)]
                public int modifier2;
            }

            [Serializable]
            private sealed class SessionInput
            {
                public SharkSetup[] sharks;
            }

            [Serializable]
            private sealed class UserMessage
            {
                public string recipient = "all";
                public string content;
            }

            [Serializable]
            private sealed class MessagesInput
            {
                public UserMessage[] messages;
            }

            [Serializable]
            public sealed class SessionOutput
            {
                public string session_id = string.Empty;
            }

            [Serializable]
            public sealed class RoundOutput
            {
                public SharkResponse[] responses = new SharkResponse[0];
                [NonSerialized]
                public Dictionary<string, string> statuses;
                [NonSerialized]
                public string statusesError;
            }

            [Serializable]
            public sealed class SharkResponse
            {
                public string shark = string.Empty;
                public string type = string.Empty;
                public string content = string.Empty;
                public int attitude = 0;
                public string hint = string.Empty;
            }

            [Serializable]
            public sealed class SummaryOutput
            {
                public Criterion coherence = new Criterion();
                public Criterion formality = new Criterion();
                public Criterion approach = new Criterion();
                public Criterion pitch_quality = new Criterion();
                public string overall = string.Empty;
                public string[] strengths = new string[0];
                public string[] improvements = new string[0];
            }

            [Serializable]
            public sealed class Criterion
            {
                public int score = 0;
                public string comment = string.Empty;
            }

            public sealed class OperationResult<T>
            {
                public T Value { get; private set; }
                public string Error { get; private set; }
                public bool Succeeded { get; private set; }

                public void SetSuccess(T value)
                {
                    Value = value;
                    Error = null;
                    Succeeded = true;
                }

                public void SetFailure(string error)
                {
                    Value = default(T);
                    Error = error;
                    Succeeded = false;
                }
            }

            private readonly string baseUrl;
            private readonly int timeoutSeconds;
            private readonly bool logTraffic;

            public SharkTankApiClient(string baseUrl, int timeoutSeconds, bool logTraffic)
            {
                this.baseUrl = baseUrl == null ? string.Empty : baseUrl.TrimEnd('/');
                this.timeoutSeconds = Mathf.Max(1, timeoutSeconds);
                this.logTraffic = logTraffic;
            }

            public IEnumerator CreateSession(
                SharkSetup[] sharks,
                OperationResult<SessionOutput> result)
            {
                if (sharks == null || sharks.Length == 0)
                {
                    result.SetFailure("At least one agent profile is required.");
                    yield break;
                }

                SessionInput payload = new SessionInput { sharks = sharks };
                yield return SendJsonRequest(
                    "POST",
                    "session",
                    payload,
                    result);
                if (result.Succeeded && string.IsNullOrWhiteSpace(result.Value.session_id))
                {
                    result.SetFailure("The API did not return a session_id.");
                }
            }

            public IEnumerator SendMessage(
                string sessionId,
                string content,
                OperationResult<RoundOutput> result)
            {
                if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(content))
                {
                    result.SetFailure("A session ID and non-empty message content are required.");
                    yield break;
                }

                MessagesInput payload = new MessagesInput
                {
                    messages = new[]
                    {
                                new UserMessage
                                {
                                    recipient = "all",
                                    content = content
                                }
                            }
                };
                yield return SendJsonRequest(
                    "POST",
                    "session/" + Uri.EscapeDataString(sessionId),
                    payload,
                    result);
            }

            public IEnumerator GetSummary(
                string sessionId,
                OperationResult<SummaryOutput> result)
            {
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    result.SetFailure("A session ID is required to request the summary.");
                    yield break;
                }

                yield return SendJsonRequest(
                    "POST",
                    "session/" + Uri.EscapeDataString(sessionId) + "/summary",
                    null,
                    result);
            }

            public IEnumerator DeleteSession(
                string sessionId,
                OperationResult<bool> result)
            {
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    result.SetFailure("A session ID is required to delete the session.");
                    yield break;
                }

                if (string.IsNullOrWhiteSpace(baseUrl))
                {
                    result.SetFailure("The API base URL is empty.");
                    yield break;
                }

                string url = BuildUrl("session/" + Uri.EscapeDataString(sessionId));
                LogRequest("DELETE", url);
                using (UnityWebRequest request = UnityWebRequest.Delete(url))
                {
                    request.timeout = timeoutSeconds;
                    request.downloadHandler = new DownloadHandlerBuffer();
                    yield return request.SendWebRequest();
                    LogResponse("DELETE", url, request);
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        result.SetFailure(FormatRequestError(request));
                        yield break;
                    }
                }

                result.SetSuccess(true);
            }

            private IEnumerator SendJsonRequest<T>(
                string method,
                string path,
                object payload,
                OperationResult<T> result)
                where T : class
            {
                if (string.IsNullOrWhiteSpace(baseUrl))
                {
                    result.SetFailure("The API base URL is empty.");
                    yield break;
                }

                string url = BuildUrl(path);
                string requestBody = payload == null ? null : JsonUtility.ToJson(payload);
                LogRequest(method, url);
                using (UnityWebRequest request = new UnityWebRequest(url, method))
                {
                    request.timeout = timeoutSeconds;
                    request.downloadHandler = new DownloadHandlerBuffer();
                    if (requestBody != null)
                    {
                        byte[] body = Encoding.UTF8.GetBytes(requestBody);
                        request.uploadHandler = new UploadHandlerRaw(body);
                        request.SetRequestHeader("Content-Type", "application/json");
                    }

                    yield return request.SendWebRequest();
                    string responseBody = request.downloadHandler == null
                        ? string.Empty
                        : request.downloadHandler.text;
                    if (typeof(T) == typeof(RoundOutput))
                    {
                        LogRoundResponse(method, url, request, responseBody);
                    }
                    else
                    {
                        LogResponse(method, url, request);
                    }

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        result.SetFailure(FormatRequestError(request));
                        yield break;
                    }

                    if (string.IsNullOrWhiteSpace(responseBody))
                    {
                        result.SetFailure("The API returned an empty response body.");
                        yield break;
                    }

                    T response;
                    try
                    {
                        response = JsonUtility.FromJson<T>(responseBody);
                    }
                    catch (ArgumentException exception)
                    {
                        result.SetFailure("The API returned invalid JSON: " + exception.Message);
                        yield break;
                    }

                    if (response == null)
                    {
                        result.SetFailure("The API returned a response that could not be parsed.");
                        yield break;
                    }

                    RoundOutput roundOutput = response as RoundOutput;
                    if (roundOutput != null)
                    {
                        if (!TryParseStatuses(responseBody, out roundOutput.statuses, out string statusesError))
                        {
                            roundOutput.statuses = null;
                            roundOutput.statusesError = statusesError;
                        }
                    }

                    result.SetSuccess(response);
                }
            }

            private static bool TryParseStatuses(
                string json,
                out Dictionary<string, string> statuses,
                out string error)
            {
                // JsonUtility cannot deserialize the API's dynamic-key statuses object.
                statuses = null;
                error = null;
                int objectDepth = 0;
                int arrayDepth = 0;

                for (int index = 0; index < json.Length; index++)
                {
                    char character = json[index];
                    if (character == '"')
                    {
                        int stringIndex = index;
                        if (!TryReadJsonString(json, ref stringIndex, out string propertyName))
                        {
                            error = "A JSON string is malformed.";
                            return false;
                        }

                        int valueIndex = stringIndex;
                        SkipJsonWhitespace(json, ref valueIndex);
                        if (objectDepth == 1 &&
                            arrayDepth == 0 &&
                            string.Equals(propertyName, "statuses", StringComparison.Ordinal) &&
                            valueIndex < json.Length &&
                            json[valueIndex] == ':')
                        {
                            valueIndex++;
                            SkipJsonWhitespace(json, ref valueIndex);
                            if (valueIndex >= json.Length || json[valueIndex] != '{')
                            {
                                error = "The statuses field is not a JSON object.";
                                return false;
                            }

                            return TryReadStatusObject(json, ref valueIndex, out statuses, out error);
                        }

                        index = stringIndex - 1;
                        continue;
                    }

                    if (character == '{')
                    {
                        objectDepth++;
                    }
                    else if (character == '}')
                    {
                        objectDepth--;
                    }
                    else if (character == '[')
                    {
                        arrayDepth++;
                    }
                    else if (character == ']')
                    {
                        arrayDepth--;
                    }
                }

                error = "The response did not contain a top-level statuses object.";
                return false;
            }

            private static bool TryReadStatusObject(
                string json,
                ref int index,
                out Dictionary<string, string> statuses,
                out string error)
            {
                statuses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                error = null;
                index++;

                while (index < json.Length)
                {
                    SkipJsonWhitespace(json, ref index);
                    if (index < json.Length && json[index] == '}')
                    {
                        index++;
                        if (statuses.Count == 0)
                        {
                            error = "The statuses object is empty.";
                            return false;
                        }

                        return true;
                    }

                    if (!TryReadJsonString(json, ref index, out string sharkName))
                    {
                        error = "A shark name in the statuses object is malformed.";
                        return false;
                    }

                    SkipJsonWhitespace(json, ref index);
                    if (index >= json.Length || json[index] != ':')
                    {
                        error = "A statuses entry is missing its colon.";
                        return false;
                    }

                    index++;
                    SkipJsonWhitespace(json, ref index);
                    if (!TryReadJsonString(json, ref index, out string status))
                    {
                        error = "A status for " + sharkName + " is not a JSON string.";
                        return false;
                    }

                    if (statuses.ContainsKey(sharkName))
                    {
                        error = "The statuses object contains duplicate shark " + sharkName + ".";
                        return false;
                    }

                    statuses.Add(sharkName, status);
                    SkipJsonWhitespace(json, ref index);
                    if (index >= json.Length)
                    {
                        error = "The statuses object is incomplete.";
                        return false;
                    }

                    if (json[index] == ',')
                    {
                        index++;
                        continue;
                    }

                    if (json[index] == '}')
                    {
                        continue;
                    }

                    error = "The statuses object contains invalid JSON.";
                    return false;
                }

                error = "The statuses object is incomplete.";
                return false;
            }

            private static bool TryReadJsonString(string json, ref int index, out string value)
            {
                value = null;
                if (index >= json.Length || json[index] != '"')
                {
                    return false;
                }

                StringBuilder builder = new StringBuilder();
                index++;
                while (index < json.Length)
                {
                    char character = json[index++];
                    if (character == '"')
                    {
                        value = builder.ToString();
                        return true;
                    }

                    if (character < 0x20)
                    {
                        return false;
                    }

                    if (character != '\\')
                    {
                        builder.Append(character);
                        continue;
                    }

                    if (index >= json.Length)
                    {
                        return false;
                    }

                    char escaped = json[index++];
                    switch (escaped)
                    {
                        case '"':
                        case '\\':
                        case '/':
                            builder.Append(escaped);
                            break;
                        case 'b':
                            builder.Append('\b');
                            break;
                        case 'f':
                            builder.Append('\f');
                            break;
                        case 'n':
                            builder.Append('\n');
                            break;
                        case 'r':
                            builder.Append('\r');
                            break;
                        case 't':
                            builder.Append('\t');
                            break;
                        case 'u':
                            if (index + 4 > json.Length)
                            {
                                return false;
                            }

                            int unicodeValue = 0;
                            for (int digitIndex = 0; digitIndex < 4; digitIndex++)
                            {
                                int digit = GetHexValue(json[index + digitIndex]);
                                if (digit < 0)
                                {
                                    return false;
                                }

                                unicodeValue = (unicodeValue << 4) | digit;
                            }

                            builder.Append((char)unicodeValue);
                            index += 4;
                            break;
                        default:
                            return false;
                    }
                }

                return false;
            }

            private static int GetHexValue(char character)
            {
                if (character >= '0' && character <= '9')
                {
                    return character - '0';
                }

                if (character >= 'a' && character <= 'f')
                {
                    return character - 'a' + 10;
                }

                if (character >= 'A' && character <= 'F')
                {
                    return character - 'A' + 10;
                }

                return -1;
            }

            private static void SkipJsonWhitespace(string json, ref int index)
            {
                while (index < json.Length &&
                       (json[index] == ' ' || json[index] == '\t' || json[index] == '\r' || json[index] == '\n'))
                {
                    index++;
                }
            }

            private void LogRequest(string method, string url)
            {
                if (!logTraffic)
                {
                    return;
                }

                Debug.Log("[SharkTank API] Request " + method + " " + url);
            }

            private void LogResponse(string method, string url, UnityWebRequest request)
            {
                if (!logTraffic)
                {
                    return;
                }

                Debug.Log(
                    "[SharkTank API] Response " + method + " " + url +
                    " (HTTP " + request.responseCode + ", " + request.result + ")");
            }

            private void LogRoundResponse(
                string method,
                string url,
                UnityWebRequest request,
                string responseBody)
            {
                if (!logTraffic)
                {
                    return;
                }

                Debug.Log(
                    "[SharkTank API] Raw round response " + method + " " + url +
                    " (HTTP " + request.responseCode + ", " + request.result + "):\n" +
                    responseBody);
            }

            private string BuildUrl(string path)
            {
                return baseUrl + "/" + path.TrimStart('/');
            }

            private static string FormatRequestError(UnityWebRequest request)
            {
                string responseBody = request.downloadHandler == null
                    ? string.Empty
                    : request.downloadHandler.text;
                return "HTTP " + request.responseCode + ": " + request.error +
                       (string.IsNullOrWhiteSpace(responseBody) ? string.Empty : " Response: " + responseBody);
            }
        }

        private static JudgeFeedbackData[] CreateScriptedQuestionFeedback(
            SharkTankApiClient.SharkSetup[] profiles)
        {
            return new[]
            {
                new JudgeFeedbackData(
                    profiles[0].name,
                    2,
                    "La propuesta presenta una oportunidad interesante.",
                    "Quiero entender mejor el mercado al que te diriges.",
                    question: "¿Quién es tu cliente principal y cómo sabes que pagará por esta solución?",
                    hint: "Describe el perfil del cliente, la necesidad que tiene y la evidencia de su disposición a pagar."),
                new JudgeFeedbackData(
                    profiles[1].name,
                    -1,
                    "El problema que describes es claro.",
                    "Todavía necesito entender cómo crecerá el negocio.",
                    question: "¿Qué canal usarás para conseguir tus primeros cien clientes?",
                    hint: "Menciona un canal concreto, su costo aproximado y cómo medirás los resultados."),
                new JudgeFeedbackData(
                    profiles[2].name,
                    1,
                    "La solución parece sencilla de probar.",
                    "Me preocupa que la operación no pueda crecer al mismo ritmo que la demanda.",
                    question: "¿Qué proceso vas a mejorar primero si la demanda se duplica?",
                    hint: "Explica qué parte de la operación es el cuello de botella y cómo la prepararías para crecer.")
            };
        }

        private static JudgeFeedbackData[] CreateTestFeedback(bool isPitchRound, int decisionRoundIndex = 0)
        {
            if (isPitchRound)
            {
                return new[]
                {
                    new JudgeFeedbackData(
                        "Juez de Marketing",
                        2,
                        "Tu propuesta tiene una idea clara y un mercado atractivo.",
                        "Explica con más detalle cómo conseguirás tus primeros clientes.",
                        question: "¿Cuáles son tus objetivos principales con este proyecto?",
                        hint: "Explica qué problema quieres resolver, para quién y qué objetivos concretos te permitirán medir el avance."),
                    new JudgeFeedbackData(
                        "Juez de Finanzas",
                        -3,
                        "La presentación fue fácil de seguir.",
                        "Los costos y las proyecciones todavía no justifican la inversión.",
                        question: "¿Cómo planeas financiar el crecimiento de tu empresa?",
                        hint: "Comenta tus fuentes de capital, cuánto necesitas, en qué lo invertirás y cómo planeas sostener el crecimiento."),
                    new JudgeFeedbackData(
                        "Juez de Operaciones",
                        0,
                        "El producto resuelve una necesidad interesante.",
                        string.Empty)
                };
            }

            if (decisionRoundIndex > 0)
            {
                return new[]
                {
                    new JudgeFeedbackData(
                        "Juez de Marketing",
                        1,
                        "Tu respuesta aclara tus prioridades para el negocio.",
                        string.Empty,
                        offerText: "Te ofrezco invertir $150,000 por el 10% de tu empresa."),
                    new JudgeFeedbackData(
                        "Juez de Finanzas",
                        1,
                        "Tu respuesta reduce parte del riesgo financiero.",
                        string.Empty,
                        offerText: "Te ofrezco invertir $200,000 por el 12% de tu empresa."),
                    new JudgeFeedbackData(
                        "Juez de Operaciones",
                        1,
                        "Tu plan de ejecución ahora es más claro.",
                        string.Empty,
                        offerText: "Te ofrezco invertir $100,000 por el 8% de tu empresa.")
                };
            }

            return new[]
            {
                new JudgeFeedbackData(
                    "Juez de Marketing",
                    1,
                    "Tu respuesta identifica un canal claro para llegar a los clientes.",
                    "Explica cómo medirás si ese canal está funcionando.",
                    question: "¿Qué resultado considerarías una señal de que debes cambiar de estrategia?",
                    hint: "Menciona métricas verificables y el umbral que te haría mantener o cambiar de estrategia."),
                new JudgeFeedbackData(
                    "Juez de Finanzas",
                    -3,
                    null,
                    null,
                    isOut: true,
                    outText: "Estoy fuera; no haré una oferta en este proyecto.",
                    outReason: "El riesgo financiero supera mi tolerancia, aunque la idea tenga potencial."),
                new JudgeFeedbackData(
                    "Juez de Operaciones",
                    2,
                    "Tu respuesta ayuda a aclarar los riesgos de ejecución.",
                    string.Empty,
                    offerText: "Te ofrezco invertir $250,000 por el 15% de tu empresa.")
            };
        }
    }
}
