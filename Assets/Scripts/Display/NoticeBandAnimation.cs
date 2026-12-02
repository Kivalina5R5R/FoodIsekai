using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Opens a wide notice band like a curtain, holds it for reading, then folds it away.
    // All motion is relative to the authored scale and positions, which return when the notice is disabled.
    public sealed class NoticeBandAnimation : MonoBehaviour
    {
        [SerializeField] private RectTransform band;
        [SerializeField] private CanvasGroup bandGroup;
        // The words and stars, which arrive after the band has begun to open and leave before it closes.
        [SerializeField] private CanvasGroup contentGroup;
        [SerializeField] private RectTransform leftStars;
        [SerializeField] private RectTransform rightStars;
        [SerializeField, Min(0.05f)] private float enterSeconds = 0.6f;
        [SerializeField, Min(0.05f)] private float exitSeconds = 0.5f;
        // How far the stars glide outwards while the words appear.
        [SerializeField, Min(0f)] private float starTravel = 36f;
        private Vector3 bandScale;
        private Vector2 leftPosition;
        private Vector2 rightPosition;
        private float startedAt;
        private float holdSeconds;

        private float Age => Time.unscaledTime - startedAt;
        // True from the moment the band starts folding away.
        public bool IsLeaving => Age >= enterSeconds + holdSeconds;
        public bool IsFinished => Age >= enterSeconds + holdSeconds + exitSeconds;

        private void Awake()
        {
            bandScale = band.localScale;
            leftPosition = leftStars.anchoredPosition;
            rightPosition = rightStars.anchoredPosition;
        }

        // Starts from the beginning and stays fully open for the given reading time.
        public void Play(float readingSeconds)
        {
            startedAt = Time.unscaledTime;
            holdSeconds = readingSeconds;
            gameObject.SetActive(true);
            Apply(0f);
        }

        private void Update()
        {
            float exitAge = Age - enterSeconds - holdSeconds;
            Apply(exitAge > 0f ? 1f - exitAge / exitSeconds : Age / enterSeconds);
        }

        // Zero is fully hidden and one is fully open; leaving plays the same path backwards.
        private void Apply(float progress)
        {
            float open = Smooth(progress / 0.75f);
            float content = Smooth((progress - 0.4f) / 0.6f);
            band.localScale = Vector3.Scale(bandScale, new Vector3(1f, Mathf.Lerp(0.06f, 1f, open), 1f));
            bandGroup.alpha = Smooth(progress / 0.45f);
            contentGroup.alpha = content;
            Vector2 inward = Vector2.right * (starTravel * (1f - content));
            leftStars.anchoredPosition = leftPosition + inward;
            rightStars.anchoredPosition = rightPosition - inward;
        }

        // The same soft easing at both ends as the perk cards and menu.
        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        private void OnDisable() => Apply(1f);
    }
}
