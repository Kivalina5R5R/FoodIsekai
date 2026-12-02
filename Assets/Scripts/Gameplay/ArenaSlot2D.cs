using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace FoodIsekaiZ.Gameplay
{
    [RequireComponent(typeof(BoxCollider))]
    public sealed class ArenaSlot2D : MonoBehaviour
    {
        [Header("Slot Setup")]
        [SerializeField] private string slotId = "Slot-01";
        [SerializeField] private ArenaSlotType slotType;
        [SerializeField] private FoodType stationFood = FoodType.None;
        [SerializeField] private FoodIsekaiZGameManager gameManager;

        [Header("Food Pickup")]
        [SerializeField, Range(0f, 0.8f)] private float foodPickupRadiusAllowance = 0.65f;
        [SerializeField, Min(0f)] private float foodPickupHoldSeconds = 0.12f;

        [Header("Optional Visuals")]
        [SerializeField] private GameObject moneyVisual;
        [SerializeField] private TextMesh statusLabel;

        [Header("Floor Text Warning")]
        [SerializeField, Range(0f, 1f)] private float warningTimeNormalized = 0.25f;
        [SerializeField, Min(0.1f)] private float warningBlinkCyclesPerSecond = 3f;
        [SerializeField] private Color normalBlockColor = new Color(1f, 0.5f, 0.16f, 1f);
        [FormerlySerializedAs("warningTextColor")]
        [SerializeField] private Color warningBlockColor = new Color(1f, 0.08f, 0.04f, 1f);
        [SerializeField] private Color normalLabelColor = Color.white;
        [SerializeField] private Color warningLabelColor = new Color(1f, 0.9f, 0.15f, 1f);
        [SerializeField, Range(0f, 1f)] private float noCustomerSlotAlpha = 0.5f;

        [Header("Customer Runtime (Read Only)")]
        [SerializeField] private CustomerSlotState customerState = CustomerSlotState.Empty;
        [SerializeField] private FoodType requestedFood = FoodType.None;
        [SerializeField, Min(0f)] private float stateRemainingSeconds;
        [SerializeField, Min(0f)] private float stateDurationSeconds;
        [SerializeField, Min(0f)] private float orderDurationSeconds;
        [SerializeField, Min(0)] private int orderReward;
        [SerializeField, Min(0)] private int availableMoney;
        private bool customerTimerStarted;
        private float moneySpawnedAt;
        private int customerGeneration;
        private Func<bool> isMoneyPresentationComplete;
        private Func<bool> isAutomaticCollectionPresentationComplete;
        private int automaticCollectionSpawnFrame;
        private float automaticCollectionReadyAt;
        public bool IsAutomaticCollectionPending { get; private set; }
        public bool IsAutomaticCollectionReady => IsAutomaticCollectionPending &&
            customerState == CustomerSlotState.MoneyAvailable && Time.frameCount > automaticCollectionSpawnFrame &&
            Time.time >= automaticCollectionReadyAt &&
            (isAutomaticCollectionPresentationComplete == null || isAutomaticCollectionPresentationComplete());

        public void BeginAutomaticCollection()
        {
            IsAutomaticCollectionPending = true;
            automaticCollectionSpawnFrame = Time.frameCount;
            automaticCollectionReadyAt = Time.time + 0.65f;
        }

        public void WaitForAutomaticCollectionPresentation(Func<bool> isComplete)
        {
            isAutomaticCollectionPresentationComplete = isComplete;
        }
        private readonly CustomerOrder order = new CustomerOrder();

        private MaterialPropertyBlock slotVisualProperties;
        private Renderer slotRenderer;
        private BoxCollider slotTrigger;
        private readonly HashSet<int> playersTouchingWithCenter = new HashSet<int>();
        private readonly Dictionary<int, float> foodOverlapStartedAt = new Dictionary<int, float>();

        public string SlotId => slotId;
        public ArenaSlotType SlotType => slotType;
        public FoodType StationFood => stationFood;
        public CustomerSlotState CustomerState => customerState;
        // Gets the incrementing identity of the customer currently assigned to this slot.
        public int CustomerGeneration => customerGeneration;
        // Whether a customer still occupies this slot, including its success presentation.
        public bool HasCustomer => customerState == CustomerSlotState.WaitingForFood ||
            customerState == CustomerSlotState.Eating || customerState == CustomerSlotState.Completing;
        // Whether this completed order can expose its reward for collection.
        public bool IsReadyToSpawnMoney => customerState == CustomerSlotState.Completing &&
            (isMoneyPresentationComplete == null || isMoneyPresentationComplete());
        public FoodType RequestedFood => order.DishCount > 0 ? order.DisplayFood : requestedFood;
        public IReadOnlyList<FoodType> RemainingFoods => order.Remaining;
        public int OrderDishCount => order.DishCount;
        public FoodType LastServedFood => order.LastServedFood;
        public bool IsOmakase => order.IsOmakase;
        public bool IsSpecialOrder { get; private set; }
        public bool AcceptsFood(FoodType food) => IsOrderRevealed && order.Accepts(food);
        // The NPC presentation starts this timer only when its order panel is shown.
        public bool IsOrderRevealed => customerState == CustomerSlotState.WaitingForFood && customerTimerStarted;
        public float StateRemainingSeconds => stateRemainingSeconds;
        public float StateTimeNormalized => stateDurationSeconds > 0f
            ? Mathf.Clamp01(stateRemainingSeconds / stateDurationSeconds)
            : 0f;
        public float OrderDurationSeconds => orderDurationSeconds;
        // Real seconds this customer has waited since its order was revealed, unaffected by dish time bonuses.
        public float WaitedSeconds { get; private set; }
        public float OrderTimeNormalized => orderDurationSeconds > 0f
            ? Mathf.Clamp01(stateRemainingSeconds / orderDurationSeconds)
            : 0f;
        // Whether a running food order is in the same low-time window used by the floor warning.
        public bool IsOrderNearTimeout => !IsSpecialOrder && customerState == CustomerSlotState.WaitingForFood &&
            customerTimerStarted && OrderTimeNormalized > 0f && OrderTimeNormalized <= warningTimeNormalized;
        public int OrderReward => orderReward;
        public int AvailableMoney => availableMoney;
        // Seconds the current money pile has been waiting on the floor.
        public float MoneyWaitedSeconds => customerState == CustomerSlotState.MoneyAvailable
            ? Mathf.Max(0f, Time.time - moneySpawnedAt) : 0f;

        private void Awake()
        {
            slotTrigger = GetComponent<BoxCollider>();
            slotTrigger.isTrigger = true;
            if (gameManager == null)
            {
                gameManager = FindAnyObjectByType<FoodIsekaiZGameManager>();
            }

            RefreshVisuals();
        }

        private void OnTriggerEnter(Collider other)
        {
            TryInteractWhenPlayerCenterEnters(other);
        }

        private void OnTriggerStay(Collider other)
        {
            TryInteractWhenPlayerCenterEnters(other);
        }

        private void OnTriggerExit(Collider other)
        {
            FoodIsekaiZPlayerState player = other.GetComponentInParent<FoodIsekaiZPlayerState>();
            if (player != null)
            {
                playersTouchingWithCenter.Remove(player.GetInstanceID());
                foodOverlapStartedAt.Remove(player.GetInstanceID());
            }
        }

        private void OnDisable()
        {
            playersTouchingWithCenter.Clear();
            foodOverlapStartedAt.Clear();
        }

        private void TryInteractWhenPlayerCenterEnters(Collider other)
        {
            // Leave entry unconsumed so a player standing here can interact after the page opens.
            if (gameManager != null && gameManager.IsPhasePresentationPaused)
            {
                foodOverlapStartedAt.Clear();
                return;
            }
            FoodIsekaiZPlayerState player = other.GetComponentInParent<FoodIsekaiZPlayerState>();
            if (player == null)
            {
                return;
            }

            int playerInstanceId = player.GetInstanceID();
            // The bank uses the food stations' touch range, so a player only needs to reach its edge to deposit.
            bool usesTouchRange = slotType == ArenaSlotType.FoodStation || slotType == ArenaSlotType.MoneyDeposit;
            bool inRange = usesTouchRange
                ? HasFoodPickupOverlap(player.transform.position, other)
                : ContainsPlayerCenter(player.transform.position);
            if (!inRange)
            {
                playersTouchingWithCenter.Remove(playerInstanceId);
                foodOverlapStartedAt.Remove(playerInstanceId);
                return;
            }

            if (usesTouchRange)
            {
                if (!foodOverlapStartedAt.TryGetValue(playerInstanceId, out float enteredAt))
                {
                    enteredAt = Time.time;
                    foodOverlapStartedAt.Add(playerInstanceId, enteredAt);
                }
                if (Time.time - enteredAt < foodPickupHoldSeconds) return;
            }

            bool centerJustEntered = playersTouchingWithCenter.Add(playerInstanceId);
            // Money can appear after this player has already entered (for example, while
            // waiting for the NPC to finish eating). Retry only collection while staying.
            bool moneyCanBeCollected = slotType == ArenaSlotType.Customer &&
                customerState == CustomerSlotState.MoneyAvailable && availableMoney > 0;
            if (!centerJustEntered && !moneyCanBeCollected)
            {
                return;
            }

            gameManager?.TryInteract(player, this);
        }

        private bool ContainsPlayerCenter(Vector3 playerCenter)
        {
            if (slotTrigger == null)
            {
                slotTrigger = GetComponent<BoxCollider>();
            }

            if (slotTrigger == null)
            {
                return false;
            }

            Vector3 localPoint = slotTrigger.transform.InverseTransformPoint(playerCenter) - slotTrigger.center;
            Vector3 halfSize = slotTrigger.size * 0.5f;
            return Mathf.Abs(localPoint.x) < halfSize.x &&
                Mathf.Abs(localPoint.z) < halfSize.z;
        }

        // Require meaningful penetration of the player's collider, including at station corners.
        private bool HasFoodPickupOverlap(Vector3 playerCenter, Collider playerCollider)
        {
            if (ContainsPlayerCenter(playerCenter)) return true;
            if (slotTrigger == null || !(playerCollider is SphereCollider sphere)) return false;
            Vector3 scale = sphere.transform.lossyScale;
            float radius = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float allowance = radius * Mathf.Clamp(foodPickupRadiusAllowance, 0f, 0.8f);
            Vector3 local = slotTrigger.transform.InverseTransformPoint(playerCenter) - slotTrigger.center;
            Vector3 half = slotTrigger.size * 0.5f;
            Vector3 outside = new Vector3(Mathf.Max(0f, Mathf.Abs(local.x) - half.x), 0f,
                Mathf.Max(0f, Mathf.Abs(local.z) - half.z));
            Vector3 worldOutside = slotTrigger.transform.TransformVector(outside);
            return worldOutside.sqrMagnitude <= allowance * allowance;
        }

        public void Configure(
            string newSlotId,
            ArenaSlotType newSlotType,
            FoodType newStationFood,
            FoodIsekaiZGameManager newGameManager)
        {
            slotId = newSlotId;
            slotType = newSlotType;
            stationFood = newSlotType == ArenaSlotType.FoodStation
                ? newStationFood
                : FoodType.None;
            gameManager = newGameManager;
            RefreshVisuals();
        }

        public void ConfigureVisuals(GameObject newMoneyVisual, TextMesh newStatusLabel)
        {
            moneyVisual = newMoneyVisual;
            statusLabel = newStatusLabel;
            RefreshVisuals();
        }

        public void ConfigureFloorTextWarning(
            float normalizedThreshold,
            float blinkCyclesPerSecond,
            Color baseBlockColor,
            Color alertBlockColor,
            Color alertLabelColor)
        {
            warningTimeNormalized = Mathf.Clamp01(normalizedThreshold);
            warningBlinkCyclesPerSecond = Mathf.Max(0.1f, blinkCyclesPerSecond);
            normalBlockColor = baseBlockColor;
            warningBlockColor = alertBlockColor;
            warningLabelColor = alertLabelColor;
            RefreshVisuals();
        }

        public void ConfigureCustomer(FoodType food, float orderTimeSeconds, int reward,
            FoodType secondFood = FoodType.None, bool omakase = false, bool special = false,
            FoodType thirdFood = FoodType.None)
        {
            IsAutomaticCollectionPending = false;
            isAutomaticCollectionPresentationComplete = null;
            order.Configure(food, secondFood, omakase, thirdFood);
            WaitedSeconds = 0f;
            IsSpecialOrder = special;
            isMoneyPresentationComplete = null;
            customerGeneration = customerGeneration == int.MaxValue ? 1 : customerGeneration + 1;
            requestedFood = food;
            customerState = CustomerSlotState.WaitingForFood;
            orderDurationSeconds = Mathf.Max(0.1f, orderTimeSeconds);
            stateDurationSeconds = orderDurationSeconds;
            stateRemainingSeconds = 0f;
            orderReward = Mathf.Max(0, reward);
            availableMoney = 0;
            customerTimerStarted = false;
            RefreshVisuals();
        }

        // Starts the waiting-for-food timer when the customer's display presentation is visible.
        public bool StartCustomerTimer()
        {
            if (slotType != ArenaSlotType.Customer ||
                customerState != CustomerSlotState.WaitingForFood)
            {
                return false;
            }

            if (customerTimerStarted)
            {
                return true;
            }

            customerTimerStarted = true;
            stateRemainingSeconds = stateDurationSeconds;
            RefreshVisuals();
            return true;
        }

        public bool TryBeginEating(float eatingDurationSeconds)
        {
            if (slotType != ArenaSlotType.Customer || customerState != CustomerSlotState.WaitingForFood ||
                !order.IsComplete)
            {
                return false;
            }

            if (!customerTimerStarted)
            {
                return false;
            }

            customerState = CustomerSlotState.Eating;
            stateDurationSeconds = Mathf.Max(0.1f, eatingDurationSeconds);
            stateRemainingSeconds = stateDurationSeconds;
            RefreshVisuals();
            return true;
        }

        // Each accepted dish adds five seconds; only the final dish starts the eating timer.
        public bool TryServeFood(FoodType food, float eatingDurationSeconds)
        {
            if (!IsOrderRevealed || !order.TryServe(food)) return false;
            // Each delivered dish gives the rest of the order five more seconds. The timer bar keeps its full
            // length so the bonus visibly refills it; the length only grows when the bonus would overflow it.
            stateRemainingSeconds += 5f;
            orderDurationSeconds = Mathf.Max(orderDurationSeconds, stateRemainingSeconds);
            stateDurationSeconds = orderDurationSeconds;
            requestedFood = order.DisplayFood;
            if (order.IsComplete) TryBeginEating(eatingDurationSeconds);
            return true;
        }

        // Adds a tip on top of a fully served order, after every reward multiplier has been applied.
        public void AddTip(int amount)
        {
            if (customerState == CustomerSlotState.Eating) orderReward += Mathf.Max(0, amount);
        }

        public bool AdvanceStateTimer(float deltaTime)
        {
            if (IsSpecialOrder && customerState == CustomerSlotState.WaitingForFood) return false;
            if (customerState != CustomerSlotState.WaitingForFood && customerState != CustomerSlotState.Eating)
            {
                return false;
            }

            if (!customerTimerStarted)
            {
                return false;
            }

            if (customerState == CustomerSlotState.WaitingForFood)
                WaitedSeconds += Mathf.Min(Mathf.Max(0f, deltaTime), stateRemainingSeconds);
            stateRemainingSeconds = Mathf.Max(0f, stateRemainingSeconds - Mathf.Max(0f, deltaTime));
            RefreshVisuals();
            return stateRemainingSeconds <= 0f;
        }

        // Stops the eating timer and reserves the slot while its success presentation finishes.
        public bool TryFinishEating()
        {
            if (customerState != CustomerSlotState.Eating || stateRemainingSeconds > 0f)
            {
                return false;
            }

            customerState = CustomerSlotState.Completing;
            stateRemainingSeconds = 0f;
            stateDurationSeconds = 0f;
            customerTimerStarted = false;
            isMoneyPresentationComplete = null;
            RefreshVisuals();
            return true;
        }

        // Defers this order's money until the supplied presentation condition is true.
        public void WaitForMoneyPresentation(Func<bool> isComplete)
        {
            if (customerState == CustomerSlotState.Completing)
            {
                isMoneyPresentationComplete = isComplete;
            }
        }

        // Makes the completed order's reward visible and available to collect.
        public void SpawnMoney(int amount, bool collectAutomatically = false)
        {
            if (slotType != ArenaSlotType.Customer)
            {
                return;
            }

            IsAutomaticCollectionPending = false;
            isAutomaticCollectionPresentationComplete = null;
            availableMoney = Mathf.Max(0, amount);
            moneySpawnedAt = Time.time;
            isMoneyPresentationComplete = null;
            customerState = CustomerSlotState.MoneyAvailable;
            stateRemainingSeconds = 0f;
            stateDurationSeconds = 0f;
            customerTimerStarted = false;
            // Set Bank state before enabling the money object so its OnEnable can bind the animation.
            if (collectAutomatically) BeginAutomaticCollection();
            RefreshVisuals();
        }

        public int CollectMoney()
        {
            if (customerState != CustomerSlotState.MoneyAvailable)
            {
                return 0;
            }

            int collected = availableMoney;
            ClearCustomer();
            return collected;
        }

        public void ClearCustomer()
        {
            IsAutomaticCollectionPending = false;
            isAutomaticCollectionPresentationComplete = null;
            order.Clear();
            IsSpecialOrder = false;
            isMoneyPresentationComplete = null;
            customerState = CustomerSlotState.Empty;
            requestedFood = FoodType.None;
            stateRemainingSeconds = 0f;
            stateDurationSeconds = 0f;
            orderDurationSeconds = 0f;
            orderReward = 0;
            availableMoney = 0;
            customerTimerStarted = false;
            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            bool hasCollectibleMoney = customerState == CustomerSlotState.MoneyAvailable && availableMoney > 0;
            if (moneyVisual != null)
            {
                moneyVisual.SetActive(hasCollectibleMoney);
            }

            if (statusLabel != null && slotType == ArenaSlotType.Customer)
            {
                statusLabel.gameObject.SetActive(!hasCollectibleMoney);
            }

            RefreshFloorWarningAppearance();
        }

        private void RefreshFloorWarningAppearance()
        {
            if (slotType != ArenaSlotType.Customer)
            {
                return;
            }

            bool alertPhase = IsOrderNearTimeout && Mathf.Repeat(
                Time.unscaledTime * warningBlinkCyclesPerSecond,
                1f) < 0.5f;

            if (statusLabel != null)
            {
                Color labelColor = alertPhase ? warningLabelColor : normalLabelColor;
                if (!HasCustomer)
                {
                    labelColor.a *= noCustomerSlotAlpha;
                }

                statusLabel.color = labelColor;
            }

            if (slotRenderer == null)
            {
                slotRenderer = GetComponent<Renderer>();
            }

            if (slotRenderer == null)
            {
                return;
            }

            if (slotVisualProperties == null)
            {
                slotVisualProperties = new MaterialPropertyBlock();
            }

            Material material = slotRenderer.sharedMaterial;
            if (material != null && material.HasProperty("_WarningAmount") && material.HasProperty("_Visibility"))
            {
                // The material owns its colors; runtime supplies only customer state.
                slotRenderer.GetPropertyBlock(slotVisualProperties);
                slotVisualProperties.SetFloat("_WarningAmount", alertPhase ? 1f : 0f);
                slotVisualProperties.SetFloat("_Visibility", HasCustomer ? 1f : noCustomerSlotAlpha);
                slotRenderer.SetPropertyBlock(slotVisualProperties);
                return;
            }

            Color blockColor = alertPhase ? warningBlockColor : normalBlockColor;
            if (!HasCustomer)
            {
                blockColor.a *= noCustomerSlotAlpha;
                if (!RendererSupportsAlphaBlending(slotRenderer))
                {
                    blockColor.r *= noCustomerSlotAlpha;
                    blockColor.g *= noCustomerSlotAlpha;
                    blockColor.b *= noCustomerSlotAlpha;
                }
            }

            slotRenderer.GetPropertyBlock(slotVisualProperties);
            slotVisualProperties.SetColor("_BaseColor", blockColor);
            slotVisualProperties.SetColor("_Color", blockColor);
            slotRenderer.SetPropertyBlock(slotVisualProperties);
        }

        private static bool RendererSupportsAlphaBlending(Renderer renderer)
        {
            Material material = renderer != null ? renderer.sharedMaterial : null;
            if (material == null)
            {
                return false;
            }

            if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f)
            {
                return true;
            }

            return material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            Collider trigger = GetComponent<Collider>();
            if (trigger != null)
            {
                trigger.isTrigger = true;
            }

            if (slotType != ArenaSlotType.FoodStation)
            {
                stationFood = FoodType.None;
            }

            warningTimeNormalized = Mathf.Clamp01(warningTimeNormalized);
            warningBlinkCyclesPerSecond = Mathf.Max(0.1f, warningBlinkCyclesPerSecond);
            noCustomerSlotAlpha = Mathf.Clamp01(noCustomerSlotAlpha);
        }
#endif
    }
}
