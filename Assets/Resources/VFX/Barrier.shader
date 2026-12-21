// Barriers of hard, see-through facets (CombatVfx.Guard): a Block's shield and a Transcended Block's prism.
//   Vertex colour rgb: the corner of its triangle (one of the three each), so the facets' edges glow.
//   Vertex colour a:   a number of the triangle's own, so each breaks away differently (_Shatter).
Shader "Apotheom/Barrier"
{
    Properties
    {
        _Color ("Colour (alpha: how solid)", Color) = (0.55,0.85,1,0.2)
        _Edge ("Edge brightness", Range(0,3)) = 0.35
        _EdgeWidth ("Edge width", Range(0.2,4)) = 1.2
        _Shatter ("Broken apart (metres)", Float) = 0
        _Flash ("Struck (0..1)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+40" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "Barrier"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Shatter;
                half _Edge, _EdgeWidth, _Flash;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; half4 color : COLOR; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 p = v.positionOS.xyz + v.normalOS * (_Shatter * (0.35 + v.color.a));
                p.y += _Shatter * (v.color.a - 0.6);
                float3 posWS = TransformObjectToWorld(p);
                o.positionCS = TransformWorldToHClip(posWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(posWS);
                o.color = v.color;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                half3 corner = i.color.rgb;
                half3 width = max(fwidth(corner) * _EdgeWidth, 1e-4);
                half3 near = smoothstep(half3(0, 0, 0), width, corner);
                half edge = 1 - min(near.x, min(near.y, near.z));
                half facing = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                half rim = pow(saturate(1 - facing), 2);
                half facet = 0.7 + 0.6 * i.color.a;      // each a little lighter or darker than the next
                half3 c = _Color.rgb * (facet + edge * _Edge) + rim * 0.25 + _Flash * 0.6;
                half a = _Color.a * (0.6 + rim * 1.6 + _Flash * 1.5) + edge * _Color.a * 2.2;
                return half4(c, saturate(a));
            }
            ENDHLSL
        }
    }
}
