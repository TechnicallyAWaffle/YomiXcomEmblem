// A unit rushing on a Transcended Move (CombatVfx.Transcend): the picture behind a round, camera-facing quad, bulged like
// through a fisheye lens. It reads the camera's opaque texture (the URP asset's Opaque Texture), so models and terrain
// bend; markers and effects, drawn after it, don't. Nothing moves at its rim, so it has no visible edge.
Shader "Apotheom/RealityLens"
{
    Properties
    {
        _Strength ("How far the middle bulges", Range(0,1)) = 0.35
        _Split ("Colour split", Range(0,0.05)) = 0.008
        _Tint ("Tint (alpha: how much, around the rim)", Color) = (0.85,0.6,1,0.12)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-60" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "Lens"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Strength;
                half _Split;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 screen : TEXCOORD1; float4 centre : TEXCOORD2; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.screen = ComputeScreenPos(o.positionCS);
                o.centre = ComputeScreenPos(TransformObjectToHClip(float3(0, 0, 0)));
                o.uv = v.uv;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                float2 at = i.uv * 2 - 1;
                float r = length(at);
                clip(1 - r);
                float2 here = i.screen.xy / i.screen.w, middle = i.centre.xy / i.centre.w;
                float bend = 1 - r * r;
                bend *= bend;                                         // all of it in the middle, none at the rim
                float2 off = (here - middle) * (-_Strength * bend);   // read nearer the middle: it looks larger
                float2 split = at * (_Split * bend);
                half3 c;
                c.r = SampleSceneColor(here + off + split).r;
                c.g = SampleSceneColor(here + off).g;
                c.b = SampleSceneColor(here + off - split).b;
                half ring = smoothstep(0.45, 0.85, r) * (1 - smoothstep(0.85, 1.0, r));
                c = lerp(c, _Tint.rgb, _Tint.a * ring);
                return half4(c, 1 - smoothstep(0.8, 1.0, r));
            }
            ENDHLSL
        }
    }
}
