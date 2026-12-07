using System;
using FoodIsekaiZ.Localization;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The words and voice of Lunar's shop bubble for each break: the small-card shop after breakfast
    // (P-01) and the one-card big shop after lunch (P-02). It sits on the authored bubble, which has a
    // main text and a second, smaller text; Show rewrites both and swaps the voice before she speaks.
    [DisallowMultipleComponent]
    public sealed class PerkGuideLine : MonoBehaviour
    {
        [Serializable]
        private sealed class Line
        {
            [SerializeField, TextArea] private string english;
            [SerializeField, TextArea] private string thai;
            [SerializeField, TextArea] private string secondEnglish;
            [SerializeField, TextArea] private string secondThai;
            [SerializeField] private AudioClip englishVoice;
            [SerializeField] private AudioClip thaiVoice;

            public void ApplyTo(LocalizedText main, LocalizedText second, LocalizedVoice voice)
            {
                if (main != null) main.SetWords(english, thai);
                if (second != null) second.SetWords(secondEnglish, secondThai);
                if (voice != null) voice.SetClips(englishVoice, thaiVoice);
            }
        }

        [SerializeField] private LocalizedText mainText;
        [SerializeField] private LocalizedText secondText;
        [SerializeField] private Line smallShop = new Line();
        [SerializeField] private Line bigShop = new Line();

        // Call while the bubble is closed, before the guide walks in.
        public void Show(bool big)
        {
            (big ? bigShop : smallShop).ApplyTo(mainText, secondText, GetComponent<LocalizedVoice>());
        }
    }
}
