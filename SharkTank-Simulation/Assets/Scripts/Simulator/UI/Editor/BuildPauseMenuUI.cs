using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using SharkTank.Simulator;

namespace SharkTank.UI.Editor
{
    [InitializeOnLoad]
    internal static class BuildPauseMenuUI
    {
        private const string SceneName = "SimulatorScene";
        private const string MenuRootName = "PauseMenuOverlay";
        private const string PauseButtonName = "PauseButton";

        static BuildPauseMenuUI()
        {
            EditorSceneManager.sceneOpened += HandleSceneOpened;
            EditorApplication.delayCall += BuildOpenScene;
        }

        [MenuItem("SharkTank/Build Pause Menu UI")]
        private static void BuildActiveScene()
        {
            Build(EditorSceneManager.GetActiveScene());
        }

        private static void HandleSceneOpened(UnityEngine.SceneManagement.Scene scene, OpenSceneMode mode)
        {
            if (scene.name == SceneName)
            {
                EditorApplication.delayCall += BuildOpenScene;
            }
        }

        private static void BuildOpenScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            Build(EditorSceneManager.GetActiveScene());
        }

        private static void Build(UnityEngine.SceneManagement.Scene scene)
        {
            if (scene.name != SceneName)
            {
                return;
            }

            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                Debug.LogError("No default TextMeshPro font asset is configured. Assign one in TMP Settings before building the pause menu.");
                return;
            }

            Canvas canvas = BuildUserInputScreenUI.GetSharedCanvas(scene);
            if (canvas == null)
            {
                return;
            }

            if (canvas.transform.Find(MenuRootName) != null)
            {
                return;
            }

            GameObject rootObject = CreateObject(MenuRootName, canvas.transform);
            RectTransform rootRect = rootObject.GetComponent<RectTransform>();
            StretchToParent(rootRect);

            Image overlayImage = GetOrAddComponent<Image>(rootObject);
            overlayImage.color = new Color(0f, 0f, 0f, 0.58f);
            overlayImage.raycastTarget = true;

            CanvasGroup rootGroup = GetOrAddComponent<CanvasGroup>(rootObject);
            rootGroup.alpha = 1f;
            rootGroup.interactable = true;
            rootGroup.blocksRaycasts = true;

            RectTransform panelRect = GetOrCreateRect(
                "PausePanel",
                rootObject.transform,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(720f, 590f));
            Image panelImage = GetOrAddComponent<Image>(panelRect.gameObject);
            panelImage.color = UITheme.PanelAccent;
            panelImage.raycastTarget = true;

            RectTransform backgroundRect = GetOrCreateRect(
                "PanelBackground",
                panelRect,
                Vector2.zero,
                Vector2.one,
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(-8f, -8f));
            backgroundRect.offsetMin = new Vector2(4f, 4f);
            backgroundRect.offsetMax = new Vector2(-4f, -4f);
            Image backgroundImage = GetOrAddComponent<Image>(backgroundRect.gameObject);
            backgroundImage.color = UITheme.PanelBackground;
            backgroundImage.raycastTarget = false;

