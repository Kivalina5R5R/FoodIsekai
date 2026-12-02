using FoodIsekaiZ.Localization;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The wall's short closing line, shown when the team has nothing left to buy before the break is over.
    public sealed class PerkShopNotice : MonoBehaviour
    {
        [SerializeField] private LocalizedText message;
        [SerializeField, Min(0.1f)] private float showSeconds = 2f;
        private float shownAt;

        public bool HasFinished => Time.unscaledTime - shownAt >= showSeconds;

        public void Show(bool outOfCoins)
        {
            shownAt = Time.unscaledTime;
            if (message != null)
            {
                if (outOfCoins) message.SetWords("Out of coins, let's go!", "เหรียญหมดแล้ว ไปต่อกันเลย!");
                else message.SetWords("All set, let's go!", "เลือกครบแล้ว ไปต่อกันเลย!");
            }
            gameObject.SetActive(true);
        }

        public void Hide() => gameObject.SetActive(false);
    }
}
