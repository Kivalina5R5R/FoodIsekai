using System;
using System.Collections.Generic;
using FoodIsekaiZ.Players;
using Fortal.UWB;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

namespace FoodIsekaiZ.Gameplay
{

    public sealed class FoodIsekaiZGameManager : MonoBehaviour, IPerkWallet
    {
        private const int CustomerSlotCapacity = 6;
        private const int MaximumConsecutiveSameFoodOrders = 2;
        // A quick-service tip needs more than this share of the wait bar left when the last dish arrives.
        private const float QuickServiceBarThreshold = 0.5f;

        [Serializable]
        private sealed class PlayerScoreRecord
        {
            [Min(1)] public int playerId;
            public int score;

            public PlayerScoreRecord(int playerId, int score)
            {
                this.playerId = playerId;
                this.score = score;
            }
        }

        [Serializable]
        public sealed class MealWaveDefinition
        {
            [InspectorName("Wave Name")]
            public string displayName = "MEAL";

            public MealWaveDefinition()
            {
            }

            public MealWaveDefinition(string displayName)
            {
                this.displayName = displayName;
            }
        }

        [Serializable]
        public sealed class FoodOption
        {
            public FoodType food = FoodType.Food1;
            public string displayName = "FOOD 1";
            public Color color = Color.white;
            public bool canBeOrdered = true;

            public FoodOption()
            {
            }

            public FoodOption(FoodType food, string displayName, Color color)
            {
                this.food = food;
                this.displayName = displayName;
                this.color = color;
            }
        }

        [Header("Top Area - 6 Customer Slots (C1-C6)")]
        [SerializeField] private ArenaSlot2D[] customerSlots = new ArenaSlot2D[CustomerSlotCapacity];

        [Header("Bottom Area - 5 Food + 1 Bank")]
        [SerializeField] private ArenaSlot2D[] stationSlots = new ArenaSlot2D[6];

        [Header("Meal Waves")]
        [SerializeField] private bool useMealWaves = true;
        [Tooltip("เวลาทำอาหารของแต่ละ Wave ใช้ค่าเดียวกันทั้ง BREAKFAST, LUNCH และ DINNER")]
        [InspectorName("Wave Duration (Seconds)")]
        [SerializeField, Min(1f)] private float waveDurationSeconds = 90f;
        [Tooltip("เวลาพักระหว่าง Wave ก่อนเริ่มมื้อถัดไป")]
        [InspectorName("Break Duration (Seconds)")]
        [SerializeField, Min(0f)] private float intermissionDurationSeconds = 30f;
        [Tooltip("ช่วงวินาทีสุดท้ายของ Wave ที่ลูกค้าคนใหม่จะไม่เดินเข้าช่องแล้ว เพื่อเตรียมพักเบรก")]
        [InspectorName("Last Call Before Break (Seconds)")]
        [SerializeField, Min(0f)] private float lastCallBeforeBreakSeconds = 7.5f;
        [Tooltip("ชื่อของแต่ละ Wave เรียงตามลำดับการเล่น")]
        [SerializeField] private MealWaveDefinition[] mealWaves =
        {
            new MealWaveDefinition("BREAKFAST"),
            new MealWaveDefinition("LUNCH"),
            new MealWaveDefinition("DINNER")
        };

        [Header("Customer Spawning")]
        [SerializeField] private bool startCustomersOnPlay = true;
        [Tooltip("Wait for the scene startup sequence before starting customers or accepting interactions.")]
        [SerializeField] private bool waitForStartup;
        [SerializeField, Range(0, CustomerSlotCapacity)] private int initialActiveCustomers = CustomerSlotCapacity;
        [SerializeField, Range(1, CustomerSlotCapacity)] private int maximumActiveCustomers = CustomerSlotCapacity;

        [Header("Customer Timing")]
        [Tooltip("เวลาที่ลูกค้ารอรับอาหารก่อนหนี")]
        [InspectorName("Wait For Food (Seconds)")]
        [SerializeField, Min(1f)] private float orderTimeLimitSeconds = 20f;
        [Tooltip("ช่วงเวลาสุ่ม Min/Max ก่อนลูกค้าคนใหม่เข้าช่อง C ที่ว่าง ใส่ค่าเท่ากันถ้าต้องการเวลาคงที่")]
        [InspectorName("New Customer Delay (Min / Max Seconds)")]
        [SerializeField] private Vector2 customerRespawnDelaySeconds = new Vector2(2f, 5f);
        [Tooltip("เวลาที่ลูกค้าใช้กินอาหารก่อนวางเงิน")]
        [InspectorName("Eating Time (Seconds)")]
        [SerializeField, Min(0.1f)] private float eatingDurationSeconds = 3f;

        [Header("Order Rewards")]
        [Tooltip("Inclusive random money reward per dish, paid when the whole order is completed.")]
        [SerializeField] private Vector2Int moneyRewardRange = new Vector2Int(10, 20);

        [Header("Scoring")]
        [SerializeField, Min(0)] private int correctServeScore = 10;
        [SerializeField, Min(0)] private int bankDepositScore = 5;
        [SerializeField, Min(0)] private int escapedCustomerPenalty = 5;
        [Tooltip("โบนัสตอนจบเกม: เหรียญที่เหลือทุก ๆ จำนวนนี้ได้คะแนนตามช่องถัดไป เศษที่ไม่ครบปัดทิ้ง")]
        [SerializeField, Min(1)] private int leftoverCoinsPerBonus = 10;
        [SerializeField, Min(0)] private int leftoverBonusScore = 5;

        [Header("Food Order Pool")]
        [SerializeField] private FoodOption[] foodOptions =
        {
            new FoodOption(FoodType.Food1, "FOOD 1", new Color(0.35f, 1f, 0.45f, 1f)),
            new FoodOption(FoodType.Food2, "FOOD 2", new Color(0.25f, 0.85f, 1f, 1f)),
            new FoodOption(FoodType.Food3, "FOOD 3", new Color(1f, 0.75f, 0.25f, 1f)),
            new FoodOption(FoodType.Food4, "FOOD 4", new Color(1f, 0.4f, 0.35f, 1f)),
            new FoodOption(FoodType.Food5, "FOOD 5", new Color(0.8f, 0.4f, 1f, 1f))
        };

        [Header("Player Log")]
        [Tooltip("บันทึก PlayerLog.md ตอนเทสในโหมด Simulation ด้วย (ตอนเล่นจริงบันทึกทุกครั้งอยู่แล้ว)")]
        [InspectorName("Write Player Log In Simulation")]
        [SerializeField] private bool writePlayerLogInSimulation;

        [Header("Runtime (Read Only)")]
        [FormerlySerializedAs("teamBankedMoney")]
        [SerializeField] private int teamScore;
        [SerializeField, Min(0)] private int servedOrderCount;
        [SerializeField, Min(0)] private int completedOrderCount;
        [SerializeField, Min(0)] private int expiredOrderCount;
        [SerializeField] private List<PlayerScoreRecord> playerScores = new List<PlayerScoreRecord>();
        [SerializeField] private MealWavePhase mealWavePhase = MealWavePhase.NotStarted;
        [SerializeField] private int currentWaveIndex = -1;
        [SerializeField, Min(0f)] private float mealPhaseRemainingSeconds;

        private float[] nextCustomerSpawnTimes = Array.Empty<float>();
        private readonly FoodOrderGenerator foodOrderGenerator = new FoodOrderGenerator();
        private bool customerFlowStarted;
        private bool mealWaveFlowStarted;
        private bool startupReleased;
        private bool phasePresentationPaused;
        private bool phaseChangePending;
        // Read from StreamingAssets/GameFlowConfig.json when the round starts.
        private float resultRestartSeconds;
        private bool resultRestartEnabled;
        private float resultShownSeconds;
        public bool IsPhasePresentationPaused => phasePresentationPaused;

