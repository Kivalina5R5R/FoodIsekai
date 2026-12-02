using System;
using System.Collections.Generic;
using System.IO;
using FoodIsekaiZ.Gameplay;
using UnityEngine;
using UnityEngine.UI;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace FoodIsekaiZ.Display
{

    // Coordinates the customer NPCs shown for each wave on the wall display.
    public sealed class FoodIsekaiZNpcWaveSpawner : MonoBehaviour, IWaveDepartureStatus
    {
        private const int DisplaySlotCount = 6;
        private const string BackLayerName = "NPCBackLayer";
        private const string MiddleLayerName = "NPCMiddleLayer";
        private const string FrontLayerName = "NPCFrontLayer";
        private const string DefaultNpcPrefabFolder = "Assets/Prefab";
        private const string DefaultNpcPrefabNamePrefix = "NPC";

        [Serializable]
        private sealed class NpcPrefabSetting
        {
            [SerializeField] private GameObject prefab;
            [SerializeField] private bool flipWhenEnteringFromLeft;
            [SerializeField] private bool flipWhenEnteringFromRight;

            public GameObject Prefab => prefab;
            public bool FlipWhenEnteringFromLeft => flipWhenEnteringFromLeft;
            public bool FlipWhenEnteringFromRight => flipWhenEnteringFromRight;

            public NpcPrefabSetting(
                GameObject prefab,
                bool flipWhenEnteringFromLeft,
                bool flipWhenEnteringFromRight)
            {
                this.prefab = prefab;
                this.flipWhenEnteringFromLeft = flipWhenEnteringFromLeft;
                this.flipWhenEnteringFromRight = flipWhenEnteringFromRight;
            }
        }

        [Header("NPC Prefab Pool")]
        [Tooltip("How every NPC is drawn: Animated plays their video clips, Still Image shows their original body sprites.")]
        [InspectorName("NPC Look")]
        [SerializeField] private NpcLook npcLook = NpcLook.Animated;
        [Tooltip("NPC prefabs are drawn without replacement during one Wave. Across Waves, prefabs with lower Power are selected first. Configure each Prefab and its entry orientation in the same list.")]
        [InspectorName("NPC Prefabs")]
        [SerializeField] private NpcPrefabSetting[] npcPrefabSettings = Array.Empty<NpcPrefabSetting>();
        [Tooltip("Folder searched recursively for NPC prefabs when the scene is validated or play mode starts in the Unity Editor.")]
        [SerializeField] private string npcPrefabFolder = DefaultNpcPrefabFolder;
        [Tooltip("Only prefab assets whose names start with this prefix are included in the automatic pool.")]
        [SerializeField] private string npcPrefabNamePrefix = DefaultNpcPrefabNamePrefix;

        [Header("NPC Entrance")]
        [Tooltip("Entrance distance from the canvas center, in canvas widths. Also sets the reference travel distance for exits.")]
        [SerializeField, Min(0.1f)] private float entranceDistanceCanvasMultiplier = 0.75f;
        [InspectorName("Walking Speed Canvas Multiplier")]
        [Tooltip("Minimum walking speed in canvas widths per second. Each NPC samples its own pace on spawn and keeps it for both entrance and exit.")]
        [SerializeField, Min(0.01f)] private float entranceSpeedCanvasMultiplier = 0.264f;
        [Tooltip("Maximum random increase above the walking speed, in percent. 40 gives each NPC a pace between 100% and 140% of the base speed.")]
        [SerializeField, Range(0f, 100f)] private float maximumWalkingSpeedIncreasePercent = 40f;
        [Tooltip("Seconds for the final short step to slow from walking speed to a complete stop.")]
        [SerializeField, Min(0.05f)] private float arrivalStoppingSeconds = 0.28f;
        [Tooltip("Distance from an inner T slot where the NPC steps forward, capped at 6% of the canvas width to keep it behind the preceding customer while passing. Blends during the stopping step and finishes before arrival.")]
        [SerializeField, Range(0.01f, 0.06f)] private float foregroundApproachDistanceCanvasMultiplier = 0.06f;
        [Tooltip("Vertical offset of the rear walking lane, in canvas pixels. Blends to zero as T2-T5 step forward without changing their final size or position.")]
        [SerializeField, Min(0f)] private float foregroundApproachRearOffsetPixels = 0f;
        [Tooltip("Minimum horizontal gap in canvas widths between NPCs entering together from the same side. The nearer slot leads.")]
        [SerializeField, Min(0f)] private float pairedEntranceSpacingCanvasMultiplier = 0.14f;
        [Tooltip("Time in seconds an NPC remains at its assigned T slot before the food UI and timer are shown.")]
        [SerializeField, Min(0f)] private float arrivalHoldDurationSeconds = 1f;

        [Header("NPC Walking Motion")]
        [Tooltip("Vertical lift in canvas pixels per walking step. The entrance stride ends on a grounded step at the destination.")]
        [SerializeField, Min(0f)] private float walkingBobHeight = 12f;
        [Tooltip("Walking cycles per second, matching Lunar's guide presentation.")]
        [SerializeField, Min(0.1f)] private float walkingBobFrequency = 2.2f;

        [Header("NPC Idle Breathing")]
        [Tooltip("Seconds for one gentle inhale and exhale while the NPC stands at its slot.")]
        [SerializeField, Min(0.2f)] private float idleBreathingCycleSeconds = 3.8f;
        [Tooltip("Height expansion of the NPC image during an inhale; its lower edge stays grounded.")]
        [SerializeField, Range(0f, 0.03f)] private float idleBreathingHeight = 0.012f;
        [Tooltip("Subtle width expansion of the NPC image during an inhale.")]
        [SerializeField, Range(0f, 0.02f)] private float idleBreathingWidth = 0.004f;
        [Tooltip("Seconds to blend breathing in after arrival and out when leaving.")]
        [SerializeField, Min(0.01f)] private float idleBreathingBlendSeconds = 0.45f;

        public bool HasNpcsAtSlots
        {
            get
            {
                for (int slotIndex = 0; slotIndex < spawnedNpcs.Length; slotIndex++)
                {
                    GameObject npc = spawnedNpcs[slotIndex];
                    if (npc != null && npc.activeInHierarchy && !npcExitingAtSlots[slotIndex]) return true;
                }
                return false;
            }
        }

        public bool HasNpcsInRestaurant
        {
            get
            {
                RectTransform canvasRect = sideCanvas != null ? sideCanvas.GetComponent<RectTransform>() : null;
                foreach (GameObject npc in spawnedNpcs)
                {
                    if (npc == null || !npc.activeInHierarchy) continue;
                    if (canvasRect == null) return true;
                    RectTransform body = FindNestedTransform(npc.transform, "Image") as RectTransform;
                    if (body == null) body = npc.transform as RectTransform;
                    if (body == null) return true;
                    if (!body.gameObject.activeInHierarchy) continue;
                    Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(canvasRect, body);
                    Rect visibleArea = canvasRect.rect;
                    if (bounds.max.x > visibleArea.xMin && bounds.min.x < visibleArea.xMax &&
                        bounds.max.y > visibleArea.yMin && bounds.min.y < visibleArea.yMax) return true;
                }
                return false;
            }
        }

        public event System.Action OrderPanelShown;
        public event System.Action EmojiShown;
        // Raised when a customer NPC appears at the entrance and starts walking in.
        public event System.Action NpcEntered;
        // Raised when a customer NPC turns to walk out of the tavern.
        public event System.Action NpcLeaving;

        [Header("NPC Emoji")]
        [Tooltip("Seconds after the food menu appears before the NPC emoji becomes visible.")]
        [SerializeField, Min(0f)] private float emojiDelayAfterMenuSeconds = 0.5f;
        [Tooltip("Seconds to show Angry at the assigned slot after an order expires, before the NPC starts leaving.")]
        [SerializeField, Min(0f)] private float angryHoldDurationSeconds = 1.5f;
        [Tooltip("Seconds to show Emoji 007 after a player delivers the wrong food.")]
        [SerializeField, Min(0f)] private float wrongFoodReactionDurationSeconds = 1.25f;

        [Header("NPC Spawn Schedule")]
        [Tooltip("Maximum number of NPCs allowed to start walking in one batch. The value is limited to 1 or 2.")]
        [SerializeField, Range(1, 2)] private int maximumNpcSpawnsPerBatch = 2;
        [Tooltip("Random minimum delay before the first NPC batch of a Wave.")]
        [SerializeField, Min(0f)] private float minimumInitialSpawnDelaySeconds = 0.35f;
        [Tooltip("Random maximum delay before the first NPC batch of a Wave.")]
        [SerializeField, Min(0f)] private float maximumInitialSpawnDelaySeconds = 1.1f;
        [Tooltip("Random minimum delay between NPC spawn batches. The next batch also waits until the previous batch reaches its slots.")]
        [SerializeField, Min(0.05f)] private float minimumBatchDelaySeconds = 2f;
        [Tooltip("Random maximum delay between NPC spawn batches. The next batch also waits until the previous batch reaches its slots.")]
        [SerializeField, Min(0.05f)] private float maximumBatchDelaySeconds = 3f;

        [Header("NPC Exit")]
        [Tooltip("Time in seconds for an NPC to turn around smoothly before leaving. The turn uses a 2D squash-and-flip motion.")]
        [SerializeField, Min(0f)] private float exitTurnDurationSeconds = 0.3f;
        [Tooltip("Small sideways lean in degrees used during the 2D turn.")]
        [SerializeField, Range(0f, 15f)] private float exitTurnLeanDegrees = 2.5f;
        [Tooltip("The narrowest width ratio reached at the middle of the 2D turn. Keep this high for a subtle flip.")]
        [SerializeField, Range(0.6f, 1f)] private float exitTurnMinimumWidth = 0.78f;
        [Tooltip("Small upward lift in canvas pixels used during the 2D turn.")]
        [SerializeField, Min(0f)] private float exitTurnLiftPixels = 2f;
        [Tooltip("Subtle vertical stretch ratio used while the NPC is compressed during the 2D turn.")]
        [SerializeField, Range(0f, 0.25f)] private float exitTurnHeightStretch = 0.02f;

        [Header("Wall Display")]
        [SerializeField] private Canvas sideCanvas;
        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [Tooltip("Optional containers. Leave empty to let the system create the layers automatically.")]
        [SerializeField] private Transform backLayer;
        [SerializeField] private Transform middleLayer;
        [SerializeField] private Transform frontLayer;

        private readonly GameObject[] spawnedNpcs = new GameObject[DisplaySlotCount];
        private readonly GameObject[] spawnedNpcPrefabs = new GameObject[DisplaySlotCount];
        private readonly Transform[] customerPanels = new Transform[DisplaySlotCount];
        private readonly CustomerPanelPresentation[] customerPanelPresentations =
            new CustomerPanelPresentation[DisplaySlotCount];
        private FoodIsekaiZGameManager subscribedGameManager;
        private readonly Vector2[] npcTargetPositions = new Vector2[DisplaySlotCount];
        private readonly Vector2[] npcMovementPositions = new Vector2[DisplaySlotCount];
        private readonly Vector2[] npcApproachStartPositions = new Vector2[DisplaySlotCount];
        private readonly float[] npcApproachElapsedSeconds = new float[DisplaySlotCount];
        private readonly float[] npcApproachDurations = new float[DisplaySlotCount];
        private readonly bool[] npcApproachingAtSlots = new bool[DisplaySlotCount];
        private readonly NpcIdleBreathing[] npcIdleBreathing = new NpcIdleBreathing[DisplaySlotCount];
        private readonly NpcVideoAnimation[] npcAnimations = new NpcVideoAnimation[DisplaySlotCount];
        private readonly NpcForegroundBlend[] npcForegroundBlends = new NpcForegroundBlend[DisplaySlotCount];
        private readonly NpcEmojiPresentation[] npcEmojiPresentations = new NpcEmojiPresentation[DisplaySlotCount];
        private readonly float[] npcEmojiReadyTimes = new float[DisplaySlotCount];
        private readonly bool[] npcOrdersExpired = new bool[DisplaySlotCount];
        private readonly float[] npcAngryUntilTimes = new float[DisplaySlotCount];
        private readonly float[] npcWrongFoodReactionUntilTimes = new float[DisplaySlotCount];
        private System.Random npcEmojiRandom;
        private readonly Vector2[] npcExitTargetPositions = new Vector2[DisplaySlotCount];
        private readonly float[] npcWalkingSpeedCanvasMultipliers = new float[DisplaySlotCount];
        private readonly float[] npcWalkPhases = new float[DisplaySlotCount];
        private readonly float[] npcWalkingElapsedSeconds = new float[DisplaySlotCount];
        private readonly float[] npcExitTurnStartTimes = new float[DisplaySlotCount];
        private readonly Vector3[] npcExitTurnStartScales = new Vector3[DisplaySlotCount];
        private readonly Quaternion[] npcExitTurnStartRotations = new Quaternion[DisplaySlotCount];
        private readonly bool[] npcArrivedAtSlots = new bool[DisplaySlotCount];
        private readonly bool[] npcExitingAtSlots = new bool[DisplaySlotCount];
        private readonly bool[] npcUiShownAtSlots = new bool[DisplaySlotCount];
        private readonly float[] npcUiReadyTimes = new float[DisplaySlotCount];
        private readonly int[] npcCustomerGenerations = new int[DisplaySlotCount];
        private readonly List<int> pendingSpawnSlots = new List<int>(DisplaySlotCount);
        private readonly List<int> spawnBatchSlots = new List<int>(2);
        private readonly List<GameObject> npcPrefabPool = new List<GameObject>();
        private readonly List<Transform> sortedNpcLayerChildren = new List<Transform>(DisplaySlotCount);
        private readonly Dictionary<GameObject, int> npcPrefabPowerByPrefab =
            new Dictionary<GameObject, int>();
        private int activeWaveNumber = -1;
        private float nextSpawnBatchTime;
        private int lastNpcSpawnBatchSize;
        private GameObject lastSpawnedNpcPrefab;
        private bool npcPoolConfigured;
        private bool npcPrefabConfigurationLogged;

#if UNITY_EDITOR
        private bool repairingNpcPrefabReferences;
#endif

        private void Awake()
        {
#if UNITY_EDITOR
            RepairNpcPrefabReferences();
#endif
            EnsureReferences();
            EnsureNpcLayers();
            CacheCustomerPanels();
            HideLegacyNpcPlaceholders();
        }

        [ContextMenu("Refresh NPC Prefab List")]
        private void RefreshNpcPrefabList()
        {
#if UNITY_EDITOR
            RepairNpcPrefabReferences();
#endif
        }

        private void Start()
        {
            EnsureReferences();
            EnsureNpcLayers();
            CacheCustomerPanels();
            SubscribeToCustomerEvents();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying || repairingNpcPrefabReferences)
            {
                return;
            }

            ClampTimingSettings();
            RepairNpcPrefabReferences();
        }
#endif

        private void OnDisable()
        {
            UnsubscribeFromCustomerEvents();
            if (!Application.isPlaying)
            {
                activeWaveNumber = -1;
                return;
            }

            ClearSpawnedNpcs();
            activeWaveNumber = -1;
            nextSpawnBatchTime = 0f;
            lastNpcSpawnBatchSize = 0;
        }

        private float presentationTime;

        private void Update()
        {
            EnsureReferences();
            SubscribeToCustomerEvents();
            if (gameManager == null || sideCanvas == null)
            {
                return;
            }

            // Start the new wave's arrivals only after the menu transition has revealed the restaurant.
            if (gameManager.IsPhasePresentationPaused) return;
            presentationTime += Time.deltaTime;

            if (gameManager.UsesMealWaves &&
                gameManager.CurrentMealWavePhase != MealWavePhase.Active &&
                gameManager.CurrentMealWavePhase != MealWavePhase.Clearing)
            {
                ClearSpawnedNpcs();
                activeWaveNumber = -1;
                return;
            }

            int waveNumber = gameManager.UsesMealWaves
                ? gameManager.CurrentWaveNumber
                : 1;
            if (waveNumber <= 0)
            {
                return;
            }

            if (activeWaveNumber != waveNumber && gameManager.CurrentMealWavePhase != MealWavePhase.Clearing)
            {
                BeginWave(waveNumber);
            }

            SynchronizeNpcSlots();
            AnimateNpcArrivals();
        }

        private void BeginWave(int waveNumber)
        {
            ClearSpawnedNpcs();
            BuildAvailablePrefabPool();
            activeWaveNumber = waveNumber;
            lastNpcSpawnBatchSize = 0;
            nextSpawnBatchTime = presentationTime + GetRandomDelay(
                minimumInitialSpawnDelaySeconds,
                maximumInitialSpawnDelaySeconds);
        }

        private void BuildAvailablePrefabPool()
        {
            npcPrefabPool.Clear();
            npcPoolConfigured = false;
            npcPrefabConfigurationLogged = false;

            if (npcPrefabSettings == null)
            {
                LogNpcPrefabConfigurationError();
                return;
            }

            var uniquePrefabs = new HashSet<GameObject>();
            for (int i = 0; i < npcPrefabSettings.Length; i++)
            {
                NpcPrefabSetting setting = npcPrefabSettings[i];
                GameObject prefab = setting != null ? setting.Prefab : null;
                if (!IsUsableNpcPrefab(prefab) || !uniquePrefabs.Add(prefab))
                {
                    continue;
                }

                npcPrefabPool.Add(prefab);
            }

            npcPoolConfigured = npcPrefabPool.Count > 0;
            if (!npcPoolConfigured)
            {
                LogNpcPrefabConfigurationError();
            }
        }

        private void SynchronizeNpcSlots()
        {
            pendingSpawnSlots.Clear();
            for (int slotIndex = 0; slotIndex < spawnedNpcs.Length; slotIndex++)
            {
                ArenaSlot2D slot = gameManager.GetCustomerSlot(slotIndex);
                UpdateNpcEmoji(slotIndex, slot);
                // Completing keeps the NPC at its slot. The money becomes available
                // after the success celebration, allowing the NPC to leave.
                bool shouldHaveNpc = slot != null && slot.HasCustomer;
                if (!shouldHaveNpc)
                {
                    if (spawnedNpcs[slotIndex] != null && !npcExitingAtSlots[slotIndex])
                    {
                        BeginNpcExit(slotIndex);
                    }

                    continue;
                }

                if (spawnedNpcs[slotIndex] != null)
                {
                    if (!npcExitingAtSlots[slotIndex] &&
                        slot.CustomerGeneration != npcCustomerGenerations[slotIndex])
                    {
                        BeginNpcExit(slotIndex);
                    }

                    continue;
                }

                if (customerPanelPresentations[slotIndex] == null ||
                    !customerPanelPresentations[slotIndex].IsCelebrating)
                {
                    pendingSpawnSlots.Add(slotIndex);
                }
            }

            if (gameManager.UsesMealWaves && gameManager.CurrentMealWavePhase == MealWavePhase.Clearing) return;
            // Customers assigned before last call stay outside once the pre-break window begins.
            if (gameManager.IsNewCustomerEntryClosed) return;

            if (pendingSpawnSlots.Count == 0 ||
                presentationTime < nextSpawnBatchTime ||
                HasNpcEntrancesInProgress())
            {
                return;
            }

            if (!npcPoolConfigured)
            {
                LogNpcPrefabConfigurationError();
                return;
            }

            int maximumBatchSize = lastNpcSpawnBatchSize >= 2
                ? 1
                : Mathf.Clamp(maximumNpcSpawnsPerBatch, 1, 2);
            int batchSize = Mathf.Min(
                UnityEngine.Random.Range(1, maximumBatchSize + 1),
                pendingSpawnSlots.Count);
            spawnBatchSlots.Clear();
            for (int i = 0; i < batchSize; i++)
            {
                int pendingIndex = UnityEngine.Random.Range(0, pendingSpawnSlots.Count);
                int slotIndex = pendingSpawnSlots[pendingIndex];
                pendingSpawnSlots.RemoveAt(pendingIndex);
                spawnBatchSlots.Add(slotIndex);
            }

            // Send the nearer customer first when a pair shares an entrance,
            // so the farther customer starts behind it even when their paces differ.
            spawnBatchSlots.Sort((left, right) => GetNpcDepthOrder(right).CompareTo(GetNpcDepthOrder(left)));
            int spawnedCount = 0;
            for (int i = 0; i < spawnBatchSlots.Count; i++)
            {
                int slotIndex = spawnBatchSlots[i];
                if (SpawnNpcAtSlot(slotIndex))
                {
                    spawnedCount++;
                }
            }

            if (spawnedCount > 0)
            {
                lastNpcSpawnBatchSize = spawnedCount;
                nextSpawnBatchTime = presentationTime + GetRandomDelay(
                    minimumBatchDelaySeconds,
                    maximumBatchDelaySeconds);
            }
        }

        private bool HasNpcEntrancesInProgress()
        {
            for (int slotIndex = 0; slotIndex < spawnedNpcs.Length; slotIndex++)
            {
                if (spawnedNpcs[slotIndex] != null &&
                    !npcArrivedAtSlots[slotIndex] &&
                    !npcExitingAtSlots[slotIndex])
                {
                    return true;
                }
            }

            return false;
        }

        private bool SpawnNpcAtSlot(int slotIndex)
        {
            SetCustomerPanelVisible(slotIndex, false);
            GameObject prefab = DrawNextNpcPrefab(slotIndex);
            if (prefab == null)
            {
                return false;
            }

            Transform prefabTransform;
            string prefabName;
            try
            {
                prefabName = prefab.name;
                prefabTransform = prefab.transform;
            }
            catch (MissingReferenceException)
            {
                LogNpcPrefabConfigurationError();
                return false;
            }

            if (prefabTransform == null)
            {
                LogNpcPrefabConfigurationError();
                return false;
            }

            Transform finalLayer = GetNpcFinalLayer(prefabName);
            Transform movementLayer = backLayer;
            if (finalLayer == null || movementLayer == null)
            {
                Debug.LogWarning(
                    $"[{nameof(FoodIsekaiZNpcWaveSpawner)}] NPC layer is missing; cannot spawn '{prefabName}'.",
                    this);
                return false;
            }

            // Start behind settled NPCs; inner slots step forward only near their destination.
            Transform instanceTransform = Instantiate(prefabTransform, movementLayer, false);
            GameObject instance = instanceTransform.gameObject;
            instance.name = prefabName;
            if (!AlignNpcToDisplaySlot(instance, slotIndex))
            {
                Destroy(instance);
                return false;
            }

            ApplyNpcEntranceOrientation(instance, slotIndex, prefab);
            PlaceNpcAtEntrance(instance, slotIndex);
            InitializeNpcEmoji(instance, slotIndex);
            RectTransform visualBody = FindNestedTransform(instance.transform, "Image") as RectTransform;
            if (visualBody != null)
            {
                NpcIdleBreathing breathing = instance.AddComponent<NpcIdleBreathing>();
                breathing.Initialize(visualBody, idleBreathingCycleSeconds, idleBreathingHeight,
                    idleBreathingWidth, idleBreathingBlendSeconds,
                    npcWalkPhases[slotIndex] / (Mathf.PI * 2f),
                    FindDirectChild(instance.transform, "Emoji") as RectTransform);
                npcIdleBreathing[slotIndex] = breathing;
            }

            // Prefabs with video animation walk in; others keep their single body sprite.
            NpcVideoAnimation spriteAnimation = instance.GetComponent<NpcVideoAnimation>();
            npcAnimations[slotIndex] = spriteAnimation;
            if (spriteAnimation != null)
            {
                spriteAnimation.SetLook(npcLook);
                spriteAnimation.SetWalking(true);
                npcIdleBreathing[slotIndex]?.SetLiftSource(spriteAnimation);
            }

            spawnedNpcs[slotIndex] = instance;
            spawnedNpcPrefabs[slotIndex] = prefab;
            BeginNpcForegroundApproach(slotIndex, instance.transform as RectTransform, visualBody, finalLayer);
            ArenaSlot2D customerSlot = gameManager.GetCustomerSlot(slotIndex);
            npcCustomerGenerations[slotIndex] = customerSlot?.CustomerGeneration ?? 0;
            PlayerSessionLog.RecordCustomer(gameManager.CurrentWaveName,
                customerSlot != null ? customerSlot.SlotId : $"C{slotIndex + 1}", prefabName, customerSlot);
            IncreaseNpcPrefabPower(prefab);
            SortNpcLayerChildren(movementLayer);
            NpcEntered?.Invoke();
            return true;
        }

        private void SortNpcLayerChildren(Transform layer)
        {
            sortedNpcLayerChildren.Clear();
            for (int i = 0; i < layer.childCount; i++)
            {
                Transform child = layer.GetChild(i);
                if (GetSpawnedNpcSlotIndex(child.gameObject) >= 0)
                {
                    sortedNpcLayerChildren.Add(child);
                }
            }

            sortedNpcLayerChildren.Sort((left, right) =>
                GetNpcDepthOrder(GetSpawnedNpcSlotIndex(left.gameObject)).CompareTo(
                    GetNpcDepthOrder(GetSpawnedNpcSlotIndex(right.gameObject))));
            for (int i = 0; i < sortedNpcLayerChildren.Count; i++)
            {
                sortedNpcLayerChildren[i].SetSiblingIndex(i);
            }
        }

        private int GetSpawnedNpcSlotIndex(GameObject instance)
        {
            for (int i = 0; i < spawnedNpcs.Length; i++)
            {
                if (spawnedNpcs[i] == instance ||
                    (npcForegroundBlends[i] != null && npcForegroundBlends[i].ForegroundRoot == instance))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int GetNpcDepthOrder(int slotIndex)
        {
            int slotsPerSide = DisplaySlotCount / 2;
            return slotIndex < slotsPerSide
                ? slotsPerSide - 1 - slotIndex
                : slotIndex;
        }

        private void BeginNpcExit(int slotIndex)
        {
            if (IsNpcShowingAngryHold(slotIndex))
            {
                return;
            }

            CustomerPanelPresentation presentation = customerPanelPresentations[slotIndex];
            if (presentation != null && presentation.IsCelebrating)
            {
                return;
            }

            RectTransform canvasRect = sideCanvas.GetComponent<RectTransform>();
            if (canvasRect == null)
            {
                DestroyNpcAtSlot(slotIndex);
                return;
            }

            // A customer can leave during entry. Keep its current lane height when cancelling the blend.
            if (npcForegroundBlends[slotIndex] != null)
            {
                npcMovementPositions[slotIndex] += Vector2.up * npcForegroundBlends[slotIndex].RearLaneOffset;
                ClearNpcForegroundApproach(slotIndex);
            }

            float exitDistance = Mathf.Max(
                1f,
                canvasRect.rect.width * entranceDistanceCanvasMultiplier);
            float direction = slotIndex < DisplaySlotCount / 2 ? -1f : 1f;
            npcExitTargetPositions[slotIndex] = npcTargetPositions[slotIndex] +
                new Vector2(direction * exitDistance, 0f);
            npcExitingAtSlots[slotIndex] = true;
            npcArrivedAtSlots[slotIndex] = false;
            npcApproachingAtSlots[slotIndex] = false;
            npcIdleBreathing[slotIndex]?.EndIdle();
            if (npcAnimations[slotIndex] != null)
            {
                npcAnimations[slotIndex].SetWalking(true);
            }
            if (!npcOrdersExpired[slotIndex])
            {
                npcEmojiPresentations[slotIndex]?.Hide();
            }
            npcUiShownAtSlots[slotIndex] = false;
            npcUiReadyTimes[slotIndex] = 0f;
            SetCustomerPanelVisible(slotIndex, false);
            RectTransform npcRect = spawnedNpcs[slotIndex].GetComponent<RectTransform>();
            if (npcRect != null)
            {
                // The turn starts upright, rather than retaining the lean of an interrupted step.
                npcRect.localRotation = Quaternion.identity;
                npcWalkPhases[slotIndex] = 0f;
                npcWalkingElapsedSeconds[slotIndex] = 0f;
                npcExitTurnStartTimes[slotIndex] = presentationTime;
                npcExitTurnStartScales[slotIndex] = npcRect.localScale;
                npcExitTurnStartRotations[slotIndex] = npcRect.localRotation;
            }

            MoveNpcToExitLayer(slotIndex);
            NpcLeaving?.Invoke();
        }

        private bool AnimateNpcExitTurn(int slotIndex, RectTransform npcRect)
        {
            float turnDuration = Mathf.Max(0f, exitTurnDurationSeconds);
            Vector3 startScale = npcExitTurnStartScales[slotIndex];
            float startScaleX = Mathf.Max(0.0001f, Mathf.Abs(startScale.x));
            float startScaleXSign = startScale.x < 0f ? -1f : 1f;
            if (turnDuration <= 0f)
            {
                startScale.x = -startScaleX * startScaleXSign;
                npcRect.localScale = startScale;
                npcRect.localRotation = npcExitTurnStartRotations[slotIndex];
                return true;
            }

            float turnProgress = Mathf.Clamp01(
                (presentationTime - npcExitTurnStartTimes[slotIndex]) / turnDuration);
            float collapseProgress = Mathf.Sin(turnProgress * Mathf.PI);
            float easedCollapseProgress = Mathf.SmoothStep(0f, 1f, collapseProgress);
            float widthRatio = Mathf.Lerp(
                1f,
                Mathf.Clamp(exitTurnMinimumWidth, 0.6f, 1f),
                easedCollapseProgress);
            float heightRatio = 1f +
                Mathf.Clamp01(exitTurnHeightStretch) * easedCollapseProgress;
            float scaleXSign = turnProgress < 0.5f
                ? startScaleXSign
                : -startScaleXSign;
            startScale.x = startScaleX * widthRatio * scaleXSign;
            startScale.y *= heightRatio;
            npcRect.localScale = startScale;

            float exitDirection = slotIndex < DisplaySlotCount / 2 ? -1f : 1f;
            float lean = collapseProgress * exitTurnLeanDegrees * exitDirection;
            npcRect.localRotation = npcExitTurnStartRotations[slotIndex] *
                Quaternion.Euler(0f, 0f, lean);
            return turnProgress >= 1f;
        }

        private void AnimateNpcExit(int slotIndex, float movementSpeed)
        {
            GameObject instance = spawnedNpcs[slotIndex];
            if (instance == null)
            {
                npcExitingAtSlots[slotIndex] = false;
                return;
            }

            RectTransform npcRect = instance.GetComponent<RectTransform>();
            if (npcRect == null)
            {
                DestroyNpcAtSlot(slotIndex);
                return;
            }

            bool turnCompleted = AnimateNpcExitTurn(slotIndex, npcRect);
            if (!turnCompleted)
            {
                float turnLift = Mathf.Sin(
                    Mathf.Clamp01(
                        (presentationTime - npcExitTurnStartTimes[slotIndex]) /
                        Mathf.Max(0.05f, exitTurnDurationSeconds)) * Mathf.PI) *
                    Mathf.Max(0f, exitTurnLiftPixels);
                npcRect.anchoredPosition = npcMovementPositions[slotIndex] +
                    Vector2.up * turnLift;
                return;
            }

            Vector2 previousPosition = npcMovementPositions[slotIndex];
            npcWalkingElapsedSeconds[slotIndex] += Time.deltaTime;
            Vector2 exitPosition = Vector2.MoveTowards(
                previousPosition,
                npcExitTargetPositions[slotIndex],
                movementSpeed * Time.deltaTime);
            npcMovementPositions[slotIndex] = exitPosition;
            if (Vector2.Distance(exitPosition, npcExitTargetPositions[slotIndex]) <= 0.01f)
            {
                npcRect.anchoredPosition = npcExitTargetPositions[slotIndex];
                DestroyNpcAtSlot(slotIndex);
                return;
            }

            ApplyNpcWalkingPose(slotIndex, npcRect, movementSpeed);
        }

        private void AnimateNpcArrivals()
        {
            RectTransform canvasRect = sideCanvas.GetComponent<RectTransform>();
            if (canvasRect == null)
            {
                return;
            }

            float stoppingDuration = Mathf.Max(0.05f, arrivalStoppingSeconds);
            for (int slotIndex = 0; slotIndex < spawnedNpcs.Length; slotIndex++)
            {
                if (spawnedNpcs[slotIndex] == null)
                {
                    continue;
                }

                float movementSpeed = Mathf.Max(1f,
                    canvasRect.rect.width * npcWalkingSpeedCanvasMultipliers[slotIndex]);
                if (npcExitingAtSlots[slotIndex])
                {
                    AnimateNpcExit(slotIndex, movementSpeed);
                    continue;
                }

                if (npcOrdersExpired[slotIndex])
                {
                    // The slot may already belong to the next generation. Keep its
                    // timer/UI untouched while the expired NPC finishes showing Angry.
                    if (!IsNpcShowingAngryHold(slotIndex))
                    {
                        BeginNpcExit(slotIndex);
                    }
                    continue;
                }

                if (npcArrivedAtSlots[slotIndex])
                {
                    if (!npcUiShownAtSlots[slotIndex] && presentationTime >= npcUiReadyTimes[slotIndex])
                    {
                        ShowNpcUi(slotIndex);
                    }

                    continue;
                }

                RectTransform npcRect = spawnedNpcs[slotIndex].GetComponent<RectTransform>();
                if (npcRect == null)
                {
                    MarkNpcArrived(slotIndex);
                    continue;
                }

                AnimateNpcArrival(slotIndex, npcRect, movementSpeed, stoppingDuration, Time.deltaTime);
            }
        }

        private void AnimateNpcArrival(int slotIndex, RectTransform npcRect,
            float movementSpeed, float stoppingDuration, float deltaSeconds)
        {
            if (deltaSeconds <= 0f)
            {
                return;
            }

            npcWalkingElapsedSeconds[slotIndex] += deltaSeconds;
            float nearTargetDistance = 0.5f * movementSpeed * stoppingDuration;
            float remainingFrameSeconds = Mathf.Max(0f, deltaSeconds);
            if (!npcApproachingAtSlots[slotIndex])
            {
                float distanceToTarget = Vector2.Distance(
                    npcMovementPositions[slotIndex], npcTargetPositions[slotIndex]);
                // Split the frame at the start of the stopping zone, so entering it
                // preserves the incoming velocity even at a low frame rate.
                float farWalkSeconds = Mathf.Min(remainingFrameSeconds,
                    Mathf.Max(0f, distanceToTarget - nearTargetDistance) / movementSpeed);
                npcMovementPositions[slotIndex] = Vector2.MoveTowards(
                    npcMovementPositions[slotIndex], npcTargetPositions[slotIndex],
                    movementSpeed * farWalkSeconds);
                remainingFrameSeconds -= farWalkSeconds;
                if (distanceToTarget - movementSpeed * farWalkSeconds <= nearTargetDistance + 0.01f)
                {
                    BeginNpcFinalApproach(slotIndex, movementSpeed, stoppingDuration);
                }
                else if (npcAnimations[slotIndex] != null)
                {
                    // Time the walk clip so the NPC stops on the step that matches its idle pose.
                    float cruiseSeconds = (distanceToTarget - movementSpeed * farWalkSeconds - nearTargetDistance) /
                        movementSpeed;
                    npcAnimations[slotIndex].SteerWalkToStop(cruiseSeconds, stoppingDuration, 1f);
                    npcAnimations[slotIndex].PrepareToStop(cruiseSeconds + stoppingDuration);
                }
            }

            if (npcApproachingAtSlots[slotIndex])
            {
                npcApproachElapsedSeconds[slotIndex] += remainingFrameSeconds;
                float progress = Mathf.Clamp01(npcApproachElapsedSeconds[slotIndex] /
                    npcApproachDurations[slotIndex]);
                float remaining = 1f - progress;
                // A short, constant deceleration preserves the incoming speed
                // and reaches zero exactly, without a long easing tail.
                float easedProgress = 1f - remaining * remaining;
                npcMovementPositions[slotIndex] = Vector2.Lerp(
                    npcApproachStartPositions[slotIndex], npcTargetPositions[slotIndex], easedProgress);
                // The speed falls in step with the remaining share, so the walk clip slows with it.
                if (npcAnimations[slotIndex] != null)
                {
                    npcAnimations[slotIndex].SetWalkPace(remaining);
                    npcAnimations[slotIndex].SteerWalkToStop(0f, npcApproachDurations[slotIndex], remaining);
                    npcAnimations[slotIndex].PrepareToStop(npcApproachDurations[slotIndex] * remaining);
                }
                if (progress >= 1f)
                {
                    npcRect.anchoredPosition = npcTargetPositions[slotIndex];
                    MarkNpcArrived(slotIndex);
                    return;
                }
            }

            UpdateNpcForegroundApproach(slotIndex, nearTargetDistance);
            ApplyNpcWalkingPose(slotIndex, npcRect, movementSpeed);
        }

        private void ApplyNpcWalkingPose(int slotIndex, RectTransform npcRect, float movementSpeed)
        {
            // Match Lunar: constant cadence, a soft first step, and a smooth landing at the stop.
            Vector2 destination = npcExitingAtSlots[slotIndex]
                ? npcExitTargetPositions[slotIndex] : npcTargetPositions[slotIndex];
            float remainingDistance = Vector2.Distance(npcMovementPositions[slotIndex], destination);
            float phase = -remainingDistance / Mathf.Max(1f, movementSpeed) * walkingBobFrequency * Mathf.PI * 2f;
            npcWalkPhases[slotIndex] = phase;
            float walkingBobOffset = (0.5f - 0.5f * Mathf.Cos(phase)) * walkingBobHeight;
            walkingBobOffset *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(npcWalkingElapsedSeconds[slotIndex] / 0.2f));
            if (!npcExitingAtSlots[slotIndex] && npcApproachingAtSlots[slotIndex])
            {
                float progress = npcApproachElapsedSeconds[slotIndex] / Mathf.Max(0.0001f, npcApproachDurations[slotIndex]);
                walkingBobOffset *= 1f - Mathf.SmoothStep(0f, 1f, progress);
            }
            NpcForegroundBlend foregroundBlend = npcForegroundBlends[slotIndex];
            float laneOffset = foregroundBlend != null ? foregroundBlend.RearLaneOffset : 0f;
            npcRect.anchoredPosition = npcMovementPositions[slotIndex] + Vector2.up * (walkingBobOffset + laneOffset);
            foregroundBlend?.SynchronizePose();
        }

        private void BeginNpcForegroundApproach(int slotIndex, RectTransform npcRect,
            RectTransform visualBody, Transform finalLayer)
        {
            // Rear NPCs remain behind; the other tiers blend into their own destination layer.
            if (slotIndex <= 0 || slotIndex >= DisplaySlotCount - 1 || finalLayer == backLayer ||
                finalLayer == null ||
                npcRect == null || visualBody == null)
            {
                return;
            }

            Image npcImage = visualBody.GetComponent<Image>();
            RectTransform canvasRect = sideCanvas.GetComponent<RectTransform>();
            if (npcImage == null || canvasRect == null)
            {
                return;
            }

            float canvasWidth = canvasRect.rect.width;
            // Keep the forward step close to the destination, including scenes with the old
            // 0.18 setting. A faster walking pace must not widen this zone into the preceding slot.
            float startDistance = canvasWidth * Mathf.Clamp(foregroundApproachDistanceCanvasMultiplier, 0.01f, 0.06f);
            NpcForegroundBlend blend = npcRect.gameObject.AddComponent<NpcForegroundBlend>();
            NpcVideoAnimation spriteAnimation = npcAnimations[slotIndex];
            blend.Initialize(npcRect, npcImage, finalLayer, startDistance,
                Mathf.Max(0f, foregroundApproachRearOffsetPixels),
                spriteAnimation != null ? spriteAnimation.FrameImage : null);
            npcForegroundBlends[slotIndex] = blend;
            npcRect.anchoredPosition += Vector2.up * blend.RearLaneOffset;
            blend.SynchronizePose();
            SortNpcLayerChildren(finalLayer);
        }

        private void UpdateNpcForegroundApproach(int slotIndex, float stoppingDistance)
        {
            NpcForegroundBlend blend = npcForegroundBlends[slotIndex];
            if (blend == null)
            {
                return;
            }

            float remainingDistance = Vector2.Distance(npcMovementPositions[slotIndex], npcTargetPositions[slotIndex]);
            // Use the braking step to finish the blend smoothly while there is still
            // distance left to walk, rather than requiring an early foreground handoff.
            float completionDistance = Mathf.Min(stoppingDistance * 0.2f, blend.ApproachStartDistance * 0.25f);
            float progress = Mathf.Clamp01((blend.ApproachStartDistance - remainingDistance) /
                Mathf.Max(0.0001f, blend.ApproachStartDistance - completionDistance));
            blend.SetProgress(Mathf.SmoothStep(0f, 1f, progress));
            if (progress >= 1f)
            {
                // The foreground image is already fully visible; replacing it now causes no layer pop at arrival.
                MoveNpcToFinalLayer(slotIndex);
                ClearNpcForegroundApproach(slotIndex);
            }
        }

        private void ClearNpcForegroundApproach(int slotIndex)
        {
            NpcForegroundBlend blend = npcForegroundBlends[slotIndex];
            npcForegroundBlends[slotIndex] = null;
            if (blend == null)
            {
                return;
            }

            blend.Clear();
            Destroy(blend);
        }

        private void BeginNpcFinalApproach(int slotIndex, float incomingSpeed, float stoppingDuration)
        {
            Vector2 startPosition = npcMovementPositions[slotIndex];
            float distance = Mathf.Max(0.0001f, Vector2.Distance(startPosition, npcTargetPositions[slotIndex]));
            float duration = Mathf.Min(stoppingDuration, 2f * distance / incomingSpeed);
            npcApproachStartPositions[slotIndex] = startPosition;
            npcApproachElapsedSeconds[slotIndex] = 0f;
            npcApproachDurations[slotIndex] = duration;
            npcApproachingAtSlots[slotIndex] = true;
        }

        private void MarkNpcArrived(int slotIndex)
        {
            npcArrivedAtSlots[slotIndex] = true;
            npcApproachingAtSlots[slotIndex] = false;
            npcExitingAtSlots[slotIndex] = false;
            npcMovementPositions[slotIndex] = npcTargetPositions[slotIndex];
            npcWalkPhases[slotIndex] = 0f;
            if (spawnedNpcs[slotIndex] != null)
            {
                spawnedNpcs[slotIndex].transform.localRotation = Quaternion.identity;
            }
            MoveNpcToFinalLayer(slotIndex);
            ClearNpcForegroundApproach(slotIndex);
            npcIdleBreathing[slotIndex]?.BeginIdle();
            if (npcAnimations[slotIndex] != null)
            {
                npcAnimations[slotIndex].SetWalking(false);
            }
            npcUiShownAtSlots[slotIndex] = false;
            npcUiReadyTimes[slotIndex] = presentationTime + Mathf.Max(0f, arrivalHoldDurationSeconds);
            SetCustomerPanelVisible(slotIndex, false);
        }

        private void MoveNpcToFinalLayer(int slotIndex)
        {
            GameObject instance = spawnedNpcs[slotIndex];
            if (instance == null)
            {
                return;
            }

            Transform finalLayer = GetNpcFinalLayer(instance.name);
            MoveNpcToLayer(slotIndex, finalLayer);
        }

        private void MoveNpcToExitLayer(int slotIndex)
        {
            bool exitsFromOuterSlot = slotIndex == 0 || slotIndex == DisplaySlotCount - 1;
            MoveNpcToLayer(slotIndex, exitsFromOuterSlot ? frontLayer : backLayer);
        }

        private void MoveNpcToLayer(int slotIndex, Transform targetLayer)
        {
            GameObject instance = spawnedNpcs[slotIndex];
            if (instance == null)
            {
                return;
            }

            Transform currentLayer = instance.transform.parent;
            if (targetLayer == null || currentLayer == targetLayer)
            {
                return;
            }

            RectTransform instanceRect = instance.GetComponent<RectTransform>();
            Vector2 anchoredPosition = instanceRect != null
                ? instanceRect.anchoredPosition
                : Vector2.zero;
            instance.transform.SetParent(targetLayer, false);
            if (instanceRect != null)
            {
                instanceRect.anchoredPosition = anchoredPosition;
            }

            if (currentLayer != null)
            {
                SortNpcLayerChildren(currentLayer);
            }

            SortNpcLayerChildren(targetLayer);
        }

        private void ShowNpcUi(int slotIndex)
        {
            if (npcUiShownAtSlots[slotIndex]) return;
            npcUiShownAtSlots[slotIndex] = true;
            SetCustomerPanelVisible(slotIndex, true);
            npcEmojiReadyTimes[slotIndex] = presentationTime + Mathf.Max(0f, emojiDelayAfterMenuSeconds);
            StartCustomerTimerForSlot(slotIndex);
            OrderPanelShown?.Invoke();
        }

        private void StartCustomerTimerForSlot(int slotIndex)
        {
            ArenaSlot2D slot = gameManager.GetCustomerSlot(slotIndex);
            slot?.StartCustomerTimer();
        }

        private GameObject DrawNextNpcPrefab(int slotIndex)
        {
            int lowestPower = int.MaxValue;
            int lowestPowerPrefabCount = 0;
            bool lastPrefabHasLowestPower = false;
            for (int i = 0; i < npcPrefabPool.Count; i++)
            {
                GameObject prefab = npcPrefabPool[i];
                if (!CanSpawnNpcPrefabAtSlot(prefab, slotIndex))
                {
                    continue;
                }

                int power = GetNpcPrefabPower(prefab);
                if (power < lowestPower)
                {
                    lowestPower = power;
                    lowestPowerPrefabCount = 1;
                    lastPrefabHasLowestPower = prefab == lastSpawnedNpcPrefab;
                }
                else if (power == lowestPower)
                {
                    lowestPowerPrefabCount++;
                    lastPrefabHasLowestPower |= prefab == lastSpawnedNpcPrefab;
                }
            }

            if (lowestPowerPrefabCount == 0)
            {
                return null;
            }

            // Avoid an immediate repeat when another prefab has the same lowest Power.
            bool excludeLastSpawnedPrefab = lastPrefabHasLowestPower && lowestPowerPrefabCount > 1;
            int selectablePrefabCount = excludeLastSpawnedPrefab
                ? lowestPowerPrefabCount - 1
                : lowestPowerPrefabCount;
            int selectedPrefabIndex = UnityEngine.Random.Range(0, selectablePrefabCount);
            for (int i = 0; i < npcPrefabPool.Count; i++)
            {
                GameObject prefab = npcPrefabPool[i];
                if (!CanSpawnNpcPrefabAtSlot(prefab, slotIndex))
                {
                    continue;
                }

                if (GetNpcPrefabPower(prefab) != lowestPower ||
                    (excludeLastSpawnedPrefab && prefab == lastSpawnedNpcPrefab))
                {
                    continue;
                }

                if (selectedPrefabIndex == 0)
                {
                    return prefab;
                }

                selectedPrefabIndex--;
            }

            return null;
        }

        private bool CanSpawnNpcPrefabAtSlot(GameObject prefab, int slotIndex)
        {
            if (!IsUsableNpcPrefab(prefab) || IsNpcPrefabInUse(prefab))
            {
                return false;
            }

            return !IsBackLayerPrefabName(prefab.name) ||
                (!IsBackLayerNpcAtSlot(slotIndex - 1) && !IsBackLayerNpcAtSlot(slotIndex + 1));
        }

        private bool IsBackLayerNpcAtSlot(int slotIndex)
        {
            // Entering and departing NPCs still reserve their slot until their instance is removed.
            return slotIndex >= 0 && slotIndex < spawnedNpcs.Length &&
                spawnedNpcs[slotIndex] != null && IsBackLayerPrefabName(spawnedNpcs[slotIndex].name);
        }

        private int GetNpcPrefabPower(GameObject prefab)
        {
            if (prefab == null)
            {
                return int.MaxValue;
            }

            return npcPrefabPowerByPrefab.TryGetValue(prefab, out int power)
                ? power
                : 0;
        }

        private void IncreaseNpcPrefabPower(GameObject prefab)
        {
            if (prefab == null)
            {
                return;
            }

            int nextPower = GetNpcPrefabPower(prefab) + 1;
            npcPrefabPowerByPrefab[prefab] = nextPower;
            lastSpawnedNpcPrefab = prefab;
        }

        [ContextMenu("Reset NPC Power")]
        private void ResetNpcPower()
        {
            npcPrefabPowerByPrefab.Clear();
            lastSpawnedNpcPrefab = null;
        }

        private bool IsNpcPrefabInUse(GameObject prefab)
        {
            for (int slotIndex = 0; slotIndex < spawnedNpcPrefabs.Length; slotIndex++)
            {
                if (spawnedNpcs[slotIndex] != null &&
                    spawnedNpcPrefabs[slotIndex] == prefab)
                {
                    return true;
                }
            }

            return false;
        }

        private void ApplyNpcEntranceOrientation(GameObject instance, int slotIndex, GameObject prefab)
        {
            bool enteringFromLeft = slotIndex < DisplaySlotCount / 2;
            if (!ShouldFlipForEntry(prefab, enteringFromLeft))
            {
                return;
            }

            RectTransform instanceRect = instance.GetComponent<RectTransform>();
            if (instanceRect == null)
            {
                return;
            }

            Vector3 scale = instanceRect.localScale;
            instanceRect.localScale = new Vector3(-scale.x, scale.y, scale.z);
        }

        private bool ShouldFlipForEntry(GameObject prefab, bool enteringFromLeft)
        {
            if (npcPrefabSettings == null)
            {
                return false;
            }

            for (int i = 0; i < npcPrefabSettings.Length; i++)
            {
                NpcPrefabSetting setting = npcPrefabSettings[i];
                if (setting != null && setting.Prefab == prefab)
                {
                    return enteringFromLeft
                        ? setting.FlipWhenEnteringFromLeft
                        : setting.FlipWhenEnteringFromRight;
                }
            }

            return false;
        }

        private void LogNpcPrefabConfigurationError()
        {
            if (npcPrefabConfigurationLogged)
            {
                return;
            }

            npcPrefabConfigurationLogged = true;
            Debug.LogError(
                $"[{nameof(FoodIsekaiZNpcWaveSpawner)}] ไม่พบ NPC Prefab ที่ใช้งานได้ใน NPC Prefabs — ตรวจรายการ Prefab ใน Inspector.",
                this);
        }

        private void DestroyNpcAtSlot(int slotIndex)
        {
            ClearNpcForegroundApproach(slotIndex);
            npcEmojiPresentations[slotIndex]?.Hide();
            if (npcEmojiPresentations[slotIndex] != null)
                npcEmojiPresentations[slotIndex].PopupShown -= HandleEmojiShown;
            npcEmojiPresentations[slotIndex] = null;
            npcEmojiReadyTimes[slotIndex] = 0f;
            npcOrdersExpired[slotIndex] = false;
            npcAngryUntilTimes[slotIndex] = 0f;
            npcWrongFoodReactionUntilTimes[slotIndex] = 0f;
            GameObject instance = spawnedNpcs[slotIndex];
            spawnedNpcPrefabs[slotIndex] = null;
            npcIdleBreathing[slotIndex] = null;
            npcAnimations[slotIndex] = null;
            npcApproachingAtSlots[slotIndex] = false;
            npcMovementPositions[slotIndex] = Vector2.zero;
            npcExitTargetPositions[slotIndex] = Vector2.zero;
            npcWalkingSpeedCanvasMultipliers[slotIndex] = 0f;
            npcWalkPhases[slotIndex] = 0f;
            npcArrivedAtSlots[slotIndex] = false;
            npcExitingAtSlots[slotIndex] = false;
            npcUiShownAtSlots[slotIndex] = false;
            npcUiReadyTimes[slotIndex] = 0f;
            npcCustomerGenerations[slotIndex] = 0;
            SetCustomerPanelVisible(slotIndex, false);
            if (instance == null)
            {
                spawnedNpcs[slotIndex] = null;
                return;
            }

            Destroy(instance);
            spawnedNpcs[slotIndex] = null;
        }

        private void ClearSpawnedNpcs()
        {
            for (int i = 0; i < spawnedNpcs.Length; i++)
            {
                customerPanelPresentations[i]?.Hide(true);
                DestroyNpcAtSlot(i);
            }
        }

        private void ClampTimingSettings()
        {
            entranceSpeedCanvasMultiplier = Mathf.Max(0.01f, entranceSpeedCanvasMultiplier);
            maximumWalkingSpeedIncreasePercent = Mathf.Clamp(maximumWalkingSpeedIncreasePercent, 0f, 100f);
            arrivalStoppingSeconds = Mathf.Max(0.05f, arrivalStoppingSeconds);
            foregroundApproachDistanceCanvasMultiplier = Mathf.Clamp(foregroundApproachDistanceCanvasMultiplier, 0.01f, 0.06f);
            foregroundApproachRearOffsetPixels = Mathf.Max(0f, foregroundApproachRearOffsetPixels);
            pairedEntranceSpacingCanvasMultiplier = Mathf.Max(0f, pairedEntranceSpacingCanvasMultiplier);
            arrivalHoldDurationSeconds = Mathf.Max(0f, arrivalHoldDurationSeconds);
            walkingBobHeight = Mathf.Max(0f, walkingBobHeight);
            walkingBobFrequency = Mathf.Max(0.1f, walkingBobFrequency);
            idleBreathingCycleSeconds = Mathf.Max(0.2f, idleBreathingCycleSeconds);
            idleBreathingHeight = Mathf.Clamp(idleBreathingHeight, 0f, 0.03f);
            idleBreathingWidth = Mathf.Clamp(idleBreathingWidth, 0f, 0.02f);
            idleBreathingBlendSeconds = Mathf.Max(0.01f, idleBreathingBlendSeconds);
            angryHoldDurationSeconds = Mathf.Max(0f, angryHoldDurationSeconds);
            wrongFoodReactionDurationSeconds = Mathf.Max(0f, wrongFoodReactionDurationSeconds);
            emojiDelayAfterMenuSeconds = Mathf.Max(0f, emojiDelayAfterMenuSeconds);
            maximumNpcSpawnsPerBatch = Mathf.Clamp(maximumNpcSpawnsPerBatch, 1, 2);
            minimumInitialSpawnDelaySeconds = Mathf.Max(0f, minimumInitialSpawnDelaySeconds);
            maximumInitialSpawnDelaySeconds = Mathf.Max(
                minimumInitialSpawnDelaySeconds,
                maximumInitialSpawnDelaySeconds);
            minimumBatchDelaySeconds = Mathf.Max(0.05f, minimumBatchDelaySeconds);
            maximumBatchDelaySeconds = Mathf.Max(
                minimumBatchDelaySeconds,
                maximumBatchDelaySeconds);
            exitTurnDurationSeconds = Mathf.Max(0f, exitTurnDurationSeconds);
            exitTurnLeanDegrees = Mathf.Clamp(exitTurnLeanDegrees, 0f, 15f);
            exitTurnMinimumWidth = Mathf.Clamp(exitTurnMinimumWidth, 0.6f, 1f);
            exitTurnLiftPixels = Mathf.Max(0f, exitTurnLiftPixels);
            exitTurnHeightStretch = Mathf.Clamp(exitTurnHeightStretch, 0f, 0.25f);
        }

        private static float GetRandomDelay(float minimumSeconds, float maximumSeconds)
        {
            float minimum = Mathf.Max(0f, minimumSeconds);
            float maximum = Mathf.Max(minimum, maximumSeconds);
            return UnityEngine.Random.Range(minimum, maximum);
        }

#if UNITY_EDITOR
        private void RepairNpcPrefabReferences()
        {
            string searchFolder = string.IsNullOrWhiteSpace(npcPrefabFolder)
                ? DefaultNpcPrefabFolder
                : npcPrefabFolder.Trim();
            string namePrefix = string.IsNullOrWhiteSpace(npcPrefabNamePrefix)
                ? DefaultNpcPrefabNamePrefix
                : npcPrefabNamePrefix.Trim();
            if (!AssetDatabase.IsValidFolder(searchFolder))
            {
                return;
            }

            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { searchFolder });
            var discoveredPrefabs = new List<GameObject>();
            for (int i = 0; i < prefabGuids.Length; i++)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(prefabGuids[i]);
                string assetName = Path.GetFileNameWithoutExtension(assetPath);
                if (!assetName.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (IsUsableNpcPrefab(prefab))
                {
                    discoveredPrefabs.Add(prefab);
                }
            }

            discoveredPrefabs.Sort((left, right) =>
                string.Compare(left.name, right.name, StringComparison.OrdinalIgnoreCase));

            if (discoveredPrefabs.Count == 0)
            {
                return;
            }

            NpcPrefabSetting[] synchronizedSettings = BuildNpcPrefabSettings(discoveredPrefabs);
            bool prefabSettingsChanged = !HasSameNpcPrefabSettings(synchronizedSettings);
            if (!prefabSettingsChanged)
            {
                return;
            }

            repairingNpcPrefabReferences = true;
            npcPrefabSettings = synchronizedSettings;

            repairingNpcPrefabReferences = false;

            if (!Application.isPlaying)
            {
                EditorUtility.SetDirty(this);
                if (gameObject.scene.IsValid())
                {
                    EditorSceneManager.MarkSceneDirty(gameObject.scene);
                }
            }
        }

        private NpcPrefabSetting[] BuildNpcPrefabSettings(List<GameObject> discoveredPrefabs)
        {
            var synchronizedSettings = new NpcPrefabSetting[discoveredPrefabs.Count];
            for (int i = 0; i < discoveredPrefabs.Count; i++)
            {
                GameObject prefab = discoveredPrefabs[i];
                bool flipWhenEnteringFromLeft = ShouldFlipForEntry(prefab, true);
                bool flipWhenEnteringFromRight = ShouldFlipForEntry(prefab, false);
                synchronizedSettings[i] = new NpcPrefabSetting(
                    prefab,
                    flipWhenEnteringFromLeft,
                    flipWhenEnteringFromRight);
            }

            return synchronizedSettings;
        }

        private bool HasSameNpcPrefabSettings(NpcPrefabSetting[] synchronizedSettings)
        {
            if (npcPrefabSettings == null || npcPrefabSettings.Length != synchronizedSettings.Length)
            {
                return false;
            }

            for (int i = 0; i < synchronizedSettings.Length; i++)
            {
                NpcPrefabSetting current = npcPrefabSettings[i];
                NpcPrefabSetting synchronized = synchronizedSettings[i];
                if (current == null || current.Prefab != synchronized.Prefab ||
                    current.FlipWhenEnteringFromLeft != synchronized.FlipWhenEnteringFromLeft ||
                    current.FlipWhenEnteringFromRight != synchronized.FlipWhenEnteringFromRight)
                {
                    return false;
                }
            }

            return true;
        }
#endif

        private bool AlignNpcToDisplaySlot(GameObject instance, int slotIndex)
        {
            RectTransform instanceRect = instance.GetComponent<RectTransform>();
            RectTransform canvasRect = sideCanvas.GetComponent<RectTransform>();
            Transform target = FindNestedTransform(sideCanvas.transform, $"CustomerPanel{slotIndex + 1}");
            if (instanceRect == null || canvasRect == null || target == null)
            {
                return false;
            }

            // The prefab's body and emoji offsets reserve space between the HUD and menu.
            // Keep the moving root on the lower edge so those authored offsets remain intact.
            float standingBaselineY = canvasRect.rect.yMin;
            Vector3 targetLocalPosition = canvasRect.InverseTransformPoint(target.position);
            instanceRect.anchorMin = new Vector2(0.5f, 0.5f);
            instanceRect.anchorMax = new Vector2(0.5f, 0.5f);
            instanceRect.anchoredPosition = new Vector2(
                targetLocalPosition.x,
                standingBaselineY);
            instanceRect.localRotation = Quaternion.identity;
            npcTargetPositions[slotIndex] = instanceRect.anchoredPosition;
            return true;
        }

        private void PlaceNpcAtEntrance(GameObject instance, int slotIndex)
        {
            RectTransform instanceRect = instance.GetComponent<RectTransform>();
            RectTransform canvasRect = sideCanvas.GetComponent<RectTransform>();
            if (instanceRect == null || canvasRect == null)
            {
                return;
            }

            instanceRect.anchoredPosition = GetNpcEntrancePosition(slotIndex, canvasRect);
            npcExitTargetPositions[slotIndex] = instanceRect.anchoredPosition;
            npcMovementPositions[slotIndex] = instanceRect.anchoredPosition;
            npcWalkingSpeedCanvasMultipliers[slotIndex] = SampleNpcWalkingSpeed();
            npcWalkPhases[slotIndex] = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            npcWalkingElapsedSeconds[slotIndex] = 0f;
            npcApproachingAtSlots[slotIndex] = false;
            npcArrivedAtSlots[slotIndex] = false;
            npcExitingAtSlots[slotIndex] = false;
            npcUiShownAtSlots[slotIndex] = false;
            npcUiReadyTimes[slotIndex] = 0f;
        }

        private void InitializeNpcEmoji(GameObject instance, int slotIndex)
        {
            npcEmojiReadyTimes[slotIndex] = 0f;
            npcOrdersExpired[slotIndex] = false;
            npcAngryUntilTimes[slotIndex] = 0f;
            npcWrongFoodReactionUntilTimes[slotIndex] = 0f;
            Transform emojiRoot = FindDirectChild(instance.transform, "Emoji");
            if (emojiRoot == null)
            {
                return;
            }

            if (npcEmojiRandom == null)
            {
                // Cosmetic moods must not change the gameplay food/spawn random sequence.
                npcEmojiRandom = new System.Random(GetInstanceID());
            }

            NpcEmojiPresentation presentation = instance.GetComponent<NpcEmojiPresentation>();
            if (presentation == null)
            {
                presentation = instance.AddComponent<NpcEmojiPresentation>();
            }
            Transform visualBody = FindNestedTransform(instance.transform, "Image");
            presentation.Initialize(emojiRoot, npcEmojiRandom.Next(0, 3),
                visualBody != null ? visualBody.GetComponent<Image>() : null);
            presentation.PopupShown += HandleEmojiShown;
            npcEmojiPresentations[slotIndex] = presentation;
        }

        private void HandleEmojiShown() => EmojiShown?.Invoke();

        private void UpdateNpcEmoji(int slotIndex, ArenaSlot2D slot)
        {
            NpcEmojiPresentation presentation = npcEmojiPresentations[slotIndex];
            if (presentation == null || !npcArrivedAtSlots[slotIndex] || npcExitingAtSlots[slotIndex] ||
                npcOrdersExpired[slotIndex] || slot == null ||
                slot.CustomerGeneration != npcCustomerGenerations[slotIndex])
            {
                return;
            }

            if (!npcUiShownAtSlots[slotIndex] || presentationTime < npcEmojiReadyTimes[slotIndex])
            {
                presentation.Hide();
                return;
            }

            if (presentationTime < npcWrongFoodReactionUntilTimes[slotIndex])
            {
                presentation.ShowWrongFood();
                return;
            }

            switch (slot.CustomerState)
            {
                case CustomerSlotState.WaitingForFood:
                    if (slot.IsOrderNearTimeout)
                    {
                        presentation.ShowBad();
                    }
                    else
                    {
                        presentation.ShowInitialMood();
                    }
                    break;
                case CustomerSlotState.Eating:
                    presentation.ShowLove();
                    break;
                default:
                    presentation.Hide();
                    break;
            }
        }

        private bool IsNpcShowingAngryHold(int slotIndex)
        {
            return npcOrdersExpired[slotIndex] && presentationTime < npcAngryUntilTimes[slotIndex];
        }

        private float SampleNpcWalkingSpeed()
        {
            float minimumSpeed = Mathf.Max(0.01f, entranceSpeedCanvasMultiplier);
            float maximumIncrease = Mathf.Clamp(maximumWalkingSpeedIncreasePercent, 0f, 100f) * 0.01f;
            return UnityEngine.Random.Range(minimumSpeed, minimumSpeed * (1f + maximumIncrease));
        }

        private Vector2 GetNpcEntrancePosition(int slotIndex, RectTransform canvasRect)
        {
            bool entersFromLeft = slotIndex < DisplaySlotCount / 2;
            float direction = entersFromLeft ? -1f : 1f;
            float entranceDistance = Mathf.Max(1f,
                canvasRect.rect.width * Mathf.Max(0.5f, entranceDistanceCanvasMultiplier));
            float entranceX = canvasRect.rect.center.x + direction * entranceDistance;
            float spacing = canvasRect.rect.width * Mathf.Max(0f, pairedEntranceSpacingCanvasMultiplier);
            for (int i = 0; i < spawnedNpcs.Length; i++)
            {
                if (i == slotIndex || spawnedNpcs[i] == null || npcArrivedAtSlots[i] ||
                    npcExitingAtSlots[i] || (i < DisplaySlotCount / 2) != entersFromLeft)
                {
                    continue;
                }

                float followingX = npcMovementPositions[i].x + direction * spacing;
                entranceX = entersFromLeft ? Mathf.Min(entranceX, followingX) : Mathf.Max(entranceX, followingX);
            }

            return new Vector2(entranceX, npcTargetPositions[slotIndex].y);
        }

        private void CacheCustomerPanels()
        {
            if (sideCanvas == null)
            {
                return;
            }

            for (int i = 0; i < customerPanels.Length; i++)
            {
                customerPanels[i] = FindNestedTransform(sideCanvas.transform, $"CustomerPanel{i + 1}");
                customerPanelPresentations[i] = customerPanels[i] != null
                    ? customerPanels[i].GetComponent<CustomerPanelPresentation>()
                    : null;
            }
        }

        private void SetCustomerPanelVisible(int slotIndex, bool visible)
        {
            if (slotIndex < 0 || slotIndex >= customerPanels.Length || customerPanels[slotIndex] == null)
            {
                return;
            }

            CustomerPanelPresentation presentation = customerPanelPresentations[slotIndex];
            if (presentation == null)
            {
                customerPanels[slotIndex].gameObject.SetActive(visible);
                return;
            }

            if (visible)
            {
                presentation.Show();
            }
            else
            {
                presentation.Hide();
            }
        }

        private void SubscribeToCustomerEvents()
        {
            if (subscribedGameManager == gameManager)
            {
                return;
            }

            UnsubscribeFromCustomerEvents();
            subscribedGameManager = gameManager;
            if (subscribedGameManager != null)
            {
                subscribedGameManager.RegisterDepartureStatus(this);
                subscribedGameManager.MealWaveDisplayChanged += HandleWavePhaseChanged;
                subscribedGameManager.CustomerFinishedEating += HandleCustomerFinishedEating;
                subscribedGameManager.CustomerOrderExpired += HandleCustomerOrderExpired;
                subscribedGameManager.WrongFoodDiscarded += HandleWrongFoodDiscarded;
            }
        }

        private void UnsubscribeFromCustomerEvents()
        {
            if (subscribedGameManager != null)
            {
                subscribedGameManager.ReleaseDepartureStatus(this);
                subscribedGameManager.MealWaveDisplayChanged -= HandleWavePhaseChanged;
                subscribedGameManager.CustomerFinishedEating -= HandleCustomerFinishedEating;
                subscribedGameManager.CustomerOrderExpired -= HandleCustomerOrderExpired;
                subscribedGameManager.WrongFoodDiscarded -= HandleWrongFoodDiscarded;
            }

            subscribedGameManager = null;
        }

        private void HandleWrongFoodDiscarded(FoodIsekaiZPlayerState player, ArenaSlot2D slot)
        {
            if (slot == null)
            {
                return;
            }

            for (int i = 0; i < spawnedNpcs.Length; i++)
            {
                if (gameManager.GetCustomerSlot(i) != slot || spawnedNpcs[i] == null ||
                    !npcArrivedAtSlots[i] || npcExitingAtSlots[i] || npcOrdersExpired[i] ||
                    npcCustomerGenerations[i] != slot.CustomerGeneration)
                {
                    continue;
                }

                npcWrongFoodReactionUntilTimes[i] = presentationTime +
                    Mathf.Max(0f, wrongFoodReactionDurationSeconds);
                npcEmojiPresentations[i]?.ShowWrongFood();
                return;
            }
        }

        private void HandleWavePhaseChanged()
        {
            if (gameManager == null || gameManager.CurrentMealWavePhase != MealWavePhase.Clearing) return;
            for (int index = 0; index < spawnedNpcs.Length; index++)
            {
                if (spawnedNpcs[index] == null || npcExitingAtSlots[index]) continue;
                ArenaSlot2D slot = gameManager.GetCustomerSlot(index);
                if (slot != null && (slot.CustomerState == CustomerSlotState.Eating ||
                    slot.CustomerState == CustomerSlotState.Completing)) continue;
                // Customers who have already paid leave normally; unfinished customers leave Angry immediately.
                if (slot == null || (slot.CustomerState != CustomerSlotState.MoneyAvailable && !slot.IsSpecialOrder))
                {
                    npcOrdersExpired[index] = true;
                    npcAngryUntilTimes[index] = 0f;
                    npcEmojiPresentations[index]?.ShowAngry();
                }
                customerPanelPresentations[index]?.Hide(true);
                BeginNpcExit(index);
            }
        }

        private void HandleCustomerFinishedEating(ArenaSlot2D slot, int reward)
        {
            for (int i = 0; i < customerPanels.Length; i++)
            {
                if (gameManager.GetCustomerSlot(i) != slot || !npcUiShownAtSlots[i] ||
                    npcExitingAtSlots[i] || npcCustomerGenerations[i] != slot.CustomerGeneration)
                {
                    continue;
                }

                npcEmojiPresentations[i]?.Hide();
                CustomerPanelPresentation presentation = customerPanelPresentations[i];
                if (presentation != null)
                {
                    presentation.Complete();
                    slot.WaitForMoneyPresentation(() => presentation == null || !presentation.IsCelebrating);
                }
                return;
            }
        }

        private void HandleCustomerOrderExpired(ArenaSlot2D slot)
        {
            if (slot == null)
            {
                return;
            }

            for (int i = 0; i < spawnedNpcs.Length; i++)
            {
                if (gameManager.GetCustomerSlot(i) != slot || spawnedNpcs[i] == null ||
                    !npcArrivedAtSlots[i] || npcExitingAtSlots[i] || npcOrdersExpired[i] ||
                    npcCustomerGenerations[i] != slot.CustomerGeneration)
                {
                    continue;
                }

                // The event arrives before ClearCustomer; latch this NPC's reaction now.
                npcOrdersExpired[i] = true;
                npcAngryUntilTimes[i] = presentationTime + Mathf.Max(0f, angryHoldDurationSeconds);
                npcEmojiPresentations[i]?.ShowAngry();
                npcUiShownAtSlots[i] = false;
                npcUiReadyTimes[i] = 0f;
                customerPanelPresentations[i]?.Dismiss();
                SetCustomerPanelVisible(i, false);
                return;
            }
        }

        private void EnsureReferences()
        {
            if (sideCanvas == null)
            {
                sideCanvas = GetComponent<Canvas>();
                if (sideCanvas == null)
                {
                    sideCanvas = FindAnyObjectByType<Canvas>();
                }
            }

            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<FoodIsekaiZGameManager>();
            }
        }

        private void EnsureNpcLayers()
        {
            if (sideCanvas == null)
            {
                return;
            }

            Transform canvasTransform = sideCanvas.transform;
            backLayer = backLayer != null ? backLayer : FindDirectChild(canvasTransform, BackLayerName);
            middleLayer = middleLayer != null ? middleLayer : FindDirectChild(canvasTransform, MiddleLayerName);
            frontLayer = frontLayer != null ? frontLayer : FindDirectChild(canvasTransform, FrontLayerName);
            if (backLayer == null)
            {
                backLayer = CreateLayer(canvasTransform, BackLayerName);
            }

            if (middleLayer == null)
            {
                middleLayer = CreateLayer(canvasTransform, MiddleLayerName);
            }

            if (frontLayer == null)
            {
                frontLayer = CreateLayer(canvasTransform, FrontLayerName);
            }

            ConfigureLayerRectTransform(backLayer);
            ConfigureLayerRectTransform(middleLayer);
            ConfigureLayerRectTransform(frontLayer);
            SetLayerOrder(canvasTransform);
        }

        private static Transform CreateLayer(Transform canvasTransform, string layerName)
        {
            var layerObject = new GameObject(layerName, typeof(RectTransform));
            Transform layer = layerObject.transform;
            layer.SetParent(canvasTransform, false);
            return layer;
        }

        private static void ConfigureLayerRectTransform(Transform layer)
        {
            RectTransform rect = layer as RectTransform;
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localPosition = Vector3.zero;
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
        }

        private void SetLayerOrder(Transform canvasTransform)
        {
            int menuIndex = FindDisplayContentIndex(canvasTransform);
            int maxIndex = Mathf.Max(0, canvasTransform.childCount - 1);
            backLayer.SetSiblingIndex(Mathf.Clamp(menuIndex, 0, maxIndex));
            middleLayer.SetSiblingIndex(Mathf.Clamp(menuIndex + 1, 0, maxIndex));
            frontLayer.SetSiblingIndex(Mathf.Clamp(menuIndex + 2, 0, maxIndex));
        }

        private int FindDisplayContentIndex(Transform canvasTransform)
        {
            int contentIndex = 0;
            for (int i = 0; i < canvasTransform.childCount; i++)
            {
                Transform child = canvasTransform.GetChild(i);
                if (child == backLayer || child == middleLayer || child == frontLayer)
                {
                    continue;
                }

                // NPC layers sit before the first UI branch so the HUD (Text), the menu and
                // customer panels all draw in front of every character.
                if (string.Equals(child.name, "Text", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(child.name, "Menu", StringComparison.OrdinalIgnoreCase) ||
                    child.name.StartsWith("CustomerPanel", StringComparison.OrdinalIgnoreCase))
                {
                    return contentIndex;
                }

                contentIndex++;
            }

            return contentIndex;
        }

        private void HideLegacyNpcPlaceholders()
        {
            if (sideCanvas == null)
            {
                return;
            }

            Transform[] children = sideCanvas.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform child = children[i];
                if (child == sideCanvas.transform ||
                    child.IsChildOf(backLayer) ||
                    child.IsChildOf(middleLayer) ||
                    child.IsChildOf(frontLayer) ||
                    !IsLegacyNpcName(child.name))
                {
                    continue;
                }

                child.gameObject.SetActive(false);
            }
        }

        private static bool IsLegacyNpcName(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName) ||
                !objectName.StartsWith("NPC", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            int index = 3;
            while (index < objectName.Length && char.IsDigit(objectName[index]))
            {
                index++;
            }

            return index > 3;
        }

        private Transform GetNpcFinalLayer(string prefabName)
        {
            if (IsBackLayerPrefabName(prefabName))
            {
                return backLayer;
            }

            // Accept the current LizMan asset's duplicated dot as well as the intended suffix.
            if (!string.IsNullOrWhiteSpace(prefabName) &&
                (prefabName.EndsWith("-0.5", StringComparison.OrdinalIgnoreCase) ||
                 prefabName.EndsWith("-0..5", StringComparison.OrdinalIgnoreCase)))
            {
                return middleLayer;
            }

            return frontLayer;
        }

        private static bool IsBackLayerPrefabName(string prefabName)
        {
            return !string.IsNullOrWhiteSpace(prefabName) &&
                prefabName.EndsWith("-1", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUsableNpcPrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                return false;
            }

            try
            {
                return prefab.transform != null && prefab.GetComponent<NpcGuidePresentation>() == null;
            }
            catch (MissingReferenceException)
            {
                return false;
            }
        }

        private static Transform FindDirectChild(Transform root, string childName)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (string.Equals(child.name, childName, StringComparison.Ordinal))
                {
                    return child;
                }
            }

            return null;
        }

        private static Transform FindNestedTransform(Transform root, string targetName)
        {
            if (string.Equals(root.name, targetName, StringComparison.Ordinal))
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform match = FindNestedTransform(root.GetChild(i), targetName);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }
    }
}
