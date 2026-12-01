using FoodIsekaiZ.Localization;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The line a guide says after the greeting in this speech bubble. It sits on the authored bubble;
    // ShowFollowUp rewrites that same bubble (no copy, so it keeps its place behind the guide) to
    // show the follow-up words without the heading and speak the follow-up voice.
    [DisallowMultipleComponent]
    public sealed class GuideFollowUpLine : MonoBehaviour
    {
        // The greeting's heading (such as "Hi! I'm Lunar,"), hidden in the follow-up copy.
        [SerializeField] private GameObject heading;
        // The body text of the bubble, which the copy fills with the follow-up words.
        [SerializeField] private LocalizedText body;
        [SerializeField, TextArea] private string english;
        [SerializeField, TextArea] private string thai;
        [SerializeField] private AudioClip englishVoice;
        [SerializeField] private AudioClip thaiVoice;

        // Switches this bubble's text and voice to the follow-up line; call it while the bubble is closed.
        public void ShowFollowUp()
        {
            if (heading != null) heading.SetActive(false);
            if (body != null) body.SetWords(english, thai);
            LocalizedVoice voice = GetComponent<LocalizedVoice>();
            if (voice != null) voice.SetClips(englishVoice, thaiVoice);
        }
    }
}
