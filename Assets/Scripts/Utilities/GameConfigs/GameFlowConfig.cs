using System.IO;
using UnityEngine;

namespace FoodIsekaiZ.Configuration
{
    // Round timing, sound levels and the language key that operators can change without rebuilding,
    // read from StreamingAssets/GameFlowConfig.json. A missing or broken file falls back to the defaults below,
    // and a field left out of the file keeps its default.
    [System.Serializable]
    public sealed class GameFlowConfig
    {
        public const string FileName = "GameFlowConfig.json";

        // One sound effect's level in decibels, named exactly like a GameSoundCue (for example "MoneyCollected").
        // 0 is the clip's own level, negative is quieter and positive is louder.
        [System.Serializable]
        public sealed class SoundGain
        {
            public string sound;
            public float gainDb;
        }

        // 0 keeps the result screen open; 1 allows automatic restart after resultRestartSeconds.
        [SerializeField] private int resultRestartEnabled = 1;
        public bool IsResultRestartEnabled => resultRestartEnabled == 1;

        // Seconds the result screen stays up before the game restarts for the next group.
        // Zero or a negative value turns the automatic restart off.
        public float resultRestartSeconds = 25f;

        // Keyboard key that switches between English and Thai, named like the Input System Key enum
        // ("T", "L", "F1", "Digit1" and so on).
        public string languageToggleKey = "T";

        // Music levels from 0 to 1. The game BGM plays during service; the intro music plays from
        // the start of the scene until Lunar has finished the introduction.
        public float bgmVolume = 0.45f;
        public float introMusicVolume = 0.4f;

        // Music under Lunar's voice: the level it dips to (0 to 1), how fast it dips and comes back,
        // how long it dips before her line starts so the first word is clear, and the low-pass cutoff
        // in Hz that takes the music's highs away while she talks (0 turns the filter off).
        public float voiceDuckLevel = 0.4f;
        public float voiceDuckDownSeconds = 1.2f;
        public float voiceDuckUpSeconds = 1.5f;
        // How long the music stays down after her last line, so close lines share one dip.
        public float voiceDuckHoldSeconds = 2f;
        public float voicePreDuckSeconds = 0.6f;
        public float voiceMusicLowPassHz = 5000f;
        // While Lunar talks, sound effects ease down by this many dB on the music's dip curve and ease
        // back after it (0 leaves them as they are).
        public float voiceSfxDuckDb = -6f;

        // Lunar's hints during the meals (H-01 to H-07). hintGapSeconds is the quiet time after one hint
        // ends before any other may start; hintWaitSeconds is how long a hint that comes while she is
        // talking may wait for her. Each repeatable hint has its own wait before it can play again
        // (Cooldown, in seconds) and, where set, a most-per-round count (Max; 0 means no limit).
        public float hintGapSeconds = 8f;
        public float hintWaitSeconds = 3f;
        public float hintGrabFoodCooldown = 40f;
        public int hintGrabFoodMax = 3;
        public float hintWrongDishCooldown = 15f;
        public float hintCustomerLeftCooldown = 20f;
        public float hintManyOrdersCooldown = 25f;
        public float hintMoneyPilingCooldown = 40f;
        public int hintMoneyPilingMax = 3;

        // Multipliers from 0 to 1 applied on top of the scene's own levels:
        // every gameplay sound effect, and Lunar's spoken lines.
        public float soundEffectsVolume = 1f;
        public float lunarVoiceVolume = 1f;
        // Extra loudness for every Lunar line in dB, past what a volume of 1 can give. Loud peaks are
        // rounded off rather than clipped. 0 turns the boost off.
        public float lunarVoiceBoostDb = 8f;

        // Level from 0 to 1 of Lunar's footsteps at her standing spot; steps further away stay
        // proportionally quieter, as set on the guide.
        public float lunarFootstepVolume = 0.3f;

        // Per-effect levels that replace the scene's values for the listed sounds only.
        public SoundGain[] soundEffectGainsDb = new SoundGain[0];

        // Reads the file each time so an edit on the installation PC applies from the next round.
        public static GameFlowConfig Load()
        {
            string path = Path.Combine(Application.streamingAssetsPath, FileName);
            try
            {
                if (File.Exists(path))
                {
                    GameFlowConfig config = JsonUtility.FromJson<GameFlowConfig>(File.ReadAllText(path));
                    if (config != null) return config;
                }
                Debug.LogWarning($"[GameFlowConfig] {path} not found; using default values.");
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning($"[GameFlowConfig] Could not read {path}; using default values. {exception.Message}");
            }
            return new GameFlowConfig();
        }
    }
}