        // Holds gameplay timers and interactions while the authored phase transition covers the wall.
        public void SetPhasePresentationPaused(bool paused) => phasePresentationPaused = paused;
        private UWBManager simulationModeSource;
        private UWBPlayerSpawner playerSpawner;
        public bool IsSimulationMode => simulationModeSource != null && simulationModeSource.IsSimulationMode;

        public bool IsWaitingForStartup => waitForStartup && !startupReleased;
        private int lastNotifiedMealSecond = int.MinValue;

        private int totalBankedMoney;
        private readonly PerkManager perks = new PerkManager(PerkDefinitions.All);
        private double teamScoreRemainder;
        private int teamPenalty;
        private int teamOnlyScore;
        private bool finalMoneyConverted;
        public PerkManager Perks => perks;
        public FoodType SpecialMenuFood { get; private set; }
        private int specialMenuWave = int.MinValue;
        private IWaveDepartureStatus departureStatus;
        private IMealIntermissionGate intermissionGate;
        private IMinigameRoundHost minigameHost;
        // The meal whose minigame round has started, so each meal plays one round.
        private int minigameRoundWave = -1;
        // Order counters at the start of the meal being logged; the log stores each meal's difference.
        private int loggedWaveIndex = -1;
        private int loggedWaveServedAtStart;
        private int loggedWaveExpiredAtStart;

        public int TotalBankedMoney => totalBankedMoney;
        public int Balance => totalBankedMoney;

        // Spending changes the shared wallet, never earned service scores.
        public bool TrySpend(int amount)
        {
            if (mealWavePhase != MealWavePhase.Intermission || amount <= 0 || amount > totalBankedMoney)
                return false;
            totalBankedMoney -= amount;
            BankedMoneyChanged?.Invoke(totalBankedMoney);
            return true;
        }

        public void RegisterIntermissionGate(IMealIntermissionGate gate) => intermissionGate = gate;

        // A registered host plays a minigame round after every meal; without one the game goes
        // straight from a meal to its break as before.
        public void RegisterMinigameHost(IMinigameRoundHost host) => minigameHost = host;

        public void ReleaseMinigameHost(IMinigameRoundHost host)
        {
            if (ReferenceEquals(minigameHost, host)) minigameHost = null;
        }

        // Minigame rewards go into the team wallet like deposited money; coins still there when the
        // game ends become bonus score.
        public void AwardTeamCoins(int amount)
        {
            if (amount <= 0) return;
            totalBankedMoney = (int)Math.Min(int.MaxValue, (long)totalBankedMoney + amount);
            BankedMoneyChanged?.Invoke(totalBankedMoney);
        }

        public void ReleaseIntermissionGate(IMealIntermissionGate gate)
        {
            if (ReferenceEquals(intermissionGate, gate)) intermissionGate = null;
        }

        // Ends the break now; the registered gate still controls the guide's departure before the next meal.
        public void EndIntermissionEarly()
        {
            if (mealWavePhase != MealWavePhase.Intermission) return;
            mealPhaseRemainingSeconds = 0f;
            NotifyMealWaveDisplayIfNeeded(true);
        }
        public int TeamScore => Mathf.Max(0, teamScore);
        public int TeamPenalty => teamPenalty;
        public int TeamOnlyScore => teamOnlyScore;
        public int PlayerScoreTotal
        {
            get
            {
                int total = 0;
                if (playerScores != null)
                    foreach (PlayerScoreRecord record in playerScores)
                        if (record != null) total += record.score;
                return total;
            }
        }
        // Coins left in the team wallet when the game ended and the score they were converted into.
        public int FinalLeftoverCoins { get; private set; }
        public int FinalLeftoverBonus { get; private set; }
        // The team score earned during service, before the leftover-coin bonus was added.
        public int FinalScoreBeforeBonus { get; private set; }
        // Counts accepted deliveries, including NPCs still eating when a wave ends.
        public int ServedOrderCount => servedOrderCount;
        public int CompletedOrderCount => completedOrderCount;
        public int ExpiredOrderCount => expiredOrderCount;
        public IReadOnlyList<ArenaSlot2D> CustomerSlots => customerSlots;

        // True once a meal's time is up and the last customer has left their slot, even while
        // they are still walking off the wall; the floor tables may be put away from then on.
        public bool AreCustomerSlotsVacated
        {
            get
            {
                if (!useMealWaves || mealWavePhase != MealWavePhase.Clearing) return false;
                if (departureStatus != null) return !departureStatus.HasNpcsAtSlots;
                if (customerSlots == null) return true;
                foreach (ArenaSlot2D slot in customerSlots)
                    if (slot != null && (slot.CustomerState == CustomerSlotState.Eating ||
                        slot.CustomerState == CustomerSlotState.Completing)) return false;
                return true;
            }
        }
        public bool UsesMealWaves => useMealWaves;
        public MealWavePhase CurrentMealWavePhase => mealWavePhase;
        public int CurrentWaveNumber => currentWaveIndex >= 0 ? currentWaveIndex + 1 : 0;
        public int TotalWaveCount => mealWaves != null ? mealWaves.Length : 0;
        public float MealPhaseRemainingSeconds => mealPhaseRemainingSeconds;
        // True while a minigame is counting down on the meal clock (see ShowMinigameSeconds).
        public bool IsMinigameClockRunning =>
            useMealWaves && mealWavePhase == MealWavePhase.Minigame && mealPhaseRemainingSeconds > 0f;

        // The minigame runner shows its own countdown (the choice, then the game) on the meal clock;
        // zero hides the clock again. Ignored outside the minigame phase.
        public void ShowMinigameSeconds(float seconds)
        {
            if (!useMealWaves || mealWavePhase != MealWavePhase.Minigame) return;
            mealPhaseRemainingSeconds = Mathf.Max(0f, seconds);
            NotifyMealWaveDisplayIfNeeded();
        }
        // True during the final seconds of an active wave, when no new customer may enter a slot.
        public bool IsNewCustomerEntryClosed =>
            useMealWaves &&
            mealWavePhase == MealWavePhase.Active &&
            mealPhaseRemainingSeconds <= lastCallBeforeBreakSeconds;
        public string CurrentWaveName => GetWaveDisplayName(currentWaveIndex);
        public string NextWaveName => GetWaveDisplayName(currentWaveIndex + 1);

        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D, int> PlayerMoneyCollected;
        // Was raised when a money pile could not fit in a player's wallet. Coins now go straight to the team,
        // so nothing raises it; it stays with the rest of the old carrying code until that is removed.
#pragma warning disable CS0067
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D> PlayerMoneyCollectionBlocked;
#pragma warning restore CS0067
        public event Action<int, int> PlayerMoneyDeposited;
        // Includes piles collected by players and the settlement at the break.
        public event Action<int> BankedMoneyChanged;
        // Carries both transaction endpoints for directional bank feedback.
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D, int> PlayerMoneyDelivered;
        public event Action<int, int> PlayerScoreChanged;
        public event Action<int> TeamScoreChanged;
        // Raised only after a station has successfully placed food in the player's hands.
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D> FoodPickedUp;
        // Raised when a player carrying coins reaches a food station and cannot pick up its food.
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D> FoodPickupBlockedByMoney;
        // Raised as soon as the requested food is accepted and the customer starts eating.
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D> FoodServed;
        public event Action<FoodIsekaiZPlayerState, ArenaSlot2D> WrongFoodDiscarded;
        public event Action<ArenaSlot2D, FoodType> CustomerRequestedFood;
        // Raised when eating ends, before the reward becomes visible or collectible.
        public event Action<ArenaSlot2D, int> CustomerFinishedEating;
        // Raised when a completed order's money is visible and available to collect.
        public event Action<ArenaSlot2D, int> CustomerMoneySpawned;
        // Bank has finished the money animation and removed the pile from the floor.
        public event Action<ArenaSlot2D, int> CustomerMoneyAutomaticallyCollected;
        public event Action<ArenaSlot2D> CustomerOrderExpired;
        public event Action MealWaveDisplayChanged;
        // Raised once when the last meal wave ends and every player's score is final.
        public event Action GameCompleted;
        // The presentation calls the completion action once the previous screen is fully covered.
        public event Action<string, Action> MealTransitionRequested;

