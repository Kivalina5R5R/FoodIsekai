using System;
using System.Collections.Generic;
using FoodIsekaiZ.Configuration;
using FoodIsekaiZ.Localization;
using Fortal.Arena;
using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Speaks Lunar's lines that have no speech bubble of their own: meal calls, hints, shop reactions
    // and the results. One line at a time, in the current game language, and the music dips while she
    // talks. Lines never talk over each other or over her on-screen bubbles:
    //   Say waits its turn in a queue, for lines that must be heard;
    //   TrySayNow speaks only when nobody is talking and reports whether it did, for hints that can
    //   wait for the next time the same thing happens.
    public sealed class LunarVoice : MonoBehaviour
    {
        [Serializable]
        private sealed class LineClips
        {
            [SerializeField] private LunarVoiceLine line;
            [SerializeField] private AudioClip english;
            [SerializeField] private AudioClip thai;

            public LunarVoiceLine Line => line;

            public AudioClip Pick() => GameLanguage.IsThai && thai != null ? thai : english;
        }

        private readonly struct Request
        {
            public Request(LunarVoiceLine line, Action finished)
            {
                Line = line;
                Finished = finished;
            }

            public LunarVoiceLine Line { get; }
            public Action Finished { get; }
        }

        // A 2D source of its own, so her lines never share a voice with the sound effects.
        [SerializeField] private AudioSource source;
        [SerializeField] private LineClips[] lines = new LineClips[0];

        private readonly Queue<Request> waiting = new Queue<Request>();
        private readonly HashSet<LunarVoiceLine> reportedMissing = new HashSet<LunarVoiceLine>();
        private Action currentFinished;
        private bool speaking;
        private float authoredVolume = 1f;
        // The music starts dipping this long before each line, so her first word is not masked.
        private float preDuckSeconds;
        // When the current line's audio actually starts, after the pre-dip.
        private float lineStartsAt;

        // True while she speaks here, has lines waiting, or talks in a speech bubble.
        public bool IsBusy => speaking || waiting.Count > 0 || FoodIsekaiZBgmPlayer.IsVoiceSpeaking;

        // Seconds until she has finished her current line and every queued one: 0 when she is free
        // now, -1 when only an on-screen bubble is talking, whose end this voice cannot know.
        public float SecondsUntilFree
        {
            get
            {
                if (!speaking && waiting.Count == 0) return FoodIsekaiZBgmPlayer.IsVoiceSpeaking ? -1f : 0f;
                if (!speaking && FoodIsekaiZBgmPlayer.IsVoiceSpeaking) return -1f;
                float seconds = 0f;
                if (speaking && source.clip != null)
                    seconds = Mathf.Max(0f, lineStartsAt + source.clip.length - Time.unscaledTime);
                foreach (Request request in waiting)
                {
                    AudioClip clip = FindClip(request.Line);
                    if (clip != null) seconds += preDuckSeconds + clip.length;
                }
                return seconds;
            }
        }

        private void Awake()
        {
            if (source == null) source = GetComponent<AudioSource>();
            if (source == null)
            {
                Debug.LogError("[LunarVoice] Assign an AudioSource for Lunar's lines.", this);
                enabled = false;
                return;
            }
            source.playOnAwake = false;
            source.loop = false;
            // StreamingAssets/GameFlowConfig.json scales every Lunar line, like her bubble lines.
            GameFlowConfig config = GameFlowConfig.Load();
            authoredVolume = source.volume * Mathf.Clamp01(config.lunarVoiceVolume);
            preDuckSeconds = Mathf.Max(0f, config.voicePreDuckSeconds);
            // Volume stops at 1, so the extra loudness comes from a gain on the source itself.
            LunarVoiceGain.Apply(source, config.lunarVoiceBoostDb);
        }

        // Queues the line; it plays once nothing else of hers is audible. Finished runs when it ends
        // (at once when the line has no clip). A line already waiting without a callback is not
        // queued twice.
        public void Say(LunarVoiceLine line, Action finished = null)
        {
            // Switched off, she stays silent and nothing waits on her.
            if (!isActiveAndEnabled)
            {
                finished?.Invoke();
                return;
            }
            if (finished == null && IsWaiting(line)) return;
            waiting.Enqueue(new Request(line, finished));
            TryStartNext();
        }

        // Speaks the line right away only when she is silent and nothing is queued. Finished runs when
        // the line ends, only if it was started.
        public bool TrySayNow(LunarVoiceLine line, Action finished = null)
        {
            if (!isActiveAndEnabled || IsBusy) return false;
            Play(new Request(line, finished));
            return true;
        }

        private bool IsWaiting(LunarVoiceLine line)
        {
            foreach (Request request in waiting)
                if (request.Line == line && request.Finished == null) return true;
            return false;
        }

        private void Update()
        {
            // A line still in its pre-dip has not started playing, so it is not over yet.
            if (speaking && Time.unscaledTime > lineStartsAt + 0.1f && !source.isPlaying) EndLine();
            TryStartNext();
        }

        private void TryStartNext()
        {
            if (!isActiveAndEnabled || speaking || waiting.Count == 0 || FoodIsekaiZBgmPlayer.IsVoiceSpeaking) return;
            Play(waiting.Dequeue());
        }

        private void Play(Request request)
        {
            AudioClip clip = FindClip(request.Line);
            if (clip == null)
            {
                if (reportedMissing.Add(request.Line))
                    Debug.LogWarning($"[LunarVoice] No clip for {request.Line}; it is skipped.", this);
                request.Finished?.Invoke();
                return;
            }

            currentFinished = request.Finished;
            speaking = true;
            // The music starts dipping now; her line follows once it is down.
            FoodIsekaiZBgmPlayer.SetVoiceSpeaking(true);
            source.clip = clip;
            // Turning down only the launcher's effects level must not make her too quiet to hear.
            source.volume = authoredVolume * Mathf.Max(FortalArenaSettings.Sfx, FortalArenaSettings.Music);
            source.PlayDelayed(preDuckSeconds);
            lineStartsAt = Time.unscaledTime + preDuckSeconds;
            // Also reaches Player.log at the venue, to check which lines were heard.
            Debug.Log($"[LunarVoice] {request.Line} ({clip.name})", this);
        }

        private AudioClip FindClip(LunarVoiceLine line)
        {
            foreach (LineClips clips in lines)
                if (clips != null && clips.Line == line) return clips.Pick();
            return null;
        }

        private void EndLine()
        {
            speaking = false;
            FoodIsekaiZBgmPlayer.SetVoiceSpeaking(false);
            Action finished = currentFinished;
            currentFinished = null;
            finished?.Invoke();
        }

        private void OnDisable()
        {
            if (!speaking) return;
            source.Stop();
            EndLine();
        }
    }
}