            TMP_Text title = GetOrCreateText(
                "PauseTitle",
                panelRect,
                font,
                "PAUSA",
                40f,
                UITheme.TextDark,
                TextAlignmentOptions.Center,
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -52f),
                new Vector2(600f, 72f));
            title.fontStyle = FontStyles.Bold;

            Button continueButton = GetOrCreateButton(
                panelRect, "ContinueButton", "CONTINUAR", font, new Vector2(0f, 74f));
            Button restartButton = GetOrCreateButton(
                panelRect, "RestartButton", "RENAUDAR", font, new Vector2(0f, -24f));
            Button quitButton = GetOrCreateButton(
                panelRect, "QuitButton", "SALIR", font, new Vector2(0f, -122f));

            Button pauseButton = GetOrCreateButton(
                canvas.transform,
                PauseButtonName,
                "PAUSA",
                font,
                new Vector2(44f, -44f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(170f, 68f));
            pauseButton.transform.SetAsLastSibling();

            PauseMenuUI pauseMenu = GetOrAddComponent<PauseMenuUI>(rootObject);
            SerializedObject serializedPauseMenu = new SerializedObject(pauseMenu);
            serializedPauseMenu.FindProperty("rootGroup").objectReferenceValue = rootGroup;
            serializedPauseMenu.FindProperty("pauseButton").objectReferenceValue = pauseButton;
            serializedPauseMenu.FindProperty("continueButton").objectReferenceValue = continueButton;
            serializedPauseMenu.FindProperty("restartButton").objectReferenceValue = restartButton;
            serializedPauseMenu.FindProperty("quitButton").objectReferenceValue = quitButton;
            serializedPauseMenu.FindProperty("bgmManager").objectReferenceValue =
                Object.FindAnyObjectByType<BGMManager>();
            serializedPauseMenu.ApplyModifiedPropertiesWithoutUndo();

            SimulatorController controller = Object.FindAnyObjectByType<SimulatorController>();
            if (controller == null)
            {
                Debug.LogError("Could not find a SimulatorController to wire to the pause menu.", rootObject);
            }
            else
            {
                SerializedObject serializedController = new SerializedObject(controller);
                serializedController.FindProperty("pauseMenuUI").objectReferenceValue = pauseMenu;
                serializedController.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Pause menu UI built and wired in the Simulator scene.", rootObject);
        }

        private static Button GetOrCreateButton(
            Transform parent,
            string objectName,
            string label,
            TMP_FontAsset font,
            Vector2 position,
            Vector2? anchorMin = null,
            Vector2? anchorMax = null,
            Vector2? pivot = null,
            Vector2? size = null)
        {
            Vector2 min = anchorMin ?? new Vector2(0.5f, 0.5f);
            Vector2 max = anchorMax ?? min;
            Vector2 rectPivot = pivot ?? new Vector2(0.5f, 0.5f);
            RectTransform buttonRect = GetOrCreateRect(
                objectName,
                parent,
                min,
                max,
                rectPivot,
                position,
                size ?? new Vector2(430f, 76f));
            Image buttonImage = GetOrAddComponent<Image>(buttonRect.gameObject);
            buttonImage.color = UITheme.Accent;
            buttonImage.raycastTarget = true;

            Button button = GetOrAddComponent<Button>(buttonRect.gameObject);
            button.targetGraphic = buttonImage;
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = button.colors;
            colors.normalColor = UITheme.Accent;
            colors.highlightedColor = UITheme.ButtonHover;
            colors.pressedColor = UITheme.ButtonPressed;
            colors.disabledColor = UITheme.Disabled;
            button.colors = colors;

            TMP_Text text = GetOrCreateText(
                "Label",
                buttonRect,
                font,
                label,
                28f,
                UITheme.TextCream,
                TextAlignmentOptions.Center,
                Vector2.zero,
                Vector2.one,
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                Vector2.zero);
            text.fontStyle = FontStyles.Bold;
            return button;
        }

        private static TMP_Text GetOrCreateText(
            string objectName,
            Transform parent,
            TMP_FontAsset font,
            string text,
            float fontSize,
            Color color,
            TextAlignmentOptions alignment,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 size)
        {
            RectTransform rect = GetOrCreateRect(
                objectName,
                parent,
                anchorMin,
                anchorMax,
                pivot,
                anchoredPosition,
                size);
            TMP_Text textComponent = GetOrAddComponent<TextMeshProUGUI>(rect.gameObject);
            textComponent.font = font;
            textComponent.text = text;
            textComponent.fontSize = fontSize;
            textComponent.color = color;
            textComponent.alignment = alignment;
            textComponent.textWrappingMode = TextWrappingModes.Normal;
            textComponent.raycastTarget = false;
            return textComponent;
        }

        private static RectTransform GetOrCreateRect(
            string objectName,
            Transform parent,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 sizeDelta)
        {
            Transform existing = parent.Find(objectName);
            RectTransform rect = existing as RectTransform;
            if (rect == null)
            {
                rect = CreateRect(objectName, parent);
            }

            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = sizeDelta;
            return rect;
        }

        private static RectTransform CreateRect(string objectName, Transform parent)
        {
            GameObject gameObject = CreateObject(objectName, parent);
            return gameObject.GetComponent<RectTransform>();
        }

        private static GameObject CreateObject(string objectName, Transform parent)
        {
            GameObject gameObject = new GameObject(objectName, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(gameObject, "Build Pause Menu UI");
            gameObject.transform.SetParent(parent, false);
            return gameObject;
        }

        private static T GetOrAddComponent<T>(GameObject gameObject)
            where T : Component
        {
            T component = gameObject.GetComponent<T>();
            return component != null ? component : Undo.AddComponent<T>(gameObject);
        }

        private static void StretchToParent(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