        private void ChangeMealBehindCover(string heading, Action changePhase)
        {
            if (phaseChangePending) return;
            if (MealTransitionRequested == null)
            {
                changePhase();
                return;
            }
            phaseChangePending = true;
            phasePresentationPaused = true;
            MealTransitionRequested.Invoke(heading, () =>
            {
                phaseChangePending = false;
                changePhase();
            });
        }

        // The display registers its departure status; gameplay also works without a display.
        public void RegisterDepartureStatus(IWaveDepartureStatus status) => departureStatus = status;

        public void ReleaseDepartureStatus(IWaveDepartureStatus status)
        {
            if (ReferenceEquals(departureStatus, status)) departureStatus = null;
        }

        private void Start()
        {
            simulationModeSource = FindAnyObjectByType<UWBManager>();
            playerSpawner = FindAnyObjectByType<UWBPlayerSpawner>();
            if (playerSpawner != null) playerSpawner.SlotTakenOver += ClearLeavingPlayer;
            PlayerSessionLog.RecordingEnabled = !IsSimulationMode || writePlayerLogInSimulation;
            var flowConfig = FoodIsekaiZ.Configuration.GameFlowConfig.Load();
            resultRestartSeconds = flowConfig.resultRestartSeconds;
            resultRestartEnabled = flowConfig.IsResultRestartEnabled;
            ValidateSlotLayout();
            if (!startCustomersOnPlay || IsWaitingForStartup)
            {
                return;
            }

            if (useMealWaves)
            {
                if (!mealWaveFlowStarted)
                {
                    StartMealWaveFlow();
                }
            }
            else if (!customerFlowStarted)
            {
                StartCustomerFlow();
            }
        }

        private void OnDestroy()
        {
            if (playerSpawner != null) playerSpawner.SlotTakenOver -= ClearLeavingPlayer;
        }

        // A new customer takes over this player's number and starts from 0. What the one who left had
        // earned stays with the team, so the team total does not change.
        private void ClearLeavingPlayer(UWBPlayerController player)
        {
            FoodIsekaiZPlayerState state = player.GetComponent<FoodIsekaiZPlayerState>();
            if (state != null)
            {
                state.TryDiscardHeldFood();
                CreditMoneyDeposit(0, state.DepositAllMoney());
            }

            PlayerScoreRecord record = FindPlayerScoreRecord(player.PlayerId);
            if (record == null) return;
            teamOnlyScore += record.score;
            playerScores.Remove(record);
            PlayerScoreChanged?.Invoke(player.PlayerId, 0);
        }

        // Called once the intro has fully revealed the game; repeated calls are harmless.
        public void ReleaseStartup()
        {
            if (startupReleased) return;
            startupReleased = true;
            EnsureCustomerFlowStarted();
        }

        public void EnsureCustomerFlowStarted()
        {
            if (!Application.isPlaying || !startCustomersOnPlay || IsWaitingForStartup)
            {
                return;
            }

            if (customerSlots == null)
            {
                customerSlots = Array.Empty<ArenaSlot2D>();
            }

            if (useMealWaves)
            {
                if (!mealWaveFlowStarted)
                {
                    StartMealWaveFlow();
                }

                return;
            }

            bool timingStateMissing = nextCustomerSpawnTimes == null ||
                nextCustomerSpawnTimes.Length != customerSlots.Length;
            bool stalledWithoutCustomers = !HasNonEmptyCustomerSlot() && !HasPendingCustomerSpawn();
            if (!customerFlowStarted || timingStateMissing || stalledWithoutCustomers)
            {
                StartCustomerFlow();
            }
        }

        private void Update()
        {
            HandleSimulationMoneyShortcut();
            if (HandleResultQuit()) return;
            if (IsWaitingForStartup) return;
            if (HandleSimulationShortcut()) return;
            if (HandleMinigameShortcut()) return;
            if (TickResultRestart()) return;
            if (phasePresentationPaused) return;

            if (useMealWaves && mealWaveFlowStarted)
            {
                TickMealWave(Time.deltaTime);
            }
            if (phasePresentationPaused) return;

            if (useMealWaves && mealWavePhase == MealWavePhase.Clearing)
            {
                TickWaveClearance(Time.deltaTime);
                return;
            }

            TickCompletedCustomerMoney();
            if (useMealWaves && mealWaveFlowStarted && mealWavePhase != MealWavePhase.Active)
            {
                return;
            }

            if (!customerFlowStarted)
            {
                return;
            }

            TickCustomerStates(Time.deltaTime);
            SpawnReadyCustomers();
        }

        // Escape on the result screen closes the game; in the editor it stops play mode instead.
        private bool HandleResultQuit()
        {
            if (!useMealWaves || mealWavePhase != MealWavePhase.Completed ||
                Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return false;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
            return true;
        }

        private void HandleSimulationMoneyShortcut()
        {
            if (simulationModeSource == null || !simulationModeSource.IsSimulationMode ||
                Keyboard.current == null || !Keyboard.current.bKey.wasPressedThisFrame) return;

            // Test funds are available during startup, transitions and the perk shop without awarding score.
            totalBankedMoney = (int)Math.Min(int.MaxValue, (long)totalBankedMoney + 1000);
            BankedMoneyChanged?.Invoke(totalBankedMoney);
        }

        private bool HandleSimulationShortcut()
        {
            if (simulationModeSource == null || !simulationModeSource.IsSimulationMode ||
                !useMealWaves || phasePresentationPaused || phaseChangePending || Keyboard.current == null)
            {
                return false;
            }

            if (Keyboard.current.mKey.wasPressedThisFrame && mealWaveFlowStarted &&
                (mealWavePhase == MealWavePhase.Active || mealWavePhase == MealWavePhase.Clearing))
            {
                BeginIntermission();
                return true;
            }

            if (!Keyboard.current.nKey.wasPressedThisFrame) return false;

            if (mealWavePhase == MealWavePhase.Completed)
            {
                RestartRound();
                return true;
            }

            if (!mealWaveFlowStarted) return false;

            // The minigame round has its own skip key.
            if (mealWavePhase == MealWavePhase.Minigame) return false;

            if (mealWavePhase == MealWavePhase.Intermission && intermissionGate != null)
            {
                mealPhaseRemainingSeconds = 0f;
                NotifyMealWaveDisplayIfNeeded(true);
                return true;
            }

            // Skip directly to the next meal while preserving scores and the normal transition.
            if (currentWaveIndex >= TotalWaveCount - 1)
            {
                CompleteMealWaves();
                return true;
            }

            currentWaveIndex++;
            BeginCurrentWave();
            return true;
        }

        // Counts only while the result screen is fully shown, after its transition has finished,
        // then starts the next round on its own.
        private bool TickResultRestart()
        {
            if (!useMealWaves || mealWavePhase != MealWavePhase.Completed || phasePresentationPaused ||
                !resultRestartEnabled || resultRestartSeconds <= 0f) return false;
            resultShownSeconds += Time.unscaledDeltaTime;
            if (resultShownSeconds < resultRestartSeconds) return false;
            RestartRound();
            return true;
        }

        // Also used by the admin menu to restart the round at once.
        public void RestartRound()
        {
            Scene restartScene = SceneManager.GetActiveScene();
            // Include a System object persisted by an earlier script version in the scene unload.
            if (gameObject.scene != restartScene)
            {
                SceneManager.MoveGameObjectToScene(transform.root.gameObject, restartScene);
            }

            // Reload the whole round so scores, players, and the startup sequence reset together.
            SceneManager.LoadScene(restartScene.path);
        }

        [ContextMenu("Start / Restart 3 Meal Waves")]
        public void StartMealWaveFlow()
        {
            if (IsWaitingForStartup) return;

            EnsureMealWaveConfiguration();
            PlayerSessionLog.EnsureSession(CountSessionPlayers());
            perks.Reset();
            teamScoreRemainder = 0;
            teamPenalty = 0;
            teamOnlyScore = 0;
            finalMoneyConverted = false;
            specialMenuWave = int.MinValue;
            SpecialMenuFood = FoodType.None;
            mealWaveFlowStarted = true;
            currentWaveIndex = 0;
            BeginCurrentWave();
        }

        [ContextMenu("Start / Restart Customer Flow")]
        public void StartCustomerFlow()
        {
            if (IsWaitingForStartup) return;

            if (customerSlots == null)
            {
                customerSlots = Array.Empty<ArenaSlot2D>();
            }

            nextCustomerSpawnTimes = new float[customerSlots.Length];
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null)
                {
                    customerSlots[i].ClearCustomer();
                }

                nextCustomerSpawnTimes[i] = float.PositiveInfinity;
            }

