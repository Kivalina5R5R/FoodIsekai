using FoodIsekaiZ.Localization;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The wall's short closing line, shown when the team has nothing left to buy before the break is over.
    public sealed class PerkShopNotice : MonoBehaviour
    {
        [SerializeField] private LocalizedText message;
        [SerializeField] private NoticeBandAnimation bandAnimation;
        // Reading time while the band is fully open; its entrance and exit play on top of this.
        [SerializeField, Min(0.1f)] private float showSeconds = 2f;

        // The reading time is over and the notice is on its way out.
        public bool HasBeenRead => bandAnimation.IsLeaving;
        public bool HasFinished => bandAnimation.IsFinished;

        public void Show(bool outOfCoins)
        {
            if (message != null)
            {
                if (outOfCoins) message.SetWords("Out of coins, let's go!", "เหรียญหมดแล้ว ไปต่อกันเลย!");
                else message.SetWords("All set, let's go!", "เลือกครบแล้ว ไปต่อกันเลย!");
            }
            bandAnimation.Play(showSeconds);
        }

        public void Hide() => gameObject.SetActive(false);
    }
}
