#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PurgeFPS.EditorTools
{
    /// <summary>
    /// Builds a default dialogue box as normal scene objects (GameObject > UI > Dialogue UI).
    /// It is only a starting point: after it is created, change anything about it in the editor.
    /// </summary>
    public static class DialogueUIBuilder
    {
        static readonly Color PanelColor = new Color(0.03f, 0.04f, 0.03f, 0.88f);
        static readonly Color AccentColor = new Color(0.2f, 1f, 0.35f, 1f);
        static readonly Color TextColor = new Color(0.92f, 0.95f, 0.92f, 1f);
        static readonly Color ChoiceColor = new Color(0.75f, 0.8f, 0.75f, 1f);

        [MenuItem("GameObject/UI/Dialogue UI", false, 2100)]
        static void CreateFromHierarchyMenu()
        {
            Create();
        }

        [MenuItem("Tools/Dialogue/Create Dialogue UI")]
        static void CreateFromToolsMenu()
        {
            Create();
        }

        static void Create()
        {
            if (TMP_Settings.instance == null)
            {
                if (EditorUtility.DisplayDialog(
                        "TextMeshPro resources needed",
                        "The dialogue box uses TextMeshPro, which needs its essential resources (default font) imported first. " +
                        "Import them now, then run this menu item again.",
                        "Import", "Cancel"))
                {
                    EditorApplication.ExecuteMenuItem("Window/TextMeshPro/Import TMP Essential Resources");
                }

                return;
            }

            DialogueManager existing = Object.FindFirstObjectByType<DialogueManager>();

            if (existing != null)
            {
                Debug.Log("[Dialogue] This scene already has a Dialogue Manager. Delete it first if you want a fresh dialogue box.", existing);
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing);
                return;
            }

            // ---------------- canvas + manager
            GameObject root = new GameObject("Dialogue UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(root, "Create Dialogue UI");

            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            DialogueManager manager = root.AddComponent<DialogueManager>();

            // ---------------- panel (grows with its content)
            RectTransform panel = NewRect("Panel", root.transform);
            panel.anchorMin = new Vector2(0.5f, 0f);
            panel.anchorMax = new Vector2(0.5f, 0f);
            panel.pivot = new Vector2(0.5f, 0f);
            panel.anchoredPosition = new Vector2(0f, 50f);
            panel.sizeDelta = new Vector2(1500f, 200f);

            Image panelImage = panel.gameObject.AddComponent<Image>();
            panelImage.color = PanelColor;

            VerticalLayoutGroup panelLayout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(36, 36, 28, 24);
            panelLayout.spacing = 12f;
            panelLayout.childControlWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childForceExpandHeight = false;

            ContentSizeFitter panelFitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            panelFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // accent bar along the top edge (ignored by the layout)
            RectTransform accent = NewRect("AccentBar", panel);
            accent.anchorMin = new Vector2(0f, 1f);
            accent.anchorMax = new Vector2(1f, 1f);
            accent.pivot = new Vector2(0.5f, 1f);
            accent.sizeDelta = new Vector2(0f, 4f);
            accent.anchoredPosition = Vector2.zero;
            Image accentImage = accent.gameObject.AddComponent<Image>();
            accentImage.color = AccentColor;
            accentImage.raycastTarget = false;
            accent.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            // speaker
            TextMeshProUGUI speaker = NewText("Speaker", panel, "SPEAKER", 34f, AccentColor, FontStyles.Bold, TextAlignmentOptions.TopLeft);

            // body
            TextMeshProUGUI body = NewText("Body", panel, "Dialogue text goes here.", 36f, TextColor, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            body.gameObject.AddComponent<LayoutElement>().minHeight = 110f;

            // choices
            RectTransform choices = NewRect("Choices", panel);
            VerticalLayoutGroup choicesLayout = choices.gameObject.AddComponent<VerticalLayoutGroup>();
            choicesLayout.spacing = 6f;
            choicesLayout.childControlWidth = true;
            choicesLayout.childControlHeight = true;
            choicesLayout.childForceExpandWidth = true;
            choicesLayout.childForceExpandHeight = false;
            choices.gameObject.AddComponent<CanvasGroup>();

            // choice template (cloned for every answer, kept inactive)
            RectTransform template = NewRect("ChoiceTemplate", choices);
            Image templateImage = template.gameObject.AddComponent<Image>();
            templateImage.color = new Color(0f, 0f, 0f, 0f);   // clear, but still catches the mouse

            HorizontalLayoutGroup templateLayout = template.gameObject.AddComponent<HorizontalLayoutGroup>();
            templateLayout.padding = new RectOffset(20, 20, 10, 10);
            templateLayout.childControlWidth = true;
            templateLayout.childControlHeight = true;
            templateLayout.childForceExpandWidth = true;
            templateLayout.childForceExpandHeight = false;

            TextMeshProUGUI choiceLabel = NewText("Label", template, "1.  Answer", 30f, ChoiceColor, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);

            RectTransform marker = NewRect("SelectedMarker", template);
            marker.anchorMin = new Vector2(0f, 0f);
            marker.anchorMax = new Vector2(0f, 1f);
            marker.pivot = new Vector2(0f, 0.5f);
            marker.sizeDelta = new Vector2(4f, 0f);
            marker.anchoredPosition = Vector2.zero;
            Image markerImage = marker.gameObject.AddComponent<Image>();
            markerImage.color = AccentColor;
            markerImage.raycastTarget = false;
            marker.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            marker.gameObject.SetActive(false);

            DialogueChoiceView choiceView = template.gameObject.AddComponent<DialogueChoiceView>();
            choiceView.background = templateImage;
            choiceView.label = choiceLabel;
            choiceView.selectedMarker = marker.gameObject;
            template.gameObject.SetActive(false);

            // hint
            TextMeshProUGUI hint = NewText("Hint", panel, "E  continue", 22f, new Color(TextColor.r, TextColor.g, TextColor.b, 0.5f),
                FontStyles.Normal, TextAlignmentOptions.TopRight);

            // ---------------- talk prompt
            RectTransform prompt = NewRect("TalkPrompt", root.transform);
            prompt.anchorMin = new Vector2(0.5f, 0f);
            prompt.anchorMax = new Vector2(0.5f, 0f);
            prompt.pivot = new Vector2(0.5f, 0f);
            prompt.anchoredPosition = new Vector2(0f, 330f);
            prompt.sizeDelta = new Vector2(400f, 60f);

            Image promptImage = prompt.gameObject.AddComponent<Image>();
            promptImage.color = PanelColor;
            promptImage.raycastTarget = false;

            HorizontalLayoutGroup promptLayout = prompt.gameObject.AddComponent<HorizontalLayoutGroup>();
            promptLayout.padding = new RectOffset(30, 30, 12, 12);
            promptLayout.childControlWidth = true;
            promptLayout.childControlHeight = true;
            promptLayout.childForceExpandWidth = false;
            promptLayout.childForceExpandHeight = false;

            ContentSizeFitter promptFitter = prompt.gameObject.AddComponent<ContentSizeFitter>();
            promptFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            promptFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TextMeshProUGUI promptLabel = NewText("PromptText", prompt, "[E] Talk", 30f, TextColor, FontStyles.Normal, TextAlignmentOptions.Center);
            prompt.gameObject.SetActive(false);

            // ---------------- wire everything to the manager
            manager.panelRoot = panel.gameObject;
            manager.speakerText = speaker;
            manager.bodyText = body;
            manager.choiceContainer = choices;
            manager.choiceTemplate = choiceView;
            manager.hintText = hint;
            manager.accentGraphics = new Graphic[] { accentImage };
            manager.promptRoot = prompt.gameObject;
            manager.promptText = promptLabel;

            // ---------------- mouse clicks need an EventSystem
            if (Object.FindFirstObjectByType<EventSystem>() == null)
            {
                GameObject es = new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
                Undo.RegisterCreatedObjectUndo(es, "Create Dialogue UI");
            }

            EditorUtility.SetDirty(manager);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            Selection.activeGameObject = root;
            Debug.Log("[Dialogue] Dialogue UI created. Everything under it is a normal object: restyle it freely. " +
                      "Panel, Choices, ChoiceTemplate and TalkPrompt are shown/hidden by the Dialogue Manager at runtime.");
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        static TextMeshProUGUI NewText(string name, Transform parent, string text, float size, Color color, FontStyles style, TextAlignmentOptions align)
        {
            RectTransform rect = NewRect(name, parent);
            TextMeshProUGUI t = rect.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }
    }
}
#endif