            customerFlowStarted = true;
            foodOrderGenerator.Reset();
            SelectSpecialMenu();
            int initialCount = Mathf.Min(initialActiveCustomers, maximumActiveCustomers, CountUsableCustomerSlots());
            for (int i = 0; i < initialCount; i++)
            {
                int slotIndex = PickRandomEmptySlotIndex();
                if (slotIndex >= 0)
                {
                    SpawnCustomer(customerSlots[slotIndex], slotIndex);
                }
            }

            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null && customerSlots[i].CustomerState == CustomerSlotState.Empty)
                {
                    ScheduleCustomer(i);
                }
            }
        }

        // Finds the nearest currently valid destination for the player's inventory on the floor plane.
        public bool TryGetDeliveryTarget(FoodIsekaiZPlayerState player, out ArenaSlot2D target)
        {
            target = null;
            if (IsWaitingForStartup || player == null || player.PlayerId <= 0) return false;
            if (useMealWaves && mealWavePhase != MealWavePhase.Active &&
                mealWavePhase != MealWavePhase.Clearing)
                return false;

            bool deliveringMoney = player.CarriedMoney > 0;
            if (!deliveringMoney && (player.HeldFood == FoodType.None ||
                (useMealWaves && mealWavePhase == MealWavePhase.Clearing))) return false;

            ArenaSlot2D[] candidates = deliveringMoney ? stationSlots : customerSlots;
            if (candidates == null) return false;
            float nearestDistanceSquared = float.PositiveInfinity;
            foreach (ArenaSlot2D candidate in candidates)
            {
                if (candidate == null || !candidate.isActiveAndEnabled) continue;
                if (deliveringMoney)
                {
                    if (candidate.SlotType != ArenaSlotType.MoneyDeposit) continue;
                }
                else if (candidate.SlotType != ArenaSlotType.Customer ||
                    !candidate.IsOrderRevealed ||
                    !HasDeliverableFood(player, candidate)) continue;

                Vector3 offset = candidate.transform.position - player.transform.position;
                float distanceSquared = offset.x * offset.x + offset.z * offset.z;
                if (distanceSquared >= nearestDistanceSquared) continue;
                nearestDistanceSquared = distanceSquared;
                target = candidate;
            }
            return target != null;
        }

        public bool TryInteract(FoodIsekaiZPlayerState player, ArenaSlot2D slot)
        {
            if (IsWaitingForStartup || phasePresentationPaused || player == null || slot == null)
            {
                return false;
            }

            if (useMealWaves &&
                mealWavePhase != MealWavePhase.Active &&
                mealWavePhase != MealWavePhase.Clearing)
            {
                return false;
            }

            if (useMealWaves && mealWavePhase == MealWavePhase.Clearing &&
                slot.SlotType != ArenaSlotType.MoneyDeposit &&
                slot.CustomerState != CustomerSlotState.MoneyAvailable) return false;

            player.SetMoneyCapacityForMeal(useMealWaves ? CurrentWaveNumber : 1);

            switch (slot.SlotType)
            {
                case ArenaSlotType.FoodStation:
                    player.SetFoodCapacity(perks.FoodCapacity);
                    if (!player.TryPickFood(slot.StationFood))
                    {
                        if (player.CarriedMoney > 0) FoodPickupBlockedByMoney?.Invoke(player, slot);
                        return false;
                    }

                    FoodPickedUp?.Invoke(player, slot);
                    return true;

                case ArenaSlotType.MoneyDeposit:
                    return TryDepositMoney(player, slot);

                case ArenaSlotType.Customer:
                    return TryInteractWithCustomer(player, slot);

                default:
                    return false;
            }
        }

        private void TickMealWave(float deltaTime)
        {
            if (mealWavePhase != MealWavePhase.Active && mealWavePhase != MealWavePhase.Intermission)
            {
                return;
            }

            if (mealWavePhase == MealWavePhase.Intermission && mealPhaseRemainingSeconds > 0f &&
                intermissionGate != null && !intermissionGate.CanCountDown) return;

            mealPhaseRemainingSeconds = Mathf.Max(
                0f,
                mealPhaseRemainingSeconds - Mathf.Max(0f, deltaTime));
            NotifyMealWaveDisplayIfNeeded();
            if (mealPhaseRemainingSeconds > 0f)
            {
                return;
            }

            if (mealWavePhase == MealWavePhase.Active)
            {
                EndCurrentWave();
            }
            else
            {
                if (intermissionGate != null && !intermissionGate.TryFinish()) return;
                currentWaveIndex++;
                BeginCurrentWave();
            }
        }

        private void BeginCurrentWave()
        {
            if (mealWaves == null || currentWaveIndex < 0 || currentWaveIndex >= mealWaves.Length)
            {
                CompleteMealWaves();
                return;
            }

            ChangeMealBehindCover(CurrentWaveName, () =>
            {
                CloseWaveLog();
                loggedWaveIndex = currentWaveIndex;
                loggedWaveServedAtStart = servedOrderCount;
                loggedWaveExpiredAtStart = expiredOrderCount;
                mealWavePhase = MealWavePhase.Active;
                foreach (FoodIsekaiZPlayerState player in FindObjectsByType<FoodIsekaiZPlayerState>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None))
                    player.SetMoneyCapacityForMeal(CurrentWaveNumber);
                mealPhaseRemainingSeconds = Mathf.Max(1f, waveDurationSeconds);
                lastNotifiedMealSecond = int.MinValue;
                StartCustomerFlow();
                NotifyMealWaveDisplayIfNeeded(true);
            });
        }

        private void EndCurrentWave()
        {
            customerFlowStarted = false;
            nextCustomerSpawnTimes = Array.Empty<float>();
            mealWavePhase = MealWavePhase.Clearing;
            mealPhaseRemainingSeconds = 0f;
            lastNotifiedMealSecond = int.MinValue;
            // Let the display identify unfinished customers before their orders are cleared.
            NotifyMealWaveDisplayIfNeeded(true);
            if (customerSlots == null) return;
            foreach (ArenaSlot2D slot in customerSlots)
            {
                if (slot == null || slot.CustomerState != CustomerSlotState.WaitingForFood) continue;
                // A customer still waiting at its slot when the break starts counts as an expired order.
                if (slot.IsOrderRevealed && !slot.IsSpecialOrder)
                {
                    expiredOrderCount++;
                    PlayerSessionLog.RecordCustomerAngry(slot, slot.WaitedSeconds);
                    ApplyEscapedCustomerPenalty();
                    CustomerOrderExpired?.Invoke(slot);
                }
                slot.ClearCustomer();
            }
        }

        private void TickWaveClearance(float deltaTime)
        {
            TickCustomerStates(deltaTime);
            TickCompletedCustomerMoney();
            // Visible NPCs own the clearance gate; offscreen coin animations must not hold the transition.
            if (departureStatus != null)
            {
                if (departureStatus.HasNpcsInRestaurant) return;
            }
            else if (customerSlots != null)
                foreach (ArenaSlot2D slot in customerSlots)
                    if (slot != null && (slot.CustomerState == CustomerSlotState.Eating ||
                        slot.CustomerState == CustomerSlotState.Completing || slot.IsAutomaticCollectionPending)) return;

            if (minigameHost != null && minigameRoundWave != currentWaveIndex)
            {
                BeginMinigameRound();
                return;
            }

            LeaveFinishedMeal();
        }

        // After a meal (and its minigames): the results after the last meal, otherwise the break.
        private void LeaveFinishedMeal()
        {
            if (currentWaveIndex >= TotalWaveCount - 1)
            {
                CompleteMealWaves();
                return;
            }

            if (intermissionDurationSeconds <= 0f)
            {
                SettleOutstandingMoney();
                currentWaveIndex++;
                BeginCurrentWave();
                return;
            }
            BeginIntermission();
        }

        // Comma jumps from the meal being served straight to its minigame round (for testing).
        private bool HandleMinigameShortcut()
        {
            if (minigameHost == null || !useMealWaves || !mealWaveFlowStarted || phasePresentationPaused ||
                phaseChangePending || Keyboard.current == null || !Keyboard.current.commaKey.wasPressedThisFrame) return false;
            if (mealWavePhase != MealWavePhase.Active && mealWavePhase != MealWavePhase.Clearing) return false;
            if (minigameRoundWave == currentWaveIndex) return false;

            Debug.Log($"[FoodIsekaiZGameManager] Comma: jumping to the minigames after {CurrentWaveName}", this);
            BeginMinigameRound();
            return true;
        }

        private void BeginMinigameRound()
        {
            minigameRoundWave = currentWaveIndex;
            int round = currentWaveIndex;
            ChangeMealBehindCover("MINI GAMES", () =>
            {
                SettleOutstandingMoney();
                DiscardPlayerFood();
                StopCustomerFlowAndClearSlots();
                mealWavePhase = MealWavePhase.Minigame;
                mealPhaseRemainingSeconds = 0f;
                lastNotifiedMealSecond = int.MinValue;
                NotifyMealWaveDisplayIfNeeded(true);
                minigameHost.BeginRound(round, TotalWaveCount, FinishMinigameRound);
            });
        }

        private void FinishMinigameRound()
        {
            if (mealWavePhase != MealWavePhase.Minigame) return;
            LeaveFinishedMeal();
        }

        // Both normal clearance and the simulation shortcut use the same break transition.
        private void BeginIntermission()
        {
            ChangeMealBehindCover("SERVICE BREAK", () =>
            {
                string finishedWave = GetWaveDisplayName(loggedWaveIndex);
                SettleOutstandingMoney();
                CloseWaveLog();
                PlayerSessionLog.RecordBreakMoney(finishedWave, totalBankedMoney);
                DiscardPlayerFood();
                StopCustomerFlowAndClearSlots();
                mealWavePhase = MealWavePhase.Intermission;
                mealPhaseRemainingSeconds = Mathf.Max(0f, intermissionDurationSeconds);
                lastNotifiedMealSecond = int.MinValue;
                NotifyMealWaveDisplayIfNeeded(true);
            });
        }

        // Writes the finished meal's successful orders and angry departures once, whichever phase follows it.
        private void CloseWaveLog()
        {
            if (loggedWaveIndex < 0) return;
            PlayerSessionLog.RecordMeal(GetWaveDisplayName(loggedWaveIndex),
                servedOrderCount - loggedWaveServedAtStart, expiredOrderCount - loggedWaveExpiredAtStart);
            loggedWaveIndex = -1;
        }

        private void RecordPlayerScoresInLog()
        {
            if (playerScores == null) return;
            foreach (PlayerScoreRecord record in playerScores)
                if (record != null) PlayerSessionLog.RecordPlayerScore(record.playerId, record.score);
        }

        // Counts players in the round when no ready phase has already started the session log.
        private static int CountSessionPlayers()
        {
            int count = 0;
            foreach (FoodIsekaiZPlayerState player in FindObjectsByType<FoodIsekaiZPlayerState>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (player.PlayerId > 0) count++;
            return count;
        }

        private void DiscardPlayerFood()
        {
            foreach (FoodIsekaiZPlayerState player in FindObjectsByType<FoodIsekaiZPlayerState>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
                player.TryDiscardHeldFood();
        }

        private void CompleteMealWaves()
        {
            ChangeMealBehindCover("SERVICE RESULTS", () =>
            {
                SettleOutstandingMoney();
                CloseWaveLog();
                int endMoney = totalBankedMoney;
                ConvertRemainingMoneyToScore();
                RecordPlayerScoresInLog();
                PlayerSessionLog.RecordGameEnd(endMoney, FinalScoreBeforeBonus, FinalLeftoverBonus, TeamScore,
                    TryGetMvp(out int mvpPlayerId, out _) ? mvpPlayerId : 0);
                StopCustomerFlowAndClearSlots();
                mealWavePhase = MealWavePhase.Completed;
                mealPhaseRemainingSeconds = 0f;
                lastNotifiedMealSecond = int.MinValue;
                NotifyMealWaveDisplayIfNeeded(true);
                if (playerSpawner != null) playerSpawner.CloseMidGameJoins();
                GameCompleted?.Invoke();
            });
        }

        // Unspent team coins become a final bonus: every full group of coins earns the bonus score,
        // and a partial group is rounded down. The wallet empties into the result either way.
        private void ConvertRemainingMoneyToScore()
        {
            if (finalMoneyConverted) return;
            finalMoneyConverted = true;
            FinalLeftoverCoins = Mathf.Max(0, totalBankedMoney);
            FinalLeftoverBonus = FinalLeftoverCoins / Mathf.Max(1, leftoverCoinsPerBonus) * leftoverBonusScore;
            FinalScoreBeforeBonus = teamScore;
            if (totalBankedMoney <= 0) return;
            totalBankedMoney = 0;
            BankedMoneyChanged?.Invoke(totalBankedMoney);
            AddTeamScore(FinalLeftoverBonus);
        }

        private void StopCustomerFlowAndClearSlots()
        {
            customerFlowStarted = false;
            if (customerSlots != null)
            {
                for (int i = 0; i < customerSlots.Length; i++)
                {
                    customerSlots[i]?.ClearCustomer();
                }
            }

            nextCustomerSpawnTimes = Array.Empty<float>();
        }

        private void NotifyMealWaveDisplayIfNeeded(bool force = false)
        {
            int displayedSecond = Mathf.CeilToInt(mealPhaseRemainingSeconds);
            if (!force && displayedSecond == lastNotifiedMealSecond)
            {
                return;
            }

            lastNotifiedMealSecond = displayedSecond;
            MealWaveDisplayChanged?.Invoke();
        }

        private string GetWaveDisplayName(int waveIndex)
        {
            if (mealWaves == null || waveIndex < 0 || waveIndex >= mealWaves.Length ||
                mealWaves[waveIndex] == null || string.IsNullOrWhiteSpace(mealWaves[waveIndex].displayName))
            {
                return string.Empty;
            }

            return mealWaves[waveIndex].displayName.Trim();
        }

        private void EnsureMealWaveConfiguration()
        {
            if (mealWaves == null || mealWaves.Length == 0)
            {
                mealWaves = new[]
                {
                    new MealWaveDefinition("BREAKFAST"),
                    new MealWaveDefinition("LUNCH"),
                    new MealWaveDefinition("DINNER")
                };
            }

            for (int i = 0; i < mealWaves.Length; i++)
            {
                if (mealWaves[i] == null)
                {
                    mealWaves[i] = new MealWaveDefinition($"MEAL {i + 1}");
                }
            }

            waveDurationSeconds = Mathf.Max(1f, waveDurationSeconds);
            intermissionDurationSeconds = Mathf.Max(0f, intermissionDurationSeconds);
            lastCallBeforeBreakSeconds = Mathf.Max(0f, lastCallBeforeBreakSeconds);
        }

        public ArenaSlot2D GetCustomerSlot(int index)
        {
            return customerSlots != null && index >= 0 && index < customerSlots.Length
                ? customerSlots[index]
                : null;
        }

        public string GetFoodDisplayName(FoodType food)
        {
            FoodOption option = GetFoodOption(food);
            return option != null && !string.IsNullOrWhiteSpace(option.displayName)
                ? option.displayName
                : food == FoodType.None ? "NO ORDER" : $"FOOD {(int)food}";
        }

        public Color GetFoodColor(FoodType food)
        {
            FoodOption option = GetFoodOption(food);
            return option != null ? option.color : Color.white;
        }

        public int GetPlayerScore(int playerId)
        {
            PlayerScoreRecord record = FindPlayerScoreRecord(playerId);
            return record != null ? record.score : 0;
        }

        public bool TryGetMvp(out int playerId, out int score)
        {
            playerId = 0;
            score = 0;
            bool found = false;
            if (playerScores == null)
            {
                return false;
            }

            for (int i = 0; i < playerScores.Count; i++)
            {
                PlayerScoreRecord entry = playerScores[i];
                if (entry == null)
                {
                    continue;
                }

                if (found && entry.score < score ||
                    (found && entry.score == score && entry.playerId >= playerId))
                {
                    continue;
                }

                playerId = entry.playerId;
                score = entry.score;
                found = true;
            }

            return found;
        }

        public void ConfigureSlots(
            ArenaSlot2D[] newCustomerSlots,
            ArenaSlot2D[] newStationSlots,
            bool restartActiveCustomerFlow = true)
        {
            customerSlots = newCustomerSlots ?? Array.Empty<ArenaSlot2D>();
            stationSlots = newStationSlots ?? Array.Empty<ArenaSlot2D>();

            if (restartActiveCustomerFlow && Application.isPlaying && customerFlowStarted)
            {
                StartCustomerFlow();
            }
        }

        private void TickCustomerStates(float deltaTime)
        {
            for (int i = 0; i < customerSlots.Length; i++)
            {
                ArenaSlot2D slot = customerSlots[i];
                if (slot != null) ServeAutomaticDrinks(slot);
                if (slot == null || !slot.AdvanceStateTimer(deltaTime))
                {
                    continue;
                }

                if (slot.CustomerState == CustomerSlotState.WaitingForFood)
                {
                    expiredOrderCount++;
                    PlayerSessionLog.RecordCustomerAngry(slot, slot.WaitedSeconds);
                    ApplyEscapedCustomerPenalty();
                    CustomerOrderExpired?.Invoke(slot);
                    slot.ClearCustomer();
                    ScheduleCustomer(i);
                }
                else if (slot.TryFinishEating())
                {
                    int generation = slot.CustomerGeneration;
                    int reward = slot.OrderReward;
                    completedOrderCount++;
                    CustomerFinishedEating?.Invoke(slot, reward);
                    // Without a presentation, the reward is ready in this same frame.
                    TrySpawnCompletedCustomerMoney(slot, generation);
                }
            }
        }

        private void TickCompletedCustomerMoney()
        {
            if (customerSlots == null)
            {
                return;
            }

            for (int i = 0; i < customerSlots.Length; i++)
            {
                ArenaSlot2D slot = customerSlots[i];
                if (slot != null)
                {
                    TrySpawnCompletedCustomerMoney(slot, slot.CustomerGeneration);
                    if (slot.IsAutomaticCollectionReady)
                    {
                        int collected = slot.CollectMoney();
                        if (CreditMoneyDeposit(0, collected))
                            CustomerMoneyAutomaticallyCollected?.Invoke(slot, collected);
                        ScheduleCustomer(i);
                    }
                }
            }
        }

        private void TrySpawnCompletedCustomerMoney(ArenaSlot2D slot, int generation)
        {
            if (slot == null || slot.CustomerGeneration != generation || !slot.IsReadyToSpawnMoney)
            {
                return;
            }

            // A presentation callback must not release a reward belonging to a replacement customer.
            if (slot.CustomerGeneration != generation || slot.CustomerState != CustomerSlotState.Completing)
            {
                return;
            }

            int reward = slot.OrderReward;
            slot.SpawnMoney(reward);
            PlayerSessionLog.RecordCustomerPayment(reward);
            CustomerMoneySpawned?.Invoke(slot, reward);
        }

        private static bool HasDeliverableFood(FoodIsekaiZPlayerState player, ArenaSlot2D slot)
        {
            foreach (FoodType food in player.HeldFoods)
                if (slot.AcceptsFood(food)) return true;
            return false;
        }

        private float EffectiveEatingSeconds => eatingDurationSeconds / (float)perks.GetAmount(PerkEffect.EatingSpeed);

        private int GetServeScore(FoodType food, ArenaSlot2D slot) =>
            (int)(correctServeScore * perks.GetAmount(PerkEffect.FoodScore, food: food) * (slot.IsSpecialOrder ? 2 : 1) *
                perks.GetOrderRewardMultiplier(slot.OrderDishCount));

        private void ServeAutomaticDrinks(ArenaSlot2D slot)
        {
            if (!perks.HasEffect(PerkEffect.AutomaticDrinks)) return;
            while (slot.AcceptsFood(FoodType.Food5))
            {
                float waited = slot.WaitedSeconds;
                float waitBar = slot.OrderTimeNormalized;
                if (!slot.TryServeFood(FoodType.Food5, EffectiveEatingSeconds)) break;
                AddTeamOnlyScore(GetServeScore(FoodType.Food5, slot));
                PlayerSessionLog.RecordDishServed(0, FoodType.Food5);
                if (slot.CustomerState == CustomerSlotState.Eating) CompleteServedOrder(slot, 0, waited, waitBar);
                FoodServed?.Invoke(null, slot);
            }
        }

        // The wait bar must be read before the last dish is accepted: that dish adds its own five seconds
        // and then hands the timer over to eating.
        private void CompleteServedOrder(ArenaSlot2D slot, int playerId, float waited, float waitBarBeforeLastDish)
        {
            servedOrderCount++;
            int tip = waitBarBeforeLastDish > QuickServiceBarThreshold
                ? (int)perks.GetAmount(PerkEffect.QuickServiceTip, 0) : 0;
            slot.AddTip(tip);
            PlayerSessionLog.RecordCustomerServed(slot, playerId, waited, tip > 0);
        }

        private void ApplyEscapedCustomerPenalty()
        {
            if (perks.GetAmount(PerkEffect.AngerPenalty) == 0) return;
            double exact = -escapedCustomerPenalty * perks.GetAmount(PerkEffect.AngerPenalty) + teamScoreRemainder;
            int rounded = (int)Math.Round(exact, MidpointRounding.AwayFromZero);
            teamPenalty -= rounded;
            AddTeamScore(rounded);
            teamScoreRemainder = exact - rounded;
        }

        private bool TryInteractWithCustomer(FoodIsekaiZPlayerState player, ArenaSlot2D slot)
        {
            if (slot.CustomerState == CustomerSlotState.WaitingForFood)
            {
                if (!slot.IsOrderRevealed) return false;
                if (player.HeldFood == FoodType.None)
                {
                    return false;
                }

                if (!HasDeliverableFood(player, slot))
                {
                    if (!player.TryConsumeFood(player.HeldFood)) return false;
                    PlayerSessionLog.RecordWrongFood(player.PlayerId);
                    WrongFoodDiscarded?.Invoke(player, slot);
                    return true;
                }

                bool delivered = false;
                float waited = slot.WaitedSeconds;
                for (int i = player.HeldFoods.Count - 1; i >= 0; i--)
                {
                    FoodType food = player.HeldFoods[i];
                    float waitBar = slot.OrderTimeNormalized;
                    if (!slot.TryServeFood(food, EffectiveEatingSeconds)) continue;
                    player.TryConsumeFood(food);
                    AddPlayerAndTeamScore(player.PlayerId, GetServeScore(food, slot));
                    PlayerSessionLog.RecordDishServed(player.PlayerId, food);
                    if (slot.CustomerState == CustomerSlotState.Eating)
                        CompleteServedOrder(slot, player.PlayerId, waited, waitBar);
                    FoodServed?.Invoke(player, slot);
                    delivered = true;
                }
                return delivered;
            }

            if (slot.CustomerState != CustomerSlotState.MoneyAvailable || slot.IsAutomaticCollectionPending)
            {
                return false;
            }

            // The whole pile goes straight into the team wallet, so the player's plate is never touched.
            if (slot.AvailableMoney <= 0) return false;
            PlayerSessionLog.RecordMoneyPileCollected(slot.MoneyWaitedSeconds);
            int collected = slot.CollectMoney();
            CreditMoneyDeposit(player.PlayerId, collected);
            PlayerMoneyCollected?.Invoke(player, slot, collected);
            ScheduleCustomer(IndexOfCustomerSlot(slot));
            return true;
        }

        private bool TryDepositMoney(FoodIsekaiZPlayerState player, ArenaSlot2D bank)
        {
            int deposited = player.DepositAllMoney();
            if (!CreditMoneyDeposit(player.PlayerId, deposited)) return false;

            PlayerMoneyDelivered?.Invoke(player, bank, deposited);
            return true;
        }

        // Settle once behind the break cover, before the intermission summary is shown.
        private void SettleOutstandingMoney()
        {
            FoodIsekaiZPlayerState[] players = FindObjectsByType<FoodIsekaiZPlayerState>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (FoodIsekaiZPlayerState player in players)
            {
                CreditMoneyDeposit(player.PlayerId, player.DepositAllMoney());
            }

            if (customerSlots == null) return;
            foreach (ArenaSlot2D slot in customerSlots)
            {
                // Served orders can outlive their offscreen NPC while presentation callbacks are pending.
                if (slot != null && (slot.CustomerState == CustomerSlotState.Eating ||
                    slot.CustomerState == CustomerSlotState.Completing))
                {
                    if (slot.CustomerState == CustomerSlotState.Eating) completedOrderCount++;
                    int reward = slot.OrderReward;
                    PlayerSessionLog.RecordCustomerPayment(reward);
                    slot.ClearCustomer();
                    CreditMoneyDeposit(0, reward);
                    continue;
                }
                if (slot == null || slot.CustomerState != CustomerSlotState.MoneyAvailable) continue;
                PlayerSessionLog.RecordMoneyPileLeft();
                CreditMoneyDeposit(0, slot.CollectMoney());
            }
        }

        // Unclaimed NPC piles have no player owner, so their deposit bonus belongs only to the team.
        private bool CreditMoneyDeposit(int playerId, int amount)
        {
            if (amount <= 0) return false;
            totalBankedMoney += amount;
            PlayerSessionLog.RecordBankDeposit(amount);
            BankedMoneyChanged?.Invoke(totalBankedMoney);
            if (playerId > 0)
            {
                AddPlayerAndTeamScore(playerId, bankDepositScore);
                PlayerMoneyDeposited?.Invoke(playerId, amount);
            }
            else
            {
                AddTeamOnlyScore(bankDepositScore);
            }
            return true;
        }

        private void AddPlayerAndTeamScore(int playerId, int amount)
        {
            if (amount == 0)
            {
                return;
            }

            int updatedPlayerScore = GetPlayerScore(playerId) + amount;
            PlayerScoreRecord record = FindPlayerScoreRecord(playerId);
            if (record == null)
            {
                record = new PlayerScoreRecord(playerId, updatedPlayerScore);
                if (playerScores == null)
                {
                    playerScores = new List<PlayerScoreRecord>();
                }

                playerScores.Add(record);
            }
            else
            {
                record.score = updatedPlayerScore;
            }

            PlayerScoreChanged?.Invoke(playerId, updatedPlayerScore);
            AddTeamScore(amount);
        }

        private PlayerScoreRecord FindPlayerScoreRecord(int playerId)
        {
            if (playerScores == null)
            {
                return null;
            }

            for (int i = 0; i < playerScores.Count; i++)
            {
                PlayerScoreRecord record = playerScores[i];
                if (record != null && record.playerId == playerId)
                {
                    return record;
                }
            }

            return null;
        }

        private void AddTeamOnlyScore(int amount)
        {
            teamOnlyScore += amount;
            AddTeamScore(amount);
        }

        private void AddTeamScore(int amount)
        {
            if (amount == 0)
            {
                return;
            }

            // Keep the signed balance so penalties at zero still count against later earnings and the final bonus.
            teamScore += amount;
            TeamScoreChanged?.Invoke(TeamScore);
        }

        private void SpawnReadyCustomers()
        {
            // Keep the final seconds of the wave free of new arrivals before the break.
            if (IsNewCustomerEntryClosed)
            {
                return;
            }

            int activeCustomers = CountActiveCustomers();
            if (activeCustomers >= maximumActiveCustomers)
            {
                return;
            }

            for (int i = 0; i < customerSlots.Length && activeCustomers < maximumActiveCustomers; i++)
            {
                ArenaSlot2D slot = customerSlots[i];
                if (slot == null || slot.CustomerState != CustomerSlotState.Empty ||
                    i >= nextCustomerSpawnTimes.Length || Time.time < nextCustomerSpawnTimes[i])
                {
                    continue;
                }

                SpawnCustomer(slot, i);
                nextCustomerSpawnTimes[i] = float.PositiveInfinity;
                activeCustomers++;
            }
        }

        private void SpawnCustomer(ArenaSlot2D slot, int slotIndex)
        {
            if (slot == null)
            {
                return;
            }

            bool special = SpecialMenuFood != FoodType.None &&
                UnityEngine.Random.value < perks.GetAmount(PerkEffect.SpecialMenu, 0);
            FoodType food = special ? SpecialMenuFood : foodOrderGenerator.PickRandomFood(
                customerSlots,
                slotIndex,
                foodOptions, SpecialMenuFood);
            if (food == FoodType.None) return;
            int dishCount = MealOrderRules.GetDishCount(CurrentWaveNumber, UnityEngine.Random.Range(0, 1000000) / 1000000d);
            var menus = new List<FoodType> { food };
            while (menus.Count < dishCount)
            {
                FoodType next = foodOrderGenerator.PickRandomFood(customerSlots, slotIndex, foodOptions,
                    special ? FoodType.None : SpecialMenuFood, menus);
                if (next == FoodType.None) break;
                menus.Add(next);
            }
            bool omakase = UnityEngine.Random.value < perks.GetAmount(PerkEffect.Omakase, 0);
            int reward = 0;
            for (int dish = 0; dish < menus.Count; dish++)
                reward += UnityEngine.Random.Range(
                    Mathf.Min(moneyRewardRange.x, moneyRewardRange.y),
                    Mathf.Max(moneyRewardRange.x, moneyRewardRange.y) + 1);
            double multiDishMultiplier = perks.GetOrderRewardMultiplier(menus.Count);
            // Glad adds five coins once per order before order-wide reward multipliers.
            reward = (int)Math.Round((reward + perks.GetAmount(PerkEffect.Payment, 0)) *
                multiDishMultiplier * (special ? 2 : 1), MidpointRounding.AwayFromZero);
            slot.ConfigureCustomer(food, orderTimeLimitSeconds + (float)perks.GetAmount(PerkEffect.Patience, 0),
                reward, menus.Count >= 2 ? menus[1] : FoodType.None, omakase, special,
                menus.Count >= 3 ? menus[2] : FoodType.None);
            CustomerRequestedFood?.Invoke(slot, food);
        }

        private void SelectSpecialMenu()
        {
            if (specialMenuWave == CurrentWaveNumber && SpecialMenuFood != FoodType.None &&
                perks.HasEffect(PerkEffect.SpecialMenu)) return;
            SpecialMenuFood = FoodType.None;
            specialMenuWave = CurrentWaveNumber;
            if (!perks.HasEffect(PerkEffect.SpecialMenu)) return;
            var menus = new List<FoodType>();
            if (foodOptions == null) return;
            foreach (FoodOption option in foodOptions)
                if (IsOrderable(option) && !menus.Contains(option.food)) menus.Add(option.food);
            if (menus.Count > 0) SpecialMenuFood = menus[UnityEngine.Random.Range(0, menus.Count)];
        }

        private void ScheduleCustomer(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= nextCustomerSpawnTimes.Length)
            {
                return;
            }

            float min = Mathf.Max(0f, Mathf.Min(customerRespawnDelaySeconds.x, customerRespawnDelaySeconds.y));
            float max = Mathf.Max(min, Mathf.Max(customerRespawnDelaySeconds.x, customerRespawnDelaySeconds.y));
            nextCustomerSpawnTimes[slotIndex] = Time.time + UnityEngine.Random.Range(min, max);
        }

        private int PickRandomEmptySlotIndex()
        {
            int emptyCount = 0;
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null && customerSlots[i].CustomerState == CustomerSlotState.Empty)
                {
                    emptyCount++;
                }
            }

            if (emptyCount == 0)
            {
                return -1;
            }

            int selected = UnityEngine.Random.Range(0, emptyCount);
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] == null || customerSlots[i].CustomerState != CustomerSlotState.Empty)
                {
                    continue;
                }

                if (selected-- == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private FoodOption GetFoodOption(FoodType food)
        {
            if (foodOptions == null)
            {
                return null;
            }

            for (int i = 0; i < foodOptions.Length; i++)
            {
                if (foodOptions[i] != null && foodOptions[i].food == food)
                {
                    return foodOptions[i];
                }
            }

            return null;
        }

        private static bool IsOrderable(FoodOption option)
        {
            return option != null && option.canBeOrdered && option.food >= FoodType.Food1 && option.food <= FoodType.Food5;
        }

        private int CountActiveCustomers()
        {
            int count = 0;
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null && customerSlots[i].HasCustomer)
                {
                    count++;
                }
            }

            return count;
        }

        private bool HasNonEmptyCustomerSlot()
        {
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null && customerSlots[i].CustomerState != CustomerSlotState.Empty)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasPendingCustomerSpawn()
        {
            if (nextCustomerSpawnTimes == null || nextCustomerSpawnTimes.Length != customerSlots.Length)
            {
                return false;
            }

            for (int i = 0; i < nextCustomerSpawnTimes.Length; i++)
            {
                if (!float.IsInfinity(nextCustomerSpawnTimes[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private int CountUsableCustomerSlots()
        {
            int count = 0;
            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] != null)
                {
                    count++;
                }
            }

            return count;
        }

        private int IndexOfCustomerSlot(ArenaSlot2D slot)
        {
            if (customerSlots == null)
            {
                return -1;
            }

            for (int i = 0; i < customerSlots.Length; i++)
            {
                if (customerSlots[i] == slot)
                {
                    return i;
                }
            }

            return -1;
        }

        [ContextMenu("Validate Slot Layout")]
        private void ValidateSlotLayout()
        {
            if (customerSlots == null || customerSlots.Length != CustomerSlotCapacity)
            {
                Debug.LogWarning("[FoodIsekaiZ] Customer area should contain exactly C1-C6.", this);
            }

            if (stationSlots == null || stationSlots.Length != 6)
            {
                Debug.LogWarning("[FoodIsekaiZ] Station area should contain F1-F5 and one Bank.", this);
            }

            ValidateSlotTypes(customerSlots, ArenaSlotType.Customer);
            if (stationSlots == null)
            {
                return;
            }

            int foodStationCount = 0;
            int depositCount = 0;
            for (int i = 0; i < stationSlots.Length; i++)
            {
                if (stationSlots[i] == null)
                {
                    continue;
                }

                if (stationSlots[i].SlotType == ArenaSlotType.FoodStation)
                {
                    foodStationCount++;
                }
                else if (stationSlots[i].SlotType == ArenaSlotType.MoneyDeposit)
                {
                    depositCount++;
                }
            }

            if (foodStationCount != 5 || depositCount != 1)
            {
                Debug.LogWarning($"[FoodIsekaiZ] Bottom layout requires Food 5 + Bank 1 (currently {foodStationCount} + {depositCount}).", this);
            }
        }

        private static void ValidateSlotTypes(ArenaSlot2D[] slots, ArenaSlotType expectedType)
        {
            if (slots == null)
            {
                return;
            }

            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && slots[i].SlotType != expectedType)
                {
                    Debug.LogWarning($"[FoodIsekaiZ] Slot '{slots[i].SlotId}' should be {expectedType}.", slots[i]);
                }
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            initialActiveCustomers = Mathf.Clamp(initialActiveCustomers, 0, CustomerSlotCapacity);
            maximumActiveCustomers = Mathf.Clamp(maximumActiveCustomers, 1, CustomerSlotCapacity);
            initialActiveCustomers = Mathf.Min(initialActiveCustomers, maximumActiveCustomers);
            orderTimeLimitSeconds = Mathf.Max(1f, orderTimeLimitSeconds);
            customerRespawnDelaySeconds.x = Mathf.Max(0f, customerRespawnDelaySeconds.x);
            customerRespawnDelaySeconds.y = Mathf.Max(customerRespawnDelaySeconds.x, customerRespawnDelaySeconds.y);
            eatingDurationSeconds = Mathf.Max(0.1f, eatingDurationSeconds);
            moneyRewardRange.x = Mathf.Max(0, moneyRewardRange.x);
            moneyRewardRange.y = Mathf.Max(0, moneyRewardRange.y);
            correctServeScore = Mathf.Max(0, correctServeScore);
            bankDepositScore = Mathf.Max(0, bankDepositScore);
            escapedCustomerPenalty = Mathf.Max(0, escapedCustomerPenalty);
            leftoverCoinsPerBonus = Mathf.Max(1, leftoverCoinsPerBonus);
            leftoverBonusScore = Mathf.Max(0, leftoverBonusScore);
            EnsureMealWaveConfiguration();
        }
#endif
    }
}
