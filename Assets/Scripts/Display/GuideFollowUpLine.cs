using System;
using FoodIsekaiZ.Localization;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The lines a guide says after the greeting in this speech bubble, in order. It sits on the
    // authored bubble; ShowFollowUp rewrites that same bubble (no copy, so it keeps its place behind
    // the guide) to show a follow-up's words without the heading and speak its voice.
    // Lunar's intro uses three: the number cards (I-02), how to play (I-03) and "All set" (I-04).
    // A long line can have a second page: its words replace the first page once the voice reaches
    // the pause between them, like a subtitle, so each page stays short enough to read.
    [DisallowMultipleComponent]
    public sealed class GuideFollowUpLine : MonoBehaviour
    {
        [Serializable]
        private sealed class Line
        {
            [SerializeField, TextArea] private string english;
            [SerializeField, TextArea] private string thai;
            [SerializeField] private AudioClip englishVoice;
            [SerializeField] private AudioClip thaiVoice;
            // Leave both second-page strings empty for a one-page line.
            [SerializeField, TextArea] private string secondEnglish;
            [SerializeField, TextArea] private string secondThai;
            // Seconds into each language's voice clip where the second page appears.
            [SerializeField, Min(0f)] private float englishSecondAt;
            [SerializeField, Min(0f)] private float thaiSecondAt;
            // Speaks the line with the bubble and its words hidden.
            [SerializeField] private bool voiceOnly;

            public bool VoiceOnly => voiceOnly;

            public bool HasSecondPage => !string.IsNullOrEmpty(secondEnglish);

            public void ApplyTo(LocalizedText body, LocalizedVoice voice)
            {
                if (body != null) body.SetWords(english, thai);
                if (voice != null) voice.SetClips(englishVoice, thaiVoice);
            }

            // True once this line's own voice, in the current language, has reached its second page.
            public bool IsAtSecondPage(AudioSource source)
            {
                if (source == null || !source.isPlaying) return false;
                bool thaiMode = GameLanguage.IsThai;
                AudioClip clip = thaiMode ? thaiVoice : englishVoice;
                return clip != null && source.clip == clip &&
                    source.time >= (thaiMode ? thaiSecondAt : englishSecondAt);
            }

            public void ApplySecondPage(LocalizedText body)
            {
                if (body != null) body.SetWords(secondEnglish, secondThai);
            }
        }

        // The greeting's heading (such as "Hi! I'm Lunar,"), hidden in the follow-ups.
        [SerializeField] private GameObject heading;
        // The body text of the bubble, which each follow-up fills with its words.
        [SerializeField] private LocalizedText body;
        [SerializeField] private Line[] lines = new Line[0];
        private Line pendingSecondPage;
        private AudioSource voiceSource;

        public int Count => lines != null ? lines.Length : 0;

        private void Awake()
        {
            voiceSource = GetComponent<AudioSource>();
        }

        // Switches this bubble's text and voice to the follow-up at the index (0 is the first after
        // the greeting); call it while the bubble is closed.
        public void ShowFollowUp(int index)
        {
            if (index < 0 || index >= Count) return;
            if (heading != null) heading.SetActive(false);
            Line line = lines[index];
            line.ApplyTo(body, GetComponent<LocalizedVoice>());
            pendingSecondPage = line.HasSecondPage ? line : null;
            SetBubbleShown(!line.VoiceOnly);
        }

        // Hides or shows the bubble's own background and its words; the voice on this object
        // plays either way.
        private void SetBubbleShown(bool shown)
        {
            UnityEngine.UI.Graphic background = GetComponent<UnityEngine.UI.Graphic>();
            if (background != null) background.enabled = shown;
            if (body != null) body.gameObject.SetActive(shown);
        }

        private void Update()
        {
            if (pendingSecondPage == null || !pendingSecondPage.IsAtSecondPage(voiceSource)) return;
            pendingSecondPage.ApplySecondPage(body);
            pendingSecondPage = null;
        }
    }
}
