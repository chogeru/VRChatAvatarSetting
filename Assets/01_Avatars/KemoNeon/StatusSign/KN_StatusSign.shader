// Status sign above the head: a dark plate with a neon frame, a status label and the elapsed time (H:MM:SS).
// The quad turns around Y towards the viewer (both eyes use their midpoint, so the text does not shear in VR)
// and reads correctly in VRChat mirrors. Text atlas: R = crisp text, G = blurred glow; rows 0..14 labels, row 15 digits
// (built by Editor/Tools~/make_sign_atlas.py).
Shader "KemoNeon/StatusSign"
{
    Properties
    {
        _MainTex ("Atlas (R text, G glow)", 2D) = "black" {}
        _NeonColor ("Neon Color", Color) = (0.3, 1, 0.3, 1)
        _Status ("Status (1..15)", Float) = 1
        _Minutes ("Elapsed minutes", Float) = 0
        _ShowTime ("Show elapsed time", Float) = 1
        _Size ("Plate size (m)", Vector) = (0.46, 0.2, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _NeonColor;
            float _Status, _Minutes, _ShowTime;
            float4 _Size;
            float _VRChatMirrorMode;   // VRChat global: 0 normal, 1 VR mirror, 2 desktop mirror

            static const float Rows = 16.0;
            static const float DigitRow = 15.0;
            static const float Cells = 11.0;
            static const float CellW = 93.0 / 1024.0;     // digit cell width in atlas u
            static const float RowAspect = 4.0;           // label row: 1024 x 256
            static const float DigitAspect = 93.0 / 256.0;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 center = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float scale = length(float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21));
                #if defined(USING_STEREO_MATRICES)
                float3 cam = (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                float3 cam = _WorldSpaceCameraPos;
                #endif
                float3 toCam = cam - center; toCam.y = 0;
                toCam = normalize(toCam + float3(0, 0, 1e-5));
                float3 right = normalize(cross(float3(0, 1, 0), -toCam));
                float2 q = v.uv - 0.5;
                float3 wp = center + (right * q.x * _Size.x + float3(0, 1, 0) * q.y * _Size.y) * scale;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.uv = v.uv;
                if (_VRChatMirrorMode > 0.5) o.uv.x = 1 - o.uv.x;
                return o;
            }

            float2 Glyph(float2 uvInRow, float row)
            {
                return float2(uvInRow.x, 1 - (row + 1 - uvInRow.y) / Rows);
            }

            // samples text inside a region (r = xmin, ymin, xmax, ymax in plate metres); returns (text, glow)
            float2 Label(float2 p, float4 r, float row)
            {
                float2 s = (p - r.xy) / (r.zw - r.xy);
                float A = (r.z - r.x) / (r.w - r.y);
                float2 a = A >= RowAspect ? float2(0.5 + (s.x - 0.5) * A / RowAspect, s.y) : float2(s.x, 0.5 + (s.y - 0.5) * RowAspect / A);
                float2 g = Glyph(a, row);
                float2 gx = ddx(g), gy = ddy(g);      // before the early-out: derivatives need every pixel of the quad
                if (any(a < 0) || any(a > 1)) return 0;
                return tex2Dgrad(_MainTex, g, gx, gy).rg;
            }

            // gradients come from the continuous plate position: the cell index jumps between digits and would pick a blurry mip there
            float2 Digit(float2 a, float k, float2 dx, float2 dy)
            {
                if (any(a < 0) || any(a > 1)) return 0;
                return tex2Dgrad(_MainTex, float2((k + a.x) * CellW, 1 - (DigitRow + 1 - a.y) / Rows), dx, dy).rg;
            }

            float Seg(float2 p, float2 a, float2 b, float w)
            {
                float2 pa = p - a, ba = b - a;
                float h = saturate(dot(pa, ba) / dot(ba, ba));
                return smoothstep(w, w * 0.4, length(pa - ba * h));
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 hs = _Size.xy * 0.5;
                float2 p = (i.uv - 0.5) * _Size.xy;               // plate metres, origin at centre
                float3 neon = _NeonColor.rgb;

                // plate: rounded box with a neon frame and a soft outer glow
                float rad = 0.03;
                float2 b = hs - 0.012;
                float d = length(max(abs(p) - b + rad, 0)) - rad;
                float4 col = float4(0, 0, 0, 0);
                if (d < 0) col = float4(0.015, 0.015, 0.03, 0.8);
                float frame = smoothstep(0.0032, 0.0014, abs(d + 0.006));
                float halo = exp(-max(d, 0) * 90) * step(0, d) * 0.45;
                col.rgb = lerp(col.rgb, neon, frame);
                col.a = max(col.a, frame);
                col.rgb += neon * halo * (1 - col.a);
                col.a = max(col.a, halo);

                // label
                bool showTime = _ShowTime > 0.5;
                float4 labelRect = showTime ? float4(-hs.x + 0.03, -0.012, hs.x - 0.03, hs.y - 0.016) : float4(-hs.x + 0.03, -hs.y + 0.03, hs.x - 0.03, hs.y - 0.03);
                float row = clamp(round(_Status) - 1, 0, DigitRow - 1);
                float2 t = Label(p, labelRect, row);

                // elapsed time "H:MM:SS" with a small clock icon (seconds, so it visibly runs from the start)
                if (showTime)
                {
                    float total = floor(max(_Minutes, 0) * 60 + 0.001);   // seconds
                    float hh = min(floor(total / 3600), 99);
                    float m = floor(fmod(total, 3600) / 60);
                    float sec = fmod(total, 60);
                    float n = hh >= 10 ? 8 : 7;
                    float ch = 0.058;                            // digit height (m)
                    float cw = ch * DigitAspect;
                    float cy = -hs.y + 0.024 + ch * 0.5;
                    float iconW = ch * 0.95;
                    float x0 = -(n * cw + iconW) * 0.5 + iconW;
                    float2 a = float2((p.x - x0) / cw, (p.y - (cy - ch * 0.5)) / ch);
                    float idx = floor(a.x);
                    float2 local = float2(a.x - idx, a.y);
                    float j = idx - (n - 7);                     // 0 = hour units ... 6 = second units; -1 = hour tens
                    float k = -1;
                    if (idx >= 0 && idx < n)
                    {
                        if (j == -1) k = floor(hh / 10);
                        else if (j == 0) k = fmod(hh, 10);
                        else if (j == 1 || j == 4) k = 10;
                        else if (j == 2) k = floor(m / 10);
                        else if (j == 3) k = fmod(m, 10);
                        else if (j == 5) k = floor(sec / 10);
                        else if (j == 6) k = fmod(sec, 10);
                    }
                    float2 scl = float2(CellW / cw, 1 / (Rows * ch));
                    if (k >= 0) t = max(t, Digit(local, k, ddx(p) * scl, ddy(p) * scl) * 0.95);
                    // clock icon
                    float2 c = float2(x0 - iconW * 0.55, cy);
                    float R = ch * 0.34;
                    float ring = smoothstep(0.0034, 0.0015, abs(length(p - c) - R));
                    float hands = max(Seg(p, c, c + float2(0, R * 0.75), 0.0028), Seg(p, c, c + float2(R * 0.55, 0), 0.0028));
                    float icon = max(ring, hands);
                    t.x = max(t.x, icon);
                    t.y = max(t.y, icon * 0.8);
                }

                float3 core = lerp(neon, float3(1, 1, 1), 0.55);
                col.rgb = lerp(col.rgb, neon, saturate(t.y * 0.85) * (1 - t.x));
                col.rgb = lerp(col.rgb, core, t.x);
                col.a = max(col.a, saturate(max(t.x, t.y * 0.85)));
                return col;
            }
            ENDCG
        }
    }
}
