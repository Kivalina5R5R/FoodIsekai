using FoodIsekaiZ.Gameplay;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Lunar announces each meal as it opens (S-01 breakfast, S-02 lunch, S-03 dinner) and closes the
    // restaurant when dinner service ends (S-04).
    public sealed class LunarMealCalls : MonoBehaviour
    {
        [SerializeField] private FoodIsekaiZGameManager gameManager;
        [SerializeField] private LunarVoice voice;

        private MealWavePhase lastPhase;
        private int lastWave;

        private void OnEnable()
        {
            if (gameManager == null || voice == null)
            {
                Debug.LogError("[LunarMealCalls] Assign the game manager and Lunar's voice.", this);
                enabled = false;
                return;
            }
            lastPhase = gameManager.CurrentMealWavePhase;
            lastWave = gameManager.CurrentWaveNumber;
            gameManager.MealWaveDisplayChanged += OnMealChanged;
        }

        private void OnDisable()
        {
            if (gameManager != null) gameManager.MealWaveDisplayChanged -= OnMealChanged;
        }

        // The display also changes on every timer tick, so only a new phase or meal counts.
        private void OnMealChanged()
        {
            MealWavePhase phase = gameManager.CurrentMealWavePhase;
            int wave = gameManager.CurrentWaveNumber;
            if (phase == lastPhase && wave == lastWave) return;
            lastPhase = phase;
            lastWave = wave;

            if (phase == MealWavePhase.Active)
            {
                if (wave == 1) voice.Say(LunarVoiceLine.MealBreakfast);
                else if (wave == 2) voice.Say(LunarVoiceLine.MealLunch);
                else if (wave == 3) voice.Say(LunarVoiceLine.MealDinner);
                return;
            }

            if (phase == MealWavePhase.Clearing && wave == gameManager.TotalWaveCount)
                voice.Say(LunarVoiceLine.MealClosed);
        }
    }
}
