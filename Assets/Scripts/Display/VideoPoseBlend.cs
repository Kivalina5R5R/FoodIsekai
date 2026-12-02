using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Mixes two playing video pictures into one texture, moving gradually from the first to the second.
    // Both clips keep moving during the mix, unlike VideoFrameCrossfade, which fades a frozen picture.
    public sealed class VideoPoseBlend : System.IDisposable
    {
        private static readonly int NextTextureId = Shader.PropertyToID("_NextTex");
        private static readonly int BlendId = Shader.PropertyToID("_Blend");

        private readonly Material material;
        private RenderTexture output;
        private Texture outgoing;
        private Texture incoming;
        private float duration;
        private float elapsed;

        public VideoPoseBlend(Shader shader)
        {
            if (shader != null)
            {
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
        }

        // The mixed picture. It keeps its last look after the mix ends or is stopped.
        public Texture Output => output;

        public bool IsBlending { get; private set; }

        // Starts mixing from one picture to the other over the given seconds.
        // Returns false when mixing is unavailable, so the caller can change pictures another way.
        public bool Begin(RenderTexture from, RenderTexture to, float seconds)
        {
            if (material == null || seconds <= 0f)
            {
                return false;
            }

            EnsureOutput(from);
            outgoing = from;
            incoming = to;
            duration = seconds;
            elapsed = 0f;
            IsBlending = true;
            Draw();
            return true;
        }

        // Advances the mix; call once per frame. Returns true on the frame the mix finishes.
        public bool Tick(float deltaTime)
        {
            if (!IsBlending)
            {
                return false;
            }

            elapsed += deltaTime;
            Draw();
            if (elapsed < duration)
            {
                return false;
            }
            IsBlending = false;
            return true;
        }

        // Ends the mix early, leaving the output on its current look.
        public void Stop()
        {
            IsBlending = false;
        }

        public void Dispose()
        {
            IsBlending = false;
            if (material != null)
            {
                Object.Destroy(material);
            }
            if (output != null)
            {
                output.Release();
                Object.Destroy(output);
            }
        }

        private void EnsureOutput(RenderTexture source)
        {
            if (output != null)
            {
                return;
            }
            output = new RenderTexture(source.descriptor) { filterMode = source.filterMode };
            output.Create();
        }

        private void Draw()
        {
            material.SetTexture(NextTextureId, incoming);
            material.SetFloat(BlendId, Mathf.SmoothStep(0f, 1f, elapsed / duration));
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(outgoing, output, material);
            RenderTexture.active = previous;
        }
    }
}
