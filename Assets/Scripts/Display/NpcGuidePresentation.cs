using System.Collections;
using FoodIsekaiZ.Audio;
using Fortal.Arena;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Moves the guide while preserving the prefab's authored body and dialogue styling.
    public sealed class NpcGuidePresentation : MonoBehaviour
    {
        [SerializeField] private GameObject dialogue;
        [SerializeField] private GameObject perkDialogue;
        [SerializeField] private RectTransform visualBody;
        [SerializeField] private NpcIdleBreathing breathing;
        [SerializeField] private NpcGuidePoseBlend poseBlend;
        [SerializeField, Min(0.01f)] private float walkingSpeedCanvasMultiplier = 0.264f;
        [SerializeField, Min(0.05f)] private float arrivalStoppingSeconds = 0.28f;
        // How long the walk takes to blend into the standing pose on arrival.
        [SerializeField, Min(0.01f)] private float arrivalBlendSeconds = 0.6f;
        // How long before she stops that blend begins. Keep it shorter than the blend, so she never
        // slides in her standing pose. Zero waits until she has stopped.
        [SerializeField, Min(0f)] private float arrivalBlendLeadSeconds = 0.4f;
        [SerializeField, Min(0f)] private float walkingBobHeight = 12f;
        [SerializeField, Min(0.1f)] private float walkingBobFrequency = 2.2f;
        // Footsteps play each time the walking bob lands; the clips alternate between feet.
        // The same source also plays the pop when the speech bubble opens.
        [SerializeField] private AudioSource footstepSource;
        [SerializeField] private AudioClip[] footstepClips;
        [SerializeField, Range(0f, 1f)] private float footstepVolume = 0.6f;
        // Steps far from her standing spot (off screen) play at this fraction of the full volume,
        // so walking in grows louder and walking out fades away.
        [SerializeField, Range(0f, 1f)] private float farFootstepVolume = 0.15f;
        [SerializeField] private AudioClip bubbleClip;
        [SerializeField, Range(0f, 1f)] private float bubbleVolume = 0.6f;
        // A breath between one line closing and the next one starting, so lines said one after
        // another do not run into each other.
        [SerializeField, Min(0f)] private float pauseBetweenLinesSeconds = 0.7f;
        // From GameFlowConfig.json: how long the music dips before a bubble's line starts.
        private float preDuckSeconds;
        private float voiceStartsAt = float.NegativeInfinity;
        private int footstepIndex;
        private Coroutine entrance;
        private Vector2 groundedPosition;
        private float speed;
        private float arrivalBlendElapsed;
        private RectTransform dialogueRect;
        private Vector3 dialogueScale;
        private GameObject introDialogue;
        private Vector3 entranceScale;
        private Quaternion entranceRotation;
        private AudioSource dialogueVoice;
        private bool duckingMusic;
        private Coroutine voiceFade;
        private RectTransform visibleCanvas;
        private readonly Vector3[] bodyCorners = new Vector3[4];
        // Each voice line keeps its own authored level, so a fade always returns to that level rather than to full volume.
        private readonly System.Collections.Generic.Dictionary<AudioSource, float> voiceVolumes =
            new System.Collections.Generic.Dictionary<AudioSource, float>();
        // A voice line that is cut short fades out over this time; it finishes before the bubble closes.
        private const float VoiceFadeSeconds = 0.3f;
        // The speech bubble closes with a small swell, then shrinks away.
        public const float DialogueSwellSeconds = 0.12f;
        public const float DialogueShrinkSeconds = 0.2f;

        public bool HasExited { get; private set; }
        public bool HasOpenedDialogue { get; private set; }
        public bool HasFinishedSpeaking => HasOpenedDialogue && !IsVoiceAudible;
        // True while the bubble's line plays, or waits out its pre-dip before playing.
        private bool IsVoiceAudible => dialogueVoice != null &&
            (dialogueVoice.isPlaying || Time.unscaledTime < voiceStartsAt + 0.1f);
        // Playback position of the current voice line, or -1 while no line is playing.
        public float VoiceSeconds => dialogueVoice != null && dialogueVoice.isPlaying ? dialogueVoice.time : -1f;

        private void Awake()
        {
            entranceScale = transform.localScale;
            entranceRotation = transform.localRotation;
            // Resolve renamed children in prefab instances that still carry older scene references.
            Transform intro = transform.Find("TextIntro");
            if (intro != null) dialogue = intro.gameObject;
            if (perkDialogue == null) perkDialogue = transform.Find("TextPerk")?.gameObject;
            introDialogue = dialogue;
            // StreamingAssets/GameFlowConfig.json sets the footstep level and scales both spoken lines;
            // fades keep using the scaled level.
            var config = FoodIsekaiZ.Configuration.GameFlowConfig.Load();
            footstepVolume = Mathf.Clamp01(config.lunarFootstepVolume);
            float voiceVolume = Mathf.Clamp01(config.lunarVoiceVolume);
            preDuckSeconds = Mathf.Max(0f, config.voicePreDuckSeconds);
            foreach (GameObject line in new[] { introDialogue, perkDialogue })
            {
                AudioSource voice = line != null ? line.GetComponent<AudioSource>() : null;
                if (voice == null) continue;
                voice.volume *= voiceVolume;
                // Volume stops at 1, so the extra loudness comes from a gain on the source itself.
                FoodIsekaiZ.Audio.LunarVoiceGain.Apply(voice, config.lunarVoiceBoostDb);
            }
            dialogueRect = dialogue != null ? dialogue.transform as RectTransform : null;
            if (dialogueRect != null) dialogueScale = dialogueRect.localScale;
            if (dialogue != null) dialogue.SetActive(false);
            if (breathing != null) breathing.Initialize(visualBody, 3.6f, 0.008f, 0.0025f, 0.45f, 0f, dialogueRect);
            if (poseBlend != null) poseBlend.ShowWalking();
        }

        // Dips the music while this guide's voice line is audible.
        private void Update()
        {
            bool speaking = IsVoiceAudible;
            if (speaking == duckingMusic) return;
            duckingMusic = speaking;
            FoodIsekaiZBgmPlayer.SetVoiceSpeaking(speaking);
        }

        private void OnDisable()
        {
            // Disabling stops the fade coroutine, so put the voice back at its authored level.
            if (voiceFade != null && dialogueVoice != null) dialogueVoice.volume = AuthoredVolume(dialogueVoice);
            voiceFade = null;
            if (!duckingMusic) return;
            duckingMusic = false;
            FoodIsekaiZBgmPlayer.SetVoiceSpeaking(false);
        }

        private void OnEnable()
        {
            // The selected dialogue opens only after the guide reaches her standing position.
            if (dialogue != null) dialogue.SetActive(false);
            if (perkDialogue != null) perkDialogue.SetActive(false);
            if (introDialogue != null) introDialogue.SetActive(false);
        }

        // The authored intro bubble, so a follow-up line can be made from it.
        public GameObject IntroDialogue => introDialogue;

        // Once she is standing, closes the open bubble and opens the given line in its place with its
        // voice. HasOpenedDialogue and HasFinishedSpeaking then follow the new line. The optional
        // beforeOpen runs while the bubble is closed, so the same bubble can be rewritten in place.
        public void SayNext(GameObject line, System.Action beforeOpen = null)
        {
            if (entrance != null) StopCoroutine(entrance);
            entrance = StartCoroutine(SwapDialogue(line, beforeOpen));
        }

        private IEnumerator SwapDialogue(GameObject line, System.Action beforeOpen)
        {
            HasOpenedDialogue = false;
            yield return AnimateDialogue(false);
            if (pauseBetweenLinesSeconds > 0f) yield return new WaitForSecondsRealtime(pauseBetweenLinesSeconds);
            beforeOpen?.Invoke();
            UseDialogue(line);
            yield return AnimateDialogue(true);
            HasOpenedDialogue = true;
            entrance = null;
        }

        // Select authored dialogue before starting the matching guide entrance.
        public void UsePerkDialogue(bool usePerk)
        {
            UseDialogue(usePerk ? perkDialogue : introDialogue);
        }

        // Select any speech bubble made like the authored ones (a runtime copy, for example) before the
        // entrance; its AudioSource, if it has a clip, is the voice line.
        public void UseDialogue(GameObject line)
        {
            if (dialogue != null)
            {
                dialogue.SetActive(false);
                if (dialogueRect != null) dialogueRect.localScale = dialogueScale;
            }
            if (introDialogue != null) introDialogue.SetActive(false);
            if (perkDialogue != null) perkDialogue.SetActive(false);
            dialogue = line;
            dialogueRect = dialogue != null ? dialogue.transform as RectTransform : null;
            if (dialogueRect != null) dialogueScale = dialogueRect.localScale;
            if (breathing != null) breathing.SetVerticalFollower(dialogueRect);
        }

        public void WalkIn(Vector2 start, Vector2 destination, float canvasWidth)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            visibleCanvas = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
            if (entrance != null) StopCoroutine(entrance);
            // A reused shop guide must undo the previous exit turn before walking in again.
            transform.localScale = entranceScale;
            transform.localRotation = entranceRotation;
            if (perkDialogue != null) perkDialogue.SetActive(false);
            if (dialogue != null) dialogue.SetActive(false);
            speed = Mathf.Max(1f, canvasWidth * walkingSpeedCanvasMultiplier);
            HasExited = false;
            HasOpenedDialogue = false;
            groundedPosition = start;
            if (breathing != null) breathing.EndIdle();
            if (poseBlend != null)
            {
                poseBlend.ShowWalking();
                // Prepare the hidden standing clip during the walk so it is ready on arrival.
                poseBlend.WarmStandingVideo();
            }
            entrance = StartCoroutine(Walk(start, destination, false));
        }

        public void WalkOut(Vector2 destination)
        {
            FadeOutVoice();
            if (entrance != null) StopCoroutine(entrance);
            entrance = StartCoroutine(TurnAndExit(destination));
        }

        private IEnumerator TurnAndExit(Vector2 destination)
        {
            yield return AnimateDialogue(false);
            if (breathing != null) breathing.EndIdle();
            var rect = (RectTransform)transform;
            Vector3 startScale = rect.localScale;
            Vector3 exitScale = new Vector3(-startScale.x, startScale.y, startScale.z);
            Quaternion startRotation = rect.localRotation;
            float direction = Mathf.Sign(destination.x - groundedPosition.x);
            float startWeight = poseBlend != null ? poseBlend.WalkingWeight : 1f;
            float elapsed = 0f;
            float turnSeconds = Mathf.Max(0.3f, poseBlend != null ? poseBlend.FadeSeconds + 0.15f : 0.3f);
            // Cross-dissolve from the inward standing pose to a walking pose that already faces the exit,
            // with a light squash and lean, so no frame shows a hard mirror flip.
            if (poseBlend != null)
            {
                poseBlend.MirrorWalkingImage(true);
                // Fade in the frame the exit walk starts on, so the first step does not jump to another pose.
                poseBlend.SetWalkSteps(-Vector2.Distance(groundedPosition, destination) / Mathf.Max(1f, speed) * walkingBobFrequency);
            }
            else rect.localScale = exitScale;
            while (elapsed < turnSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / turnSeconds);
                float collapse = Mathf.Sin(t * Mathf.PI);
                float easedCollapse = Mathf.SmoothStep(0f, 1f, collapse);
                Vector3 scale = poseBlend != null ? startScale : exitScale;
                scale.x *= Mathf.Lerp(1f, 0.92f, easedCollapse);
                scale.y *= 1f + 0.01f * easedCollapse;
                rect.localScale = scale;
                rect.localRotation = startRotation * Quaternion.Euler(0f, 0f, collapse * 2f * direction);
                rect.anchoredPosition = groundedPosition + Vector2.up * (collapse * 2f);
                if (poseBlend != null)
                    poseBlend.SetWalkingWeight(Mathf.Lerp(startWeight, 1f, Mathf.SmoothStep(0f, 1f, t)));
                yield return null;
            }
            // The standing pose is now invisible, so flipping the root while un-mirroring the walking image
            // leaves the frame unchanged.
            if (poseBlend != null)
            {
                poseBlend.SetWalkingWeight(1f);
                poseBlend.MirrorWalkingImage(false);
            }
            rect.localScale = exitScale;
            rect.localRotation = startRotation;
            rect.localRotation = startRotation;
            rect.anchoredPosition = groundedPosition;
            yield return Walk(groundedPosition, destination, true);
        }

        private IEnumerator Walk(Vector2 start, Vector2 destination, bool exiting)
        {
            var rect = (RectTransform)transform;
            float distance = Vector2.Distance(start, destination);
            float arrivalSeconds = Mathf.Max(0.05f, arrivalStoppingSeconds);
            float stopDistance = exiting ? 0f : Mathf.Min(distance, .5f * speed * arrivalSeconds);
            float cruiseSeconds = (distance - stopDistance) / speed;
            float stopSeconds = stopDistance * 2f / speed;
            float duration = cruiseSeconds + stopSeconds;
            float elapsed = 0f;
            arrivalBlendElapsed = 0f;
            rect.anchoredPosition = start;
            // The entrance comes to rest on the walk frame closest to the standing pose, so the fade
            // into the standing pose does not start from a wide stride. Bob, frames and footsteps all
            // share this phase, so each foot still lands with its footstep.
            float arrivalSteps = !exiting && poseBlend != null ? poseBlend.ArrivalSteps : 0f;
            int stride = Mathf.FloorToInt(arrivalSteps - distance / speed * walkingBobFrequency);
            // The standing spot is where she is closest; the off-screen end of the walk is farthest.
            Vector2 standingSpot = exiting ? start : destination;
            while (elapsed < duration)
            {
                elapsed = Mathf.Min(duration, elapsed + Time.unscaledDeltaTime);
                float travelled;
                if (elapsed <= cruiseSeconds || stopSeconds <= 0f)
                    travelled = Mathf.Min(distance, speed * elapsed);
                else
                {
                    float remaining = 1f - Mathf.Clamp01((elapsed - cruiseSeconds) / stopSeconds);
                    travelled = distance - stopDistance * remaining * remaining;
                }
                groundedPosition = Vector2.Lerp(start, destination, distance > 0f ? travelled / distance : 1f);
                // Match customer stride: remaining distance grounds the final step at the destination.
                float phase = (arrivalSteps - (distance - travelled) / speed * walkingBobFrequency) * Mathf.PI * 2f;
                float bob = (.5f - .5f * Mathf.Cos(phase)) * walkingBobHeight;
                // Ease into the first stride instead of jumping up immediately after the turn.
                bob *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / 0.2f));
                if (!exiting && elapsed >= cruiseSeconds)
                {
                    float settle = Mathf.SmoothStep(0f, 1f,
                        stopSeconds > 0f ? (elapsed - cruiseSeconds) / stopSeconds : 1f);
                    bob *= 1f - settle;
                }
                rect.anchoredPosition = groundedPosition + Vector2.up * bob;
                // The walk frames follow the same steps as the bob, so each foot lands with its footstep.
                if (poseBlend != null) poseBlend.SetWalkSteps(phase / (Mathf.PI * 2f));
                // Nearly there: blend into the standing pose while the last steps still play. If the
                // standing clip is not ready yet, the blend waits for it, after the stop if need be.
                if (!exiting && poseBlend != null && duration - elapsed < arrivalBlendLeadSeconds &&
                    (arrivalBlendElapsed > 0f || poseBlend.IsStandingVideoReady))
                {
                    AdvanceArrivalBlend();
                }
                if (exiting && HasClearedCanvas())
                {
                    FinishExit();
                    yield break;
                }
                // Each completed bob cycle is a foot touching the ground, including the final arrival step.
                int landedStride = Mathf.FloorToInt(phase / (Mathf.PI * 2f));
                if (landedStride > stride)
                {
                    stride = landedStride;
                    float away = distance > 0f ? Vector2.Distance(groundedPosition, standingSpot) / distance : 0f;
                    PlayFootstep(Mathf.Lerp(1f, farFootstepVolume, Mathf.SmoothStep(0f, 1f, away)));
                }
                yield return null;
            }
            rect.anchoredPosition = destination;
            groundedPosition = destination;
            if (exiting)
            {
                FinishExit();
                yield break;
            }
            yield return WaitForStandingVideo();
            // Finish changing pose at the grounded position before starting the next action.
            while (poseBlend != null && poseBlend.WalkingWeight > 0f)
            {
                AdvanceArrivalBlend();
                yield return null;
            }
            if (breathing != null) breathing.BeginIdle();
            // Let the standing video play at least one visible frame before the dialogue opens.
            yield return null;
            yield return AnimateDialogue(true);
            HasOpenedDialogue = true;
            entrance = null;
        }

        // Both intro and perk transitions use HasExited as soon as the entire walking body clears the canvas.
        private bool HasClearedCanvas()
        {
            RectTransform body = poseBlend != null && poseBlend.WalkingRect != null
                ? poseBlend.WalkingRect : visualBody;
            if (visibleCanvas == null || body == null) return false;
            body.GetWorldCorners(bodyCorners);
            Vector2 minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (Vector3 corner in bodyCorners)
            {
                Vector2 point = visibleCanvas.InverseTransformPoint(corner);
                minimum = Vector2.Min(minimum, point);
                maximum = Vector2.Max(maximum, point);
            }
            Rect area = visibleCanvas.rect;
            return maximum.x <= area.xMin || minimum.x >= area.xMax ||
                maximum.y <= area.yMin || minimum.y >= area.yMax;
        }

        private void FinishExit()
        {
            HasExited = true;
            entrance = null;
            gameObject.SetActive(false);
        }

        // Distance scales the authored footstep volume for this step.
        private void PlayFootstep(float distanceVolume)
        {
            if (footstepSource == null || footstepClips == null || footstepClips.Length == 0) return;
            AudioClip clip = footstepClips[footstepIndex % footstepClips.Length];
            footstepIndex++;
            if (clip != null) footstepSource.PlayOneShot(clip, footstepVolume * distanceVolume * FortalArenaSettings.Sfx);
        }

        private void FadeOutVoice()
        {
            if (dialogueVoice == null || voiceFade != null) return;
            // A line cut off during its pre-dip has not started; cancel it so it never starts late.
            if (Time.unscaledTime < voiceStartsAt)
            {
                StopVoiceNow();
                return;
            }
            if (!dialogueVoice.isPlaying) return;
            AuthoredVolume(dialogueVoice);
            voiceFade = StartCoroutine(FadeVoice(dialogueVoice));
        }

        private IEnumerator FadeVoice(AudioSource voice)
        {
            float start = voice.volume;
            float elapsed = 0f;
            while (elapsed < VoiceFadeSeconds && voice != null && voice.isPlaying)
            {
                elapsed += Time.unscaledDeltaTime;
                voice.volume = start * (1f - Mathf.SmoothStep(0f, 1f, elapsed / VoiceFadeSeconds));
                yield return null;
            }
            if (voice != null)
            {
                voice.Stop();
                voice.volume = AuthoredVolume(voice);
            }
            voiceStartsAt = float.NegativeInfinity;
            voiceFade = null;
        }

        private float AuthoredVolume(AudioSource voice)
        {
            if (!voiceVolumes.TryGetValue(voice, out float volume))
            {
                volume = voice.volume;
                voiceVolumes[voice] = volume;
            }
            return volume;
        }

        private void StopVoiceNow()
        {
            if (voiceFade != null)
            {
                StopCoroutine(voiceFade);
                voiceFade = null;
                if (dialogueVoice != null) dialogueVoice.volume = AuthoredVolume(dialogueVoice);
            }
            if (dialogueVoice != null) dialogueVoice.Stop();
            voiceStartsAt = float.NegativeInfinity;
        }

        // Waits briefly for the standing clip's first frame so the arrival fades straight into video.
        private IEnumerator WaitForStandingVideo()
        {
            if (poseBlend == null) yield break;
            poseBlend.WarmStandingVideo();
            float waited = 0f;
            while (!poseBlend.IsStandingVideoReady && waited < 3f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        // Moves the arrival blend on by one frame, from the walk to the standing pose.
        private void AdvanceArrivalBlend()
        {
            arrivalBlendElapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(arrivalBlendElapsed / Mathf.Max(0.01f, arrivalBlendSeconds));
            poseBlend.SetWalkingWeight(1f - Mathf.SmoothStep(0f, 1f, progress));
        }

        private IEnumerator AnimateDialogue(bool show)
        {
            if (dialogueRect == null) yield break;
            if (!show && !dialogue.activeSelf) yield break;
            if (!show) FadeOutVoice();
            if (show)
            {
                StopVoiceNow();
                dialogueRect.localScale = dialogueScale * 0.05f;
                dialogue.SetActive(true);
                // A voice-only line hides the bubble's background, so it opens without the pop.
                UnityEngine.UI.Graphic bubbleBackground = dialogue.GetComponent<UnityEngine.UI.Graphic>();
                bool bubbleShown = bubbleBackground == null || bubbleBackground.enabled;
                if (bubbleShown && footstepSource != null && bubbleClip != null)
                    footstepSource.PlayOneShot(bubbleClip, bubbleVolume * FortalArenaSettings.Sfx);
                // Play the bubble's authored voice exactly when its reveal begins, at its authored level
                // scaled by the launcher's effects level (fades and stops restore the authored level).
                dialogueVoice = dialogue.GetComponent<AudioSource>();
                if (dialogueVoice != null && dialogueVoice.clip != null)
                {
                    // The music starts dipping now and her line follows once it is down, so the first
                    // word is not masked. Turning down only the launcher's effects level must not make
                    // her too quiet to hear.
                    if (!duckingMusic)
                    {
                        duckingMusic = true;
                        FoodIsekaiZBgmPlayer.SetVoiceSpeaking(true);
                    }
                    float level = Mathf.Max(FortalArenaSettings.Sfx, FortalArenaSettings.Music);
                    dialogueVoice.volume = AuthoredVolume(dialogueVoice) * level;
                    dialogueVoice.PlayDelayed(preDuckSeconds);
                    voiceStartsAt = Time.unscaledTime + preDuckSeconds;
                    Debug.Log($"[LunarVoice] Bubble ({dialogueVoice.clip.name})", this);
                }
            }
            Vector3 from = dialogueRect.localScale;
            Vector3 peak = dialogueScale * 1.12f;
            yield return ScaleDialogue(from, peak, show ? 0.22f : DialogueSwellSeconds);
            yield return ScaleDialogue(peak, show ? dialogueScale : Vector3.zero, show ? 0.16f : DialogueShrinkSeconds);
            if (!show)
            {
                dialogue.SetActive(false);
                dialogueRect.localScale = dialogueScale;
            }
        }

        // Only scale is animated here; NpcIdleBreathing owns the dialogue's vertical following.
        private IEnumerator ScaleDialogue(Vector3 from, Vector3 to, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
                dialogueRect.localScale = Vector3.LerpUnclamped(from, to, t);
                yield return null;
            }
            dialogueRect.localScale = to;
        }
    }
}
