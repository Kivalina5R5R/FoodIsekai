using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Fades one shop card or floor tile and shows its authored "not enough coins" tag.
    // The tag has its own canvas group that ignores this one, so it stays fully opaque.
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class PerkUnavailableLook : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private GameObject notice;
        [SerializeField, Range(0f, 1f)] private float unavailableAlpha = 0.6f;

        public void Show(bool unavailable)
        {
            if (notice != null && notice.activeSelf != unavailable) notice.SetActive(unavailable);
            if (group != null) group.alpha = unavailable ? unavailableAlpha : 1f;
        }
    }
}
