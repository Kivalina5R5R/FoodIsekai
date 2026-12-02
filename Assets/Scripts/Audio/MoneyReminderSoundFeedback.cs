using FoodIsekaiZ.Display;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Each coin pile emits one cue when its visible reminder cycle begins.
    public sealed class MoneyReminderSoundFeedback : MonoBehaviour
    {
        [SerializeField] private FloorAnimatedSprite[] coinPiles;
        [SerializeField] private GameSoundPlayer soundPlayer;
        // A pile that has waited this long reminds the players more loudly.
        [SerializeField, Min(0f)] private float urgentAfterSeconds = 12f;
        [SerializeField, Range(0f, 12f)] private float urgentExtraGainDb = 5f;

        private void OnEnable()
        {
            if (coinPiles == null) return;
            foreach (FloorAnimatedSprite pile in coinPiles)
                if (pile != null) pile.ReminderStarted += PlayReminder;
        }

        private void OnDisable()
        {
            if (coinPiles == null) return;
            foreach (FloorAnimatedSprite pile in coinPiles)
                if (pile != null) pile.ReminderStarted -= PlayReminder;
        }

        private void PlayReminder(float waitedSeconds) => soundPlayer?.TryPlay(GameSoundCue.MoneyReminder, false, 1f,
            waitedSeconds >= urgentAfterSeconds ? urgentExtraGainDb : 0f);
    }
}
