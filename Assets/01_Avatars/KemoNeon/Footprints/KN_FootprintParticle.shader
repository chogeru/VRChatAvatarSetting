// Neon footprint particles: texture x vertex colour x _Intensity (HDR, so worlds with bloom make it glow).
// Blend One OneMinusSrcAlpha = premultiplied: the texture alpha covers the floor, colour beyond the alpha adds light.
// With _Additive the alpha is ignored (pure light). Bright parts saturate towards white ("hot" neon core).
Shader "KemoNeon/FootprintParticle"
{
    Properties
    {
        _MainTex ("Texture (premultiplied)", 2D) = "white" {}
        _Intensity ("Intensity", Range(0, 8)) = 2
        _HotCore ("White core", Range(0, 1)) = 0.5
        [Toggle] _Additive ("Additive", Float) = 0
        [HideInInspector] _DstBlend ("", Float) = 10
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One [_DstBlend]
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex; float4 _MainTex_ST;
            half _Intensity, _HotCore, _Additive;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; UNITY_FOG_COORDS(1) UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half4 t = tex2D(_MainTex, i.uv);
                half3 c = i.color.rgb * t.rgb * _Intensity;
                // the brightest texels (the tube core) blend towards white, like a real neon tube
                c = lerp(c, max(c, (half3)(t.r * _Intensity * 0.6)), _HotCore * saturate(t.r * 2 - 1));
                c *= i.color.a;                                   // fade (premultiplied)
                half a = _Additive > 0.5 ? 0 : t.a * i.color.a;
                UNITY_APPLY_FOG_COLOR(i.fogCoord, c, half4(0, 0, 0, 0));
                return half4(c, a);
            }
            ENDCG
        }
    }
}
