using FoodIsekaiZ.Audio;
using FoodIsekaiZ.Players;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // The ready-phase guide lives on a separately authored wall-display layer.
    public sealed class ReadyPhaseGuide : MonoBehaviour
    {
        [SerializeField] private PlayerReadySelection selection;
        [SerializeField] private MealMenuTransition menuTransition;
        [InspectorName("NPC Guide Player Prefab")]
        [SerializeField] private NpcGuidePresentation guidePrefab;
        [SerializeField, Range(0f, 1f)] private float standingWidthFraction = 0.55f;
        // The intro music fades out once Lunar has walked off.
        [SerializeField] private FoodIsekaiZBgmPlayer bgmPlayer;
        // Where Lunar says "spot" (English) and "จุด" (Thai) in the line that tells players where to
        // stand (her follow-up line when the bubble has one); the floor number spots appear at that word.
        // Measured from Lunar_Eng_HowTo and Lunar_Thai_HowTo.
        [SerializeField, Min(0f)] private float englishSpotSeconds = 6.6f;
        [SerializeField, Min(0f)] private float thaiSpotSeconds = 7.2f;
        private NpcGuidePresentation instance;
        private GuideFollowUpLine followUp;
        private bool followUpStarted;
        private bool spawned;
        private bool exitRequested;
        private bool coverRequested;
        private Vector2 exitPosition;
        public bool HasStartedExit => exitRequested;

        // The floor number spots appear when Lunar says "spot" / "จุด", or once she has finished speaking.
        // With a follow-up line, that is the line that names the spots.
        public bool IsReadyForSelection => guidePrefab == null ||
            (instance != null && (followUp == null || (followUpStarted && instance.HasOpenedDialogue)) &&
             (instance.HasFinishedSpeaking || HasReachedSpotWord()));

        private bool HasReachedSpotWord()
        {
            float cue = FoodIsekaiZ.Localization.GameLanguage.IsThai ? thaiSpotSeconds : englishSpotSeconds;
            return instance.VoiceSeconds >= cue;
        }

        // Ready selection waits for this departure before releasing gameplay.
        public bool TryFinish()
        {
            if (!exitRequested)
            {
                // Let Lunar finish her voiced intro; walking out would cut the line off.
                if (instance != null && instance.gameObject.activeInHierarchy && !instance.HasFinishedSpeaking)
                    return false;
                exitRequested = true;
                if (instance != null) instance.WalkOut(exitPosition);
            }
            bool departed = instance == null || !instance.gameObject.activeInHierarchy || instance.HasExited;
            if (!departed) return false;
            if (!coverRequested)
            {
                coverRequested = true;
                // Lunar is fully off screen; the music fades while the menu page covers the wall.
                if (bgmPlayer != null) bgmPlayer.EndIntroMusic();
                if (menuTransition != null) StartCoroutine(menuTransition.Cover("BREAKFAST"));
            }
            return menuTransition == null || menuTransition.IsCovered;
        }

        private void LateUpdate()
        {
            if (selection == null) return;
            if (selection.IsCompleted)
            {
                if (instance != null && instance.gameObject.activeSelf) instance.gameObject.SetActive(false);
                return;
            }
            // After her greeting, and once the launcher's START is pressed (at once without a launcher),
            // she says how to play in the same bubble.
            if (spawned && followUp != null && !followUpStarted && instance != null &&
                instance.HasFinishedSpeaking && selection.HasStartGoAhead)
            {
                followUpStarted = true;
                instance.SayNext(followUp.gameObject, followUp.ShowFollowUp);
            }
            // Lunar walks out and speaks as soon as the intro ends, before any player is on the floor;
            // the number cards wait for her and for the launcher's START (PlayerReadySelection).
            if (spawned || !selection.HasBegun || guidePrefab == null) return;
            spawned = true;
            instance = Instantiate(guidePrefab, transform, false);
            followUp = instance.IntroDialogue != null ? instance.IntroDialogue.GetComponent<GuideFollowUpLine>() : null;
            Rect area = ((RectTransform)transform).rect;
            exitPosition = new Vector2(area.xMax + area.width * .5f, area.yMin);
            Vector2 destination = new Vector2(Mathf.Lerp(area.xMin, area.xMax, standingWidthFraction), area.yMin);
            instance.WalkIn(exitPosition, destination, area.width);
        }

        private void OnDisable()
        {
            if (instance != null) instance.gameObject.SetActive(false);
        }
    }
}
