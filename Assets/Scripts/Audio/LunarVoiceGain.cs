using UnityEngine;

namespace FoodIsekaiZ.Audio
{
    // Makes one of Lunar's voice sources louder than an AudioSource volume of 1 allows. It sits on the
    // same GameObject as the source and raises the samples by a fixed number of dB. Peaks that would go
    // past full scale are bent smoothly under it instead of clipping, so a strong boost stays clean.
    [DisallowMultipleComponent]
    public sealed class LunarVoiceGain : MonoBehaviour
    {
        // Samples below this level pass straight through; louder ones are rounded off toward 1.
        private const float LimiterKnee = 0.8f;

        private float linearGain = 1f;

        // Adds the boost to the source's GameObject, or updates the one already there. A boost of 0 dB
        // or less leaves the voice untouched.
        public static void Apply(AudioSource source, float boostDb)
        {
            if (source == null) return;
            LunarVoiceGain gain = source.GetComponent<LunarVoiceGain>();
            if (boostDb <= 0f)
            {
                if (gain != null) gain.linearGain = 1f;
                return;
            }
            if (gain == null) gain = source.gameObject.AddComponent<LunarVoiceGain>();
            gain.linearGain = Mathf.Pow(10f, boostDb / 20f);
        }

        // Runs on the audio thread, after the source has mixed its clip and volume.
        private void OnAudioFilterRead(float[] data, int channels)
        {
            float gain = linearGain;
            if (gain <= 1f) return;
            for (int i = 0; i < data.Length; i++)
                data[i] = SoftLimit(data[i] * gain);
        }

        private static float SoftLimit(float sample)
        {
            float level = Mathf.Abs(sample);
            if (level <= LimiterKnee) return sample;
            float headroom = 1f - LimiterKnee;
            float limited = LimiterKnee + headroom * Tanh((level - LimiterKnee) / headroom);
            return sample < 0f ? -limited : limited;
        }

        // Mathf has no tanh, and System.Math works in doubles.
        private static float Tanh(float x) => (float)System.Math.Tanh(x);
    }
}
