using FoodIsekaiZ.Gameplay;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace FoodIsekaiZ.Display.Editor
{
    // Builds the admin menu panel into the open scene once, as ordinary authored UI, so its look can be
    // edited in the scene afterwards. Running it again with a menu already there only selects it.
    public static class AdminMenuBuilder
    {
        private const string FontPath = "Assets/Fonts/Poppins-Bold SDF.asset";
        private static readonly Color PanelColor = new Color(0.07f, 0.08f, 0.12f, 1f);
        private static readonly Color ButtonColor = new Color(0.18f, 0.22f, 0.32f, 1f);
        private static readonly Color DangerColor = new Color(0.62f, 0.2f, 0.2f, 1f);
        private static readonly Color TextColor = new Color(0.94f, 0.95f, 0.98f, 1f);

        [MenuItem("Food Isekai/Create Admin Menu")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[AdminMenu] Leave Play Mode before building the admin menu.");
                return;
            }
            AdminMenu existing = Object.FindFirstObjectByType<AdminMenu>(FindObjectsInactive.Include);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                Debug.Log("[AdminMenu] The scene already has an admin menu; it was selected.");
                return;
            }

            var gameManager = Object.FindFirstObjectByType<FoodIsekaiZGameManager>(FindObjectsInactive.Include);
            var displayManager = Object.FindFirstObjectByType<DisplayManager>(FindObjectsInactive.Include);
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);

            var root = new GameObject("AdminMenu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster), typeof(AdminMenu));
            Undo.RegisterCreatedObjectUndo(root, "Create Admin Menu");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.targetDisplay = DisplayOutput.RetiredKioskDisplayIndex;
            canvas.sortingOrder = 100;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            RectTransform panel = CreateBox("Panel", root.transform, PanelColor);
            Stretch(panel, new Vector2(80f, 80f), new Vector2(-80f, -80f));

            TMP_Text title = CreateText("Title", panel, font, "FOOD ISEKAI Z  ·  ADMIN", 64f);
            Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -140f), new Vector2(0f, -40f));

            TMP_Text status = CreateText("Status", panel, font, "Status", 38f);
            status.alignment = TextAlignmentOptions.Center;
            Place(status.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -380f), new Vector2(-40f, -170f));

            RectTransform grid = new GameObject("Buttons", typeof(RectTransform), typeof(GridLayoutGroup)).GetComponent<RectTransform>();
            grid.SetParent(panel, false);
            Place(grid, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(60f, 60f), new Vector2(-60f, 500f));
            var layout = grid.GetComponent<GridLayoutGroup>();
            layout.cellSize = new Vector2(540f, 180f);
            layout.spacing = new Vector2(40f, 40f);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = 3;

            Button restart = CreateButton("RestartButton", grid, font, "RESTART GAME", DangerColor);
            Button addSmall = CreateButton("AddSmallCoinsButton", grid, font, "+100 COINS", ButtonColor);
            Button addLarge = CreateButton("AddLargeCoinsButton", grid, font, "+500 COINS", ButtonColor);
            Button skipBreak = CreateButton("SkipBreakButton", grid, font, "SKIP BREAK", ButtonColor);
            Button language = CreateButton("LanguageButton", grid, font, "SWITCH LANGUAGE", ButtonColor);

            var menuData = new SerializedObject(root.GetComponent<AdminMenu>());
            menuData.FindProperty("gameManager").objectReferenceValue = gameManager;
            menuData.FindProperty("displayManager").objectReferenceValue = displayManager;
            menuData.FindProperty("canvas").objectReferenceValue = canvas;
            menuData.FindProperty("statusText").objectReferenceValue = status;
            menuData.FindProperty("restartButton").objectReferenceValue = restart;
            menuData.FindProperty("addSmallCoinsButton").objectReferenceValue = addSmall;
            menuData.FindProperty("addLargeCoinsButton").objectReferenceValue = addLarge;
            menuData.FindProperty("skipBreakButton").objectReferenceValue = skipBreak;
            menuData.FindProperty("languageButton").objectReferenceValue = language;
            menuData.ApplyModifiedPropertiesWithoutUndo();

            if (gameManager == null) Debug.LogWarning("[AdminMenu] No game manager in the scene; assign it on AdminMenu.");
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[AdminMenu] Admin menu created on Display 3. Save the scene to keep it.");
        }

        private static RectTransform CreateBox(string name, Transform parent, Color color)
        {
            var box = new GameObject(name, typeof(RectTransform), typeof(Image));
            box.transform.SetParent(parent, false);
            box.GetComponent<Image>().color = color;
            return box.GetComponent<RectTransform>();
        }

        private static TMP_Text CreateText(string name, Transform parent, TMP_FontAsset font, string words, float size)
        {
            var textObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);
            var text = textObject.GetComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.text = words;
            text.fontSize = size;
            text.color = TextColor;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            return text;
        }

        private static Button CreateButton(string name, Transform parent, TMP_FontAsset font, string words, Color color)
        {
            RectTransform box = CreateBox(name, parent, color);
            var button = box.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            button.colors = colors;
            TMP_Text label = CreateText("Label", box, font, words, 44f);
            Stretch(label.rectTransform, Vector2.zero, Vector2.zero);
            return button;
        }

        private static void Stretch(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax) =>
            Place(rect, Vector2.zero, Vector2.one, offsetMin, offsetMax);

        private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }
    }
}
