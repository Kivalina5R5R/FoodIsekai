// Mixes two transparent video pictures into one. Colours are weighted by their opacity, so the
// clear area around one pose never darkens the edge of the other.
Shader "Hidden/FoodIsekaiZ/NpcPoseBlend"
{
    Properties
    {
        _MainTex ("Outgoing Picture", 2D) = "black" {}
        _NextTex ("Incoming Picture", 2D) = "black" {}
        _Blend ("Incoming Share", Range(0, 1)) = 0
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _NextTex;
            float _Blend;

            float4 frag(v2f_img input) : SV_Target
            {
                float4 outgoing = tex2D(_MainTex, input.uv);
                float4 incoming = tex2D(_NextTex, input.uv);
                float alpha = lerp(outgoing.a, incoming.a, _Blend);
                float3 color = lerp(outgoing.rgb * outgoing.a, incoming.rgb * incoming.a, _Blend);
                return float4(color / max(alpha, 0.0001), alpha);
            }
            ENDCG
        }
    }
}
