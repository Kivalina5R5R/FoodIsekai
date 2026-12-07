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
        private NpcGuidePresentation instance;
        // Her lines after the greeting, in one bubble: the number cards (I-02) follows on by itself;
        // how to play (I-03) and "All set" (I-04) wait until every player is on a card, then play in order.
        private const int FollowUpsBeforeEveryoneReady = 1;
        private GuideFollowUpLine followUp;
        private int nextFollowUp;
        private bool closingLineStarted;
        private bool spawned;
        private bool exitRequested;
        private bool coverRequested;
        private Vector2 exitPosition;

        // True from her first line after everyone is ready (or her exit when she has none): the roster is complete.
        public bool HasStartedClosing => closingLineStarted || exitRequested;

        // The floor number cards appear as she opens her first follow-up, which names them; without
        // follow-ups, once she has finished speaking.
        public bool IsReadyForSelection => guidePrefab == null ||
            (instance != null && (FollowUpCount == 0
                ? instance.HasFinishedSpeaking
                : nextFollowUp > 0 && instance.HasOpenedDialogue));

        private int FollowUpCount => followUp != null ? followUp.Count : 0;

        // The follow-ups said in a row after the greeting, before the players are ready.
        private int SequenceEnd => Mathf.Min(FollowUpsBeforeEveryoneReady, FollowUpCount);

        private bool IsSpeakingOnScreen => instance != null && instance.gameObject.activeInHierarchy &&
            !instance.HasFinishedSpeaking;

        private void SayFollowUp(int index)
        {
            instance.SayNext(followUp.gameObject, () => followUp.ShowFollowUp(index));
        }

        // Ready selection waits for this departure before releasing gameplay.
        public bool TryFinish()
        {
            if (!exitRequested)
            {
                // Let Lunar finish her voiced intro; walking out would cut the line off.
                if (IsSpeakingOnScreen) return false;
                // Once every player is ready she says her remaining lines one after another,
                // after the lines before it.
                if (nextFollowUp < FollowUpCount && instance != null && instance.gameObject.activeInHierarchy)
                {
                    if (nextFollowUp < SequenceEnd) return false;
                    closingLineStarted = true;
                    SayFollowUp(nextFollowUp);
                    nextFollowUp++;
                    return false;
                }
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
            // she names the number cards in the same bubble; TryFinish says the rest once everyone is ready.
            if (spawned && instance != null && nextFollowUp < SequenceEnd && !closingLineStarted &&
                instance.HasFinishedSpeaking && selection.HasStartGoAhead)
            {
                SayFollowUp(nextFollowUp);
                nextFollowUp++;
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
