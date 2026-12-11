using System.Collections;
using Fortal.Arena;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // เล่นเพลง BGM ของเกมเมื่อเริ่ม Play Mode
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public sealed class FoodIsekaiZBgmPlayer : MonoBehaviour
    {
        [Header("BGM")]
        [Tooltip("เพลงที่จะเล่นเมื่อเริ่มเกม")]
        [SerializeField] private AudioClip bgmClip;

        [Tooltip("เริ่มเล่นเพลงอัตโนมัติเมื่อกด Play")]
        [SerializeField] private bool playOnStart = true;
        [SerializeField] private bool waitForStartup;

        [Tooltip("เปิดเพื่อวนเพลงซ้ำ ปิดเพื่อเล่นเพลงครั้งเดียว")]
        [SerializeField] private bool loop = true;

        [SerializeField, Range(0f, 1f)] private float volume = 0.16f;

        [SerializeField] private AudioSource audioSource;

        [Header("Intro Music")]
        // Loops from scene start through the wall intro and Lunar's guide, then fades out once she has left.
        [SerializeField] private AudioClip introClip;
        [SerializeField, Range(0f, 1f)] private float introVolume = 0.18f;
        [SerializeField, Min(0f)] private float introFadeSeconds = 2f;
        // Both the intro music and the game BGM rise in smoothly instead of starting at full volume.
        [SerializeField, Min(0f)] private float musicFadeInSeconds = 2f;
        // The first play skips the soft wind opening and starts where the melody and bass come in.
        // Later loops still pass through the whole clip, whose seamless crossfade leads back to the start.
        [SerializeField, Min(0f)] private float introStartSeconds = 7.21f;

        [Header("Voice Ducking")]
        // Music dips under Lunar's voice lines so speech stays clear: it eases down before she speaks and
        // comes back slowly. GameFlowConfig.json replaces these values.
        [SerializeField, Range(0f, 1f)] private float voiceDuckLevel = 0.7f;
        [SerializeField, Min(0.01f)] private float voiceDuckDownSeconds = 1.2f;
        [SerializeField, Min(0.01f)] private float voiceDuckUpSeconds = 1.5f;
        // The music stays down this long after her last line ends, so lines close together share one
        // dip instead of the music rising and falling between them.
        [SerializeField, Min(0f)] private float voiceDuckHoldSeconds = 2f;
        // While she talks, a low-pass filter on the music moves down to this cutoff in Hz, following
        // the dip, so her voice is not masked by the music's highs. 0 turns the filter off.
        [SerializeField, Min(0f)] private float voiceMusicLowPassHz = 9000f;

        [Header("Scene Transitions")]
        // Music fades down while the menu page covers a scene change and fades back as it lifts.
        [SerializeField, Range(0f, 1f)] private float sceneTransitionLevel = 0.35f;
        [SerializeField, Min(0.01f)] private float sceneTransitionFadeSeconds = 0.5f;

        // The cutoff with no voice playing: above hearing, so the filter changes nothing.
        private const float OpenLowPassHz = 22000f;

        private static int speakingVoices;
        private static bool sceneTransition;
        // The eased voice dip shared with the sound effects, so they lower and return on the same curve.
        private static float sharedDuckDepth;
        private AudioLowPassFilter lowPass;
        private float transitionDip = 1f;
        // How far into the scene-transition dip the music is, from 0 to 1, moving at an even pace.
        private float transitionProgress;
        private float baseVolume;
        private float fade = 1f;
        private float duck = 1f;
        // How far into the voice dip the music is, from 0 (no dip) to 1 (fully down). It moves at an
        // even pace and is eased into the volume, so the dip starts and ends gently.
        private float duckProgress;
        // duckProgress after easing: how deep the volume dip and the low-pass are right now.
        private float duckDepth;
        // The last time any of her lines was audible; the dip holds for a while after it.
        private float lastVoiceAt = float.NegativeInfinity;
        private Coroutine introFade;
        private Coroutine fadeIn;

        // Guide voices call this when a spoken line starts and ends.
        public static void SetVoiceSpeaking(bool speaking)
        {
            speakingVoices = Mathf.Max(0, speakingVoices + (speaking ? 1 : -1));
        }

        // True while any of Lunar's lines is audible, on screen or off, so a new line can wait its turn.
        public static bool IsVoiceSpeaking => speakingVoices > 0;

        // The menu transition calls this when its page starts covering and when it lifts again.
        public static void SetSceneTransition(bool covering) => sceneTransition = covering;

        // From 0 (no voice dip) to 1 (fully down), already eased; sound effects follow it.
        public static float VoiceDuckDepth => sharedDuckDepth;

        private void Awake()
        {
            speakingVoices = 0;
            sceneTransition = false;
            sharedDuckDepth = 0f;
            // StreamingAssets/GameFlowConfig.json sets both music levels for this round.
            var config = FoodIsekaiZ.Configuration.GameFlowConfig.Load();
            volume = Mathf.Clamp01(config.bgmVolume);
            introVolume = Mathf.Clamp01(config.introMusicVolume);
            voiceDuckLevel = Mathf.Clamp01(config.voiceDuckLevel);
            voiceDuckDownSeconds = Mathf.Max(0.01f, config.voiceDuckDownSeconds);
            voiceDuckUpSeconds = Mathf.Max(0.01f, config.voiceDuckUpSeconds);
            voiceMusicLowPassHz = Mathf.Max(0f, config.voiceMusicLowPassHz);
            voiceDuckHoldSeconds = Mathf.Max(0f, config.voiceDuckHoldSeconds);
            ResolveAudioSource();
            if (audioSource == null)
            {
                Debug.LogError("Assign the dedicated BGM AudioSource; effect voices must remain independent.", this);
                return;
            }

            ConfigureAudioSource();
            ConfigureLowPass();

            if (playOnStart && !waitForStartup && bgmClip != null)
            {
                PlayWithFadeIn();
            }
            else if (waitForStartup && introClip != null)
            {
                audioSource.clip = introClip;
                audioSource.loop = true;
                baseVolume = Mathf.Clamp01(introVolume);
                audioSource.time = Mathf.Min(introStartSeconds, Mathf.Max(0f, introClip.length - 0.1f));
                PlayWithFadeIn();
            }
        }

        private void PlayWithFadeIn()
        {
            fade = musicFadeInSeconds > 0f ? 0f : 1f;
            ApplyVolume();
            audioSource.Play();
            if (fadeIn != null) StopCoroutine(fadeIn);
            fadeIn = musicFadeInSeconds > 0f ? StartCoroutine(FadeIn()) : null;
        }

        private IEnumerator FadeIn()
        {
            float elapsed = 0f;
            while (elapsed < musicFadeInSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                fade = Mathf.SmoothStep(0f, 1f, elapsed / musicFadeInSeconds);
                yield return null;
            }
            fade = 1f;
            fadeIn = null;
        }

        private void Update()
        {
            if (audioSource == null) return;
            if (speakingVoices > 0) lastVoiceAt = Time.unscaledTime;
            bool speaking = Time.unscaledTime - lastVoiceAt < voiceDuckHoldSeconds;
            float seconds = speaking ? voiceDuckDownSeconds : voiceDuckUpSeconds;
            duckProgress = Mathf.MoveTowards(duckProgress, speaking ? 1f : 0f, Time.unscaledDeltaTime / seconds);
            // Both directions use the same S-curve, so the dip eases in as gently as it eases out.
            duckDepth = Mathf.SmoothStep(0f, 1f, duckProgress);
            sharedDuckDepth = duckDepth;
            // The dip moves evenly in decibels, the way loudness is heard, so no part of it sounds like a drop.
            float duckDb = Mathf.Lerp(0f, 20f * Mathf.Log10(Mathf.Max(0.001f, voiceDuckLevel)), duckDepth);
            duck = Mathf.Pow(10f, duckDb / 20f);
            transitionProgress = Mathf.MoveTowards(transitionProgress, sceneTransition ? 1f : 0f,
                Time.unscaledDeltaTime / sceneTransitionFadeSeconds);
            transitionDip = Mathf.Lerp(1f, sceneTransitionLevel, Mathf.SmoothStep(0f, 1f, transitionProgress));
            ApplyVolume();
            ApplyLowPass();
        }

        // The filter sits on the music's own GameObject; with the cutoff set to 0 there is none.
        private void ConfigureLowPass()
        {
            if (voiceMusicLowPassHz <= 0f) return;
            GameObject musicObject = audioSource.gameObject;
            lowPass = musicObject.GetComponent<AudioLowPassFilter>();
            if (lowPass == null) lowPass = musicObject.AddComponent<AudioLowPassFilter>();
            // Always on, open above hearing when she is silent: switching the filter on and off clicks.
            lowPass.cutoffFrequency = OpenLowPassHz;
            lowPass.enabled = true;
        }

        // Follows the voice dip: open with no voice, at the configured cutoff at the full dip. The
        // cutoff moves on a log scale so the change sounds even all the way down.
        private void ApplyLowPass()
        {
            if (lowPass == null) return;
            float logCutoff = Mathf.Lerp(Mathf.Log(OpenLowPassHz), Mathf.Log(voiceMusicLowPassHz), duckDepth);
            lowPass.cutoffFrequency = Mathf.Exp(logCutoff);
        }

        // The launcher's music level (Fortal Arena settings) scales the authored mix; it is read every
        // frame, so a change from the launcher reaches the music without listening for it.
        private void ApplyVolume() =>
            audioSource.volume = baseVolume * fade * duck * transitionDip * FortalArenaSettings.Music;

        // Fades the intro music out; the game BGM still waits for ReleaseStartup.
        public void EndIntroMusic()
        {
            if (!IsPlayingIntro || introFade != null) return;
            introFade = StartCoroutine(FadeOutIntro());
        }

        private bool IsPlayingIntro => audioSource != null && introClip != null &&
            audioSource.clip == introClip && audioSource.isPlaying;

        private IEnumerator FadeOutIntro()
        {
            // Continue from the current level so a fade-out that interrupts the fade-in never jumps.
            if (fadeIn != null) StopCoroutine(fadeIn);
            fadeIn = null;
            float start = fade;
            float elapsed = 0f;
            while (elapsed < introFadeSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                fade = start * (1f - Mathf.SmoothStep(0f, 1f, elapsed / Mathf.Max(0.01f, introFadeSeconds)));
                yield return null;
            }
            fade = 0f;
            audioSource.Stop();
            introFade = null;
        }

        // Connected to the scene intro completion event; the game BGM starts once the intro music has faded.
        public void ReleaseStartup()
        {
            if (audioSource == null || !isActiveAndEnabled) return;
            StartCoroutine(StartGameMusic());
        }

        private IEnumerator StartGameMusic()
        {
            if (IsPlayingIntro && introFade == null) EndIntroMusic();
            while (introFade != null) yield return null;
            if (introClip != null && audioSource.clip == introClip)
            {
                audioSource.Stop();
                ConfigureAudioSource();
            }
            if (playOnStart && bgmClip != null && !audioSource.isPlaying)
            {
                PlayWithFadeIn();
            }
        }

        private void OnDestroy() => sharedDuckDepth = 0f;

        private void OnValidate()
        {
            // Inspector edits during play must not swap the intro music for the game BGM.
            if (Application.isPlaying) return;
            ResolveAudioSource();

            ConfigureAudioSource();
        }

        private void ResolveAudioSource()
        {
            if (audioSource != null) return;
            AudioSource[] candidates = GetComponents<AudioSource>();
            if (candidates.Length == 1) audioSource = candidates[0];
        }

        private void ConfigureAudioSource()
        {
            if (audioSource == null)
            {
                return;
            }

            audioSource.clip = bgmClip;
            audioSource.playOnAwake = false;
            audioSource.loop = loop;
            baseVolume = Mathf.Clamp01(volume);
            ApplyVolume();
            audioSource.spatialBlend = 0f;
        }
    }
}
