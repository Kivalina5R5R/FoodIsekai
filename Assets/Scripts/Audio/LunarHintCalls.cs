using System.Collections.Generic;
using FoodIsekaiZ.Configuration;
using FoodIsekaiZ.Gameplay;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Lunar's hints during the meals (H-01 to H-07). Teaching hints play once per round; hints about
    // things that keep happening (a wrong dish, a customer leaving, big orders) can play again after
    // their own cooldown, and H-01 and H-07 repeat a few times while their situation lasts. Any two
    // hints are at least hintGapSeconds apart. A hint that comes while she is talking, or too soon
    // after the last hint, waits its turn when she will be free within hintWaitSeconds; if that is
    // further off it is dropped and comes back the next time the same thing happens. All numbers come from
    // GameFlowConfig.json; the round restarts by reloading the scene, which resets every count.
    public sealed class LunarHintCalls : MonoBehaviour
    {
        private readonly struct HintRule
        {
            public HintRule(float cooldown, int maxCount)
            {
                Cooldown = cooldown;
                MaxCount = maxCount;
            }

            // Seconds before the same hint may play again.
            public float Cooldown { get; }
            // Most times per round; 0 means no limit.
            public int MaxCount { get; }
        }

        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [SerializeField] private LunarVoice voice;
        // H-01 plays this long after breakfast opens if nobody has picked up food yet.
        [SerializeField, Min(0f)] private float grabFoodHintSeconds = 8f;
        // H-07 plays when this many tables hold uncollected money at once.
        [SerializeField, Min(1)] private int moneyPilesForHint = 3;

        private readonly Dictionary<LunarVoiceLine, HintRule> rules = new Dictionary<LunarVoiceLine, HintRule>();
        private readonly Dictionary<LunarVoiceLine, float> lastSaidAt = new Dictionary<LunarVoiceLine, float>();
        private readonly Dictionary<LunarVoiceLine, int> timesSaid = new Dictionary<LunarVoiceLine, int>();
        // The last reason each hint was skipped, so a hint checked every frame logs once per reason.
        private readonly Dictionary<LunarVoiceLine, string> lastSkipReason = new Dictionary<LunarVoiceLine, string>();
        private float hintGapSeconds;
        private float hintWaitSeconds;
        private float lastHintEndedAt = float.NegativeInfinity;
        private bool hintPlaying;
        // Hints waiting their turn, in the order they came, each with the time it gives up.
        private readonly List<LunarVoiceLine> pending = new List<LunarVoiceLine>();
        private readonly Dictionary<LunarVoiceLine, float> pendingUntil = new Dictionary<LunarVoiceLine, float>();
        private bool foodPickedUp;
        private float breakfastStartedAt = -1f;
        private MealWavePhase lastPhase;
        private int lastWave;

        private void Awake()
        {
            GameFlowConfig config = GameFlowConfig.Load();
            hintGapSeconds = Mathf.Max(0f, config.hintGapSeconds);
            hintWaitSeconds = Mathf.Max(0f, config.hintWaitSeconds);
            rules[LunarVoiceLine.HintGrabFood] = new HintRule(config.hintGrabFoodCooldown, Mathf.Max(0, config.hintGrabFoodMax));
            rules[LunarVoiceLine.HintFollowArrow] = new HintRule(0f, 1);
            rules[LunarVoiceLine.HintWrongDish] = new HintRule(config.hintWrongDishCooldown, 0);
            rules[LunarVoiceLine.HintCollectMoney] = new HintRule(0f, 1);
            rules[LunarVoiceLine.HintCustomerLeft] = new HintRule(config.hintCustomerLeftCooldown, 0);
            rules[LunarVoiceLine.HintManyOrders] = new HintRule(config.hintManyOrdersCooldown, 0);
            rules[LunarVoiceLine.HintMoneyPiling] = new HintRule(config.hintMoneyPilingCooldown, Mathf.Max(0, config.hintMoneyPilingMax));
        }

        private void OnEnable()
        {
            if (gameManager == null || voice == null)
            {
                Debug.LogError("[LunarHintCalls] Assign the game manager and Lunar's voice.", this);
                enabled = false;
                return;
            }
            lastPhase = gameManager.CurrentMealWavePhase;
            lastWave = gameManager.CurrentWaveNumber;
            gameManager.FoodPickedUp += OnFoodPickedUp;
            gameManager.WrongFoodDiscarded += OnWrongDish;
            gameManager.CustomerMoneySpawned += OnMoneyPlaced;
            gameManager.CustomerOrderExpired += OnCustomerLeft;
            gameManager.CustomerRequestedFood += OnOrderPlaced;
        }

        private void OnDisable()
        {
            if (gameManager == null) return;
            gameManager.FoodPickedUp -= OnFoodPickedUp;
            gameManager.WrongFoodDiscarded -= OnWrongDish;
            gameManager.CustomerMoneySpawned -= OnMoneyPlaced;
            gameManager.CustomerOrderExpired -= OnCustomerLeft;
            gameManager.CustomerRequestedFood -= OnOrderPlaced;
        }

        // Hints belong to the meals, while customers are being served.
        private bool InMeal
        {
            get
            {
                MealWavePhase phase = gameManager.CurrentMealWavePhase;
                return phase == MealWavePhase.Active || phase == MealWavePhase.Clearing;
            }
        }

        private void OnFoodPickedUp(FoodIsekaiZPlayerState player, ArenaSlot2D slot)
        {
            foodPickedUp = true;
            TrySay(LunarVoiceLine.HintFollowArrow, true);
        }

        private void OnWrongDish(FoodIsekaiZPlayerState player, ArenaSlot2D slot) =>
            TrySay(LunarVoiceLine.HintWrongDish, true);

        private void OnMoneyPlaced(ArenaSlot2D slot, int amount) => TrySay(LunarVoiceLine.HintCollectMoney, true);

        // Only a customer who runs out of patience during service; the meal's end also sends away
        // everyone still waiting, which is not the players being slow.
        private void OnCustomerLeft(ArenaSlot2D slot)
        {
            if (gameManager.CurrentMealWavePhase == MealWavePhase.Active) TrySay(LunarVoiceLine.HintCustomerLeft, true);
        }

        private void OnOrderPlaced(ArenaSlot2D slot, FoodType food)
        {
            if (slot != null && slot.OrderDishCount > 1) TrySay(LunarVoiceLine.HintManyOrders, true);
        }

        // Event hints may wait for her when she is busy; the hints checked every frame need not,
        // because their check comes round again next frame.
        private void TrySay(LunarVoiceLine line, bool waitIfBusy)
        {
            if (!InMeal) return;
            string reason = SkipReason(line);
            // Too soon after the last hint is a wait, like her talking; the other reasons are final.
            if (reason != null && reason != "gap")
            {
                LogSkip(line, reason);
                return;
            }
            if (reason == null && voice.TrySayNow(line, OnHintEnded))
            {
                Mark(line);
                return;
            }
            if (!waitIfBusy || pending.Contains(line)) return;
            float wait = SecondsUntilFree();
            if (wait > hintWaitSeconds)
            {
                LogSkip(line, "busy-long");
                return;
            }
            pending.Add(line);
            // A little slack, so a line that ends a frame late does not cost the hint its turn.
            pendingUntil[line] = Time.time + wait + 0.5f;
        }

        // How long until a hint could start: her lines still to say, or the rest of the gap after the
        // last hint, whichever is longer. An on-screen bubble's end is unknown, so it counts as the
        // longest allowed wait.
        private float SecondsUntilFree()
        {
            float talking = voice.SecondsUntilFree;
            if (talking < 0f) talking = hintWaitSeconds;
            float gap = hintPlaying ? hintGapSeconds : Mathf.Max(0f, hintGapSeconds - (Time.time - lastHintEndedAt));
            return Mathf.Max(talking, gap);
        }

        // Null when the hint may play now; otherwise why it may not.
        private string SkipReason(LunarVoiceLine line)
        {
            if (!rules.TryGetValue(line, out HintRule rule)) return null;
            timesSaid.TryGetValue(line, out int count);
            if (rule.MaxCount > 0 && count >= rule.MaxCount) return "max";
            if (lastSaidAt.TryGetValue(line, out float saidAt) && Time.time - saidAt < rule.Cooldown) return "cooldown";
            if (hintPlaying || Time.time - lastHintEndedAt < hintGapSeconds) return "gap";
            return null;
        }

        private void Mark(LunarVoiceLine line)
        {
            hintPlaying = true;
            lastSaidAt[line] = Time.time;
            timesSaid.TryGetValue(line, out int count);
            timesSaid[line] = count + 1;
            lastSkipReason.Remove(line);
            pending.Remove(line);
        }

        private void OnHintEnded()
        {
            hintPlaying = false;
            lastHintEndedAt = Time.time;
        }

        // Shown in Player.log at the venue, to see why a hint was not heard.
        private void LogSkip(LunarVoiceLine line, string reason)
        {
            if (lastSkipReason.TryGetValue(line, out string last) && last == reason) return;
            lastSkipReason[line] = reason;
            Debug.Log($"[LunarHint] skip {line}: {reason}", this);
        }

        // The grab-food timer and the money count have no event, so they are checked every frame.
        private void Update()
        {
            TrackBreakfastStart();
            TryPending();
            if (!InMeal) return;

            if (!foodPickedUp && breakfastStartedAt >= 0f &&
                Time.time - breakfastStartedAt >= grabFoodHintSeconds)
                TrySay(LunarVoiceLine.HintGrabFood, false);

            if (CountMoneyPiles() >= moneyPilesForHint)
                TrySay(LunarVoiceLine.HintMoneyPiling, false);
        }

        // Waiting hints play in the order they came once she is free and the gap has passed; one whose
        // time ran out is dropped and comes back the next time its moment happens.
        private void TryPending()
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                LunarVoiceLine line = pending[i];
                if (InMeal && Time.time <= pendingUntil[line]) continue;
                pending.RemoveAt(i);
                LogSkip(line, InMeal ? "busy-timeout" : "meal-ended");
            }
            if (pending.Count == 0 || voice.IsBusy || hintPlaying || Time.time - lastHintEndedAt < hintGapSeconds) return;
            LunarVoiceLine next = pending[0];
            pending.RemoveAt(0);
            TrySay(next, false);
        }

        private void TrackBreakfastStart()
        {
            MealWavePhase phase = gameManager.CurrentMealWavePhase;
            int wave = gameManager.CurrentWaveNumber;
            if (phase == lastPhase && wave == lastWave) return;
            lastPhase = phase;
            lastWave = wave;
            if (phase == MealWavePhase.Active && wave == 1) breakfastStartedAt = Time.time;
            // The grab-food hint is for breakfast only.
            else breakfastStartedAt = -1f;
        }

        private int CountMoneyPiles()
        {
            int piles = 0;
            foreach (ArenaSlot2D slot in gameManager.CustomerSlots)
                if (slot != null && slot.CustomerState == CustomerSlotState.MoneyAvailable) piles++;
            return piles;
        }
    }
}
