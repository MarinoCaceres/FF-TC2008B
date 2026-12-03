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
            FinalDecision,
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
        [Tooltip("Writes API request and response details, including bodies, to the Unity Console.")]
        [SerializeField] private bool logApiTraffic = true;
        [Min(1)]
        [SerializeField] private int maxQuestionRounds = 3;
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
        private int questionRoundsCompleted;
        [Tooltip("Use only Judge 1's API profile; Judges 2 and 3 use hardcoded test feedback.")]
        [SerializeField] private bool useSingleAgentTestMode;
        private bool scriptedQuestionsOfferTestMode;
        private SharkTankApiClient.SharkResponse scriptedAgentInitialResponse;
        private readonly List<string> scriptedQuestionAnswers = new List<string>();
        private bool summaryTextFinished;
        private readonly List<KeyValuePair<string, string>> collectedOffers =
            new List<KeyValuePair<string, string>>();
        private string acceptedJudge;
        private string acceptedOfferText;
        private bool offerDecided;
        private bool offerAccepted;
        private bool finishEndPressed;
        private bool finishRestartPressed;
        private bool summaryContinuePressed;
        private bool finishFlowTestMode;
        private string apiSessionId;
        private JudgeFeedbackData[] pendingApiFeedback;
        private bool[] apiJudgesDecided;
        private SharkTankApiClient apiClient;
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

            if (sessionSummaryUI != null)
            {
                sessionSummaryUI.OnTextFinished -= HandleSummaryTextFinished;
                sessionSummaryUI.OnTextFinished += HandleSummaryTextFinished;
                sessionSummaryUI.OnContinuePressed -= HandleSummaryContinuePressed;
                sessionSummaryUI.OnContinuePressed += HandleSummaryContinuePressed;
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

            if (sessionSummaryUI != null)
            {
                sessionSummaryUI.OnTextFinished -= HandleSummaryTextFinished;
                sessionSummaryUI.OnContinuePressed -= HandleSummaryContinuePressed;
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
                    userInputScreen.Show(
                        "Los tiburones están decidiendo si harán una oferta.",
                        "Espera mientras evalúan tus respuestas.");
                    userInputScreen.SetInteractable(false);
                }

                judgeFeedbackSequence.CompleteQuestionResponse();
                responseCoroutine = null;
                yield break;
            }

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(apiSessionId, response, result);
            if (!result.Succeeded)
            {
                Debug.LogError("Could not send the answer to the judge API: " + result.Error, this);
                ShowQuestionRetry();
                responseCoroutine = null;
                yield break;
            }

            questionRoundsCompleted++;
            if (!TryBuildFeedback(result.Value, false, out JudgeFeedbackData[] feedback, out string error))
            {
                questionRoundsCompleted--;
                Debug.LogError("The judge API returned unusable feedback: " + error, this);
                ShowQuestionRetry();
                responseCoroutine = null;
                yield break;
            }

            pendingApiFeedback = feedback;
            Debug.Log("Respuesta de " + currentQuestionJudgeName + " enviada a los agentes: " + response, this);
            userInputScreen.ClearQuestionJudgeCamera();
            currentStage = questionReturnStage;
            judgeFeedbackSequence.CompleteQuestionResponse();
            responseCoroutine = null;
        }

        private IEnumerator HideInputAndStartScriptedOfferTest(string pitch)
        {
            yield return userInputScreen.HideAndWait(false);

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

            apiSessionId = sessionResult.Value.session_id;
            scriptedAgentInitialResponse = null;
            scriptedQuestionAnswers.Clear();
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);

            userInputScreen.Show(
                "Registrando tu pitch con los tiburones.",
                "Espera mientras se prepara la ronda de preguntas.");
            userInputScreen.SetInteractable(false);

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> pitchResult =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(
                apiSessionId,
                "Pitch inicial del emprendedor:\n" + pitch +
                "\n\nInicia la conversación haciendo preguntas si necesitas aclaraciones. No tomes todavía la decisión final.",
                pitchResult);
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

            SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput> sessionResult =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.SessionOutput>();
            SharkTankApiClient.SharkSetup[] configuredProfiles = BuildProfilesFromCustomization();
            SharkTankApiClient.SharkSetup[] selectedProfiles =
                useSingleAgentTestMode ? new[] { configuredProfiles[0] } : configuredProfiles;
            Debug.Log(
                useSingleAgentTestMode
                    ? "Creating API session with exactly 1 agent: " + agentProfiles[0].name + ". Judges 2 and 3 use hardcoded feedback."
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

            apiSessionId = sessionResult.Value.session_id;
            questionRoundsCompleted = 0;
            decisionRoundIndex = 0;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            pendingApiFeedback = null;

            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(apiSessionId, response, result);
            if (!result.Succeeded)
            {
                Debug.LogError("Could not send the pitch to the judge API: " + result.Error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            if (!TryBuildFeedback(result.Value, false, out JudgeFeedbackData[] feedback, out string error))
            {
                Debug.LogError("The judge API returned unusable pitch feedback: " + error, this);
                ShowPitchRetry();
                responseCoroutine = null;
                yield break;
            }

            if (!judgeFeedbackSequence.Play(feedback, true, true))
            {
                FailApiFlow("Pitch feedback could not start.");
                yield break;
            }

            responseCoroutine = null;
            Debug.Log("Pitch enviado a los agentes.", this);
        }

        /// <summary>
        /// Copies the agent profiles and applies the judge modifiers chosen in the customization screen
        /// (modifier1 = escepticismo, modifier2 = presión). Falls back to the Inspector values without a GameManager.
        /// </summary>
        private SharkTankApiClient.SharkSetup[] BuildProfilesFromCustomization()
        {
            GameManager gm = GameManager.Instance;
            SharkTankApiClient.SharkSetup[] profiles = new SharkTankApiClient.SharkSetup[agentProfiles.Length];

            for (int i = 0; i < agentProfiles.Length; i++)
            {
                SharkTankApiClient.SharkSetup source = agentProfiles[i];
                SharkTankApiClient.SharkSetup profile = new SharkTankApiClient.SharkSetup
                {
                    name = gm != null ? gm.GetJudgeName(i) : source.name,
                    modifier1 = source.modifier1,
                    modifier2 = source.modifier2
                };

                if (gm != null && i < GameManager.JudgeCount)
                {
                    profile.modifier1 = gm.GetJudgeValue(i, 0);
                    profile.modifier2 = gm.GetJudgeValue(i, 1);
                }

                profiles[i] = profile;
            }

            return profiles;
        }

        private void HandleFeedbackFinished()
        {
            switch (currentStage)
            {
                case TestStage.PitchFeedback:
                    if (pendingApiFeedback == null && judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                        break;
                    }

                    currentStage = TestStage.DecisionRound;
                    decisionRoundIndex = 0;
                    Debug.Log("La ronda del pitch terminó. Continuando con las respuestas de los agentes.", this);
                    if (pendingApiFeedback != null)
                    {
                        PlayPendingFeedback();
                    }
                    else
                    {
                        StartFinalDecisionRequest();
                    }
                    break;

                case TestStage.ScriptedQuestionOfferTest:
                    StartScriptedTestOfferRequest();
                    break;

                case TestStage.DecisionRound:
                    if (judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                        break;
                    }

                    if (pendingApiFeedback != null)
                    {
                        decisionRoundIndex++;
                        PlayPendingFeedback();
                    }
                    else
                    {
                        StartFinalDecisionRequest();
                    }
                    break;

                case TestStage.FinalDecision:
                    if (judgeFeedbackSequence.AreAllJudgesDecided)
                    {
                        StartOfferPhase();
                    }
                    else
                    {
                        FailApiFlow("The final-decision response did not resolve every active judge.");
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
                currentStage != TestStage.ScriptedQuestionOfferTest)
            {
                Debug.LogWarning("SimulatorController received a judge question outside a judge feedback round.", this);
                return;
            }

            questionReturnStage = currentStage;
            currentStage = TestStage.AnswerInput;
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

            currentStage = TestStage.FinalDecision;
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
                userInputScreen.Show(
                    "Los tiburones están preparando sus propuestas.",
                    "Espera mientras evalúan tus respuestas.");
                userInputScreen.SetInteractable(false);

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
            bool isFinalDecision,
            out JudgeFeedbackData[] feedback,
            out string error)
        {
            feedback = null;
            error = null;
            if (round == null || round.responses == null)
            {
                error = "The response did not contain a responses list.";
                return false;
            }

            Dictionary<string, SharkTankApiClient.SharkResponse> responsesByName =
                new Dictionary<string, SharkTankApiClient.SharkResponse>(StringComparer.OrdinalIgnoreCase);
            foreach (SharkTankApiClient.SharkResponse response in round.responses)
            {
                if (response == null || string.IsNullOrWhiteSpace(response.shark))
                {
                    error = "A response is missing its shark name.";
                    return false;
                }

                if (responsesByName.ContainsKey(response.shark))
                {
                    error = "The response contains a duplicate entry for " + response.shark + ".";
                    return false;
                }

                responsesByName.Add(response.shark, response);
            }

            if (useSingleAgentTestMode)
            {
                foreach (string responseName in responsesByName.Keys)
                {
                    if (!string.Equals(
                            responseName,
                            agentProfiles[0].name,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        error = "Single-agent test expected only " + agentProfiles[0].name +
                                " but the API also returned " + responseName + ".";
                        return false;
                    }
                }
            }

            JudgeFeedbackData[] combinedFeedback = useSingleAgentTestMode
                ? CreateTestFeedback(isFinalDecision ? false : currentStage == TestStage.PitchFeedback, decisionRoundIndex)
                : new JudgeFeedbackData[3];

            for (int judgeIndex = 0; judgeIndex < 3; judgeIndex++)
            {
                string sharkName = agentProfiles[judgeIndex].name;
                if (useSingleAgentTestMode && judgeIndex > 0)
                {
                    continue;
                }

                if (!responsesByName.TryGetValue(sharkName, out SharkTankApiClient.SharkResponse response))
                {
                    if (apiJudgesDecided[judgeIndex])
                    {
                        combinedFeedback[judgeIndex] = new JudgeFeedbackData(
                            sharkName,
                            0,
                            null,
                            null,
                            skipFeedback: true);
                        continue;
                    }

                    error = "The response is missing active judge " + sharkName + ".";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(response.content))
                {
                    error = "The response from " + sharkName + " has no content.";
                    return false;
                }

                string responseType = response.type?.Trim().ToLowerInvariant();
                bool isOut = responseType == "out";
                bool isOffer = isFinalDecision && responseType == "in";
                bool isQuestion = responseType == "question";
                if (!isOut && !isQuestion && responseType != "in")
                {
                    error = "The response from " + sharkName + " has an unsupported type: " + response.type + ".";
                    return false;
                }
                if (isOffer)
                {
                    collectedOffers.Add(
                        new KeyValuePair<string, string>(sharkName, ExtractOfferTerms(response.content)));
                }
                if (isFinalDecision && isQuestion)
                {
                    error = "The final-decision response from " + sharkName + " was another question.";
                    return false;
                }

                if (isOut || isOffer)
                {
                    apiJudgesDecided[judgeIndex] = true;
                }

                combinedFeedback[judgeIndex] = new JudgeFeedbackData(
                    sharkName,
                    Mathf.Clamp(response.attitude, -3, 3),
                    isOut || isOffer ? null : response.content,
                    null,
                    isOut: isOut,
                    outText: isOut ? response.content : null,
                    question: isQuestion && questionRoundsCompleted < maxQuestionRounds
                        ? BuildQuestionPrompt(response.content)
                        : null,
                    offerText: isOffer ? response.content : null,
                    hint: response.hint,
                    isApiResponse: true,
                    speechSegments: SplitApiSpeech(response.content));
            }

            feedback = combinedFeedback;
            return true;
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

        private void PlayPendingFeedback()
        {
            JudgeFeedbackData[] feedback = pendingApiFeedback;
            pendingApiFeedback = null;
            if (feedback == null || !judgeFeedbackSequence.Play(feedback, false, true))
            {
                FailApiFlow("The next agent feedback round could not be started.");
            }
        }

        private void StartFinalDecisionRequest()
        {
            if (currentStage == TestStage.FinalDecision || currentStage == TestStage.Summary)
            {
                return;
            }

            currentStage = TestStage.FinalDecision;
            if (useSingleAgentTestMode && apiJudgesDecided[0])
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

            responseCoroutine = StartCoroutine(RequestFinalDecisions());
        }

        private IEnumerator RequestFinalDecisions()
        {
            const string finalDecisionPrompt =
                "Las rondas de preguntas ya terminaron. No hagas más preguntas. Toma tu decisión final: " +
                "si haces una oferta, responde con type 'in' e incluye únicamente los términos concretos " +
                "(monto, moneda y porcentaje de la empresa) en content, sin resumen ni justificación; " +
                "si no harás una oferta, responde con type 'out' y explica por qué.";
            SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.RoundOutput>();
            yield return apiClient.SendMessage(apiSessionId, finalDecisionPrompt, result);
            if (!result.Succeeded)
            {
                FailApiFlow("Could not request final decisions: " + result.Error);
                yield break;
            }

            if (!TryBuildFeedback(result.Value, true, out JudgeFeedbackData[] feedback, out string error))
            {
                FailApiFlow("The final-decision response was unusable: " + error);
                yield break;
            }

            if (!judgeFeedbackSequence.Play(
                    feedback,
                    false,
                    true,
                    skipReturnToUserAfterOverview: true))
            {
                FailApiFlow("Final judge decisions could not be presented.");
                yield break;
            }

            responseCoroutine = null;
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
            userInputScreen.CutCameraToPose(topDownCameraPose);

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
            questionRoundsCompleted = 0;
            scriptedAgentInitialResponse = null;
            scriptedQuestionAnswers.Clear();
            summaryTextFinished = false;
            summaryContinuePressed = false;
            collectedOffers.Clear();
            acceptedJudge = null;
            acceptedOfferText = null;
            offerDecided = false;
            offerAccepted = false;
            finishEndPressed = false;
            finishRestartPressed = false;
            pendingApiFeedback = null;
            Array.Clear(apiJudgesDecided, 0, apiJudgesDecided.Length);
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
            yield return userInputScreen.MoveCameraToPose(playerCameraPose);

            if (sessionSummaryUI == null)
            {
                Debug.LogError("SimulatorController is missing its final-evaluation dialogue UI.", this);
            }
            else
            {
                yield return sessionSummaryUI.Show();
                summaryTextFinished = false;
                summaryContinuePressed = false;
                sessionSummaryUI.ShowText(
                    "Evaluación final",
                    "Los tiburones están procesando la evaluación de tu pitch y tus respuestas. Espera un momento.",
                    showArrowWhenFinished: false);
            }

            SharkTankApiClient.OperationResult<SharkTankApiClient.SummaryOutput> result =
                new SharkTankApiClient.OperationResult<SharkTankApiClient.SummaryOutput>();
            yield return apiClient.GetSummary(apiSessionId, result);
            string summaryText = null;
            if (!result.Succeeded)
            {
                summaryText = "No se pudo obtener la evaluación final del coach. " + result.Error;
                Debug.LogError(summaryText, this);
            }
            else if (!IsValidSummary(result.Value))
            {
                summaryText = "La evaluación final del coach llegó incompleta y no se puede presentar.";
                Debug.LogError(summaryText, this);
            }
            else
            {
                summaryText = BuildSummaryCategoryStats(result.Value);
            }

            if (sessionSummaryUI != null)
            {
                summaryTextFinished = false;
                sessionSummaryUI.ShowText(
                    "Resumen de desempeño",
                    summaryText,
                    showArrowWhenFinished: false);
                yield return new WaitUntil(() => summaryTextFinished);

                if (!result.Succeeded || !IsValidSummary(result.Value))
                {
                    summaryContinuePressed = false;
                    sessionSummaryUI.ShowContinue();
                    yield return new WaitUntil(() => summaryContinuePressed);
                }

                yield return sessionSummaryUI.Hide();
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

            currentStage = TestStage.Complete;
            responseCoroutine = null;
            Debug.Log("La sesión de agentes terminó.", this);
        }

        private void HandleSummaryTextFinished()
        {
            summaryTextFinished = true;
        }

        private void HandleSummaryContinuePressed()
        {
            summaryContinuePressed = true;
        }

        private void ShowQuestionRetry()
        {
            currentStage = TestStage.AnswerInput;
            bgmManager?.PlayPlayerTrack();
            userInputScreen.Show(
                "No se pudo enviar la respuesta. Inténtalo de nuevo: " + currentQuestionJudgeName,
                "Escribe tu respuesta aquí...",
                currentQuestionText,
                currentQuestionHint);
        }

        private void ShowPitchRetry()
        {
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                StartCoroutine(DiscardApiSession(apiSessionId));
                apiSessionId = null;
            }

            currentStage = TestStage.PitchInput;
            bgmManager?.PlayPlayerTrack();
            userInputScreen.Show(
                "No se pudo procesar el pitch. Inténtalo de nuevo.",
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
            if (!string.IsNullOrEmpty(apiSessionId))
            {
                StartCoroutine(DiscardApiSession(apiSessionId));
                apiSessionId = null;
            }

            currentStage = TestStage.Idle;
            responseCoroutine = null;
        }

        private void FailScriptedOfferTest(string error)
        {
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

        private static string BuildSummaryCategoryStats(SharkTankApiClient.SummaryOutput summary)
        {
            return "Coherencia: " + summary.coherence.score + "/10\n" +
                   "Formalidad: " + summary.formality.score + "/10\n" +
                   "Manejo de los tiburones: " + summary.approach.score + "/10\n" +
                   "Calidad del pitch: " + summary.pitch_quality.score + "/10";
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

            if (agentProfiles == null || agentProfiles.Length != 3)
            {
                Debug.LogWarning("SimulatorController must have exactly three API agent profiles configured.", this);
                isValid = false;
            }
            else
            {
                HashSet<string> configuredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (SharkTankApiClient.SharkSetup profile in agentProfiles)
                {
                    if (profile == null ||
                        string.IsNullOrWhiteSpace(profile.name) ||
                        profile.modifier1 < 1 ||
                        profile.modifier1 > 5 ||
                        profile.modifier2 < 1 ||
                        profile.modifier2 > 5 ||
                        !configuredNames.Add(profile.name))
                    {
                        Debug.LogWarning("SimulatorController has an invalid or duplicate API agent profile.", this);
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
                public int modifier1 = 3;
                [Range(1, 5)]
                public int modifier2 = 3;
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
                LogRequest("DELETE", url, null);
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
                LogRequest(method, url, requestBody);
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
                    LogResponse(method, url, request);
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        result.SetFailure(FormatRequestError(request));
                        yield break;
                    }

                    string responseBody = request.downloadHandler.text;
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

                    result.SetSuccess(response);
                }
            }

            private void LogRequest(string method, string url, string body)
            {
                if (!logTraffic)
                {
                    return;
                }

                Debug.Log(
                    "[SharkTank API] Request " + method + " " + url +
                    (body == null ? "\nBody: <none>" : "\nBody: " + body));
            }

            private void LogResponse(string method, string url, UnityWebRequest request)
            {
                if (!logTraffic)
                {
                    return;
                }

                string responseBody = request.downloadHandler == null
                    ? string.Empty
                    : request.downloadHandler.text;
                Debug.Log(
                    "[SharkTank API] Response " + method + " " + url +
                    " (HTTP " + request.responseCode + ", " + request.result + ")" +
                    (string.IsNullOrWhiteSpace(responseBody) ? "\nBody: <empty>" : "\nBody: " + responseBody));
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
