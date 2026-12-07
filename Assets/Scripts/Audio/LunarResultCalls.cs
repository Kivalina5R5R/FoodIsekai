using FoodIsekaiZ.Display;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Lunar on the results screen: "Kitchen's closed!" as TIME'S UP comes up (R-01), then "And today's
    // star employee is..." (R-02) while the player rows and the MVP badge wait for her, and a goodbye
    // a few seconds after the reveal has finished (R-03).
    public sealed class LunarResultCalls : MonoBehaviour
    {
        [SerializeField] private ResultRevealSequence reveal;
        [SerializeField] private LunarVoice voice;
        // Wait after the MVP reveal before the goodbye.
        [SerializeField, Min(0f)] private float goodbyeDelaySeconds = 5f;
        // The rows never wait longer than this for her, in case her lines are held up.
        [SerializeField, Min(1f)] private float maximumHoldSeconds = 12f;

        private bool started;
        private bool goodbyeSaid;
        private float holdStartedAt;
        private float goodbyeAt = -1f;

        private void OnEnable()
        {
            if (reveal == null || voice == null)
            {
                Debug.LogError("[LunarResultCalls] Assign the result reveal and Lunar's voice.", this);
                enabled = false;
                return;
            }
            reveal.RevealStarted += OnRevealStarted;
            reveal.RevealFinished += OnRevealFinished;
        }

        private void OnDisable()
        {
            if (reveal == null) return;
            reveal.RevealStarted -= OnRevealStarted;
            reveal.RevealFinished -= OnRevealFinished;
            reveal.HoldBeforeRows = false;
        }

        private void OnRevealStarted()
        {
            if (started) return;
            started = true;
            reveal.HoldBeforeRows = true;
            holdStartedAt = Time.unscaledTime;
            voice.Say(LunarVoiceLine.ResultsTimesUp);
            voice.Say(LunarVoiceLine.ResultsStarEmployee, ReleaseRows);
        }

        private void ReleaseRows() => reveal.HoldBeforeRows = false;

        private void OnRevealFinished()
        {
            if (goodbyeAt < 0f) goodbyeAt = Time.unscaledTime + goodbyeDelaySeconds;
        }

        // The results run while gameplay is paused, so the waits use real time.
        private void Update()
        {
            if (reveal.HoldBeforeRows && Time.unscaledTime - holdStartedAt >= maximumHoldSeconds) ReleaseRows();
            if (goodbyeSaid || goodbyeAt < 0f || Time.unscaledTime < goodbyeAt) return;
            goodbyeSaid = true;
            voice.Say(LunarVoiceLine.ResultsGoodbye);
        }
    }
}
