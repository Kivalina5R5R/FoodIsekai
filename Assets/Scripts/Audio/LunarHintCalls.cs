using FoodIsekaiZ.Gameplay;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Lunar's first-time hints during the meals (H-01 to H-07). Each hint is said once per round, the
    // first time its moment comes while she is silent; if she is talking then, the hint waits for the
    // next time the same thing happens. The round restarts by reloading the scene, which resets them.
    public sealed class LunarHintCalls : MonoBehaviour
    {
        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [SerializeField] private LunarVoice voice;
        // H-01 plays this long after breakfast opens if nobody has picked up food yet.
        [SerializeField, Min(0f)] private float grabFoodHintSeconds = 8f;
        // H-07 plays when this many tables hold uncollected money at once.
        [SerializeField, Min(1)] private int moneyPilesForHint = 3;

        private readonly System.Collections.Generic.HashSet<LunarVoiceLine> said =
            new System.Collections.Generic.HashSet<LunarVoiceLine>();
        private bool foodPickedUp;
        private float breakfastStartedAt = -1f;
        private MealWavePhase lastPhase;
        private int lastWave;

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
            TrySay(LunarVoiceLine.HintFollowArrow);
        }

        private void OnWrongDish(FoodIsekaiZPlayerState player, ArenaSlot2D slot) => TrySay(LunarVoiceLine.HintWrongDish);

        private void OnMoneyPlaced(ArenaSlot2D slot, int amount) => TrySay(LunarVoiceLine.HintCollectMoney);

        // Only a customer who runs out of patience during service; the meal's end also sends away
        // everyone still waiting, which is not the players being slow.
        private void OnCustomerLeft(ArenaSlot2D slot)
        {
            if (gameManager.CurrentMealWavePhase == MealWavePhase.Active) TrySay(LunarVoiceLine.HintCustomerLeft);
        }

        private void OnOrderPlaced(ArenaSlot2D slot, FoodType food)
        {
            if (slot != null && slot.OrderDishCount > 1) TrySay(LunarVoiceLine.HintManyOrders);
        }

        private void TrySay(LunarVoiceLine line)
        {
            if (!InMeal || said.Contains(line)) return;
            if (voice.TrySayNow(line)) said.Add(line);
        }

        // The grab-food timer and the money count have no event, so they are checked every frame.
        private void Update()
        {
            TrackBreakfastStart();
            if (!InMeal) return;

            if (!foodPickedUp && breakfastStartedAt >= 0f &&
                Time.time - breakfastStartedAt >= grabFoodHintSeconds)
                TrySay(LunarVoiceLine.HintGrabFood);

            if (!said.Contains(LunarVoiceLine.HintMoneyPiling) && CountMoneyPiles() >= moneyPilesForHint)
                TrySay(LunarVoiceLine.HintMoneyPiling);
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
