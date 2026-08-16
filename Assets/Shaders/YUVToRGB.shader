// Trimmed copy of the SDK sample's "Unlit/YUVTransRGB" (fog support removed,
// renamed to avoid a shader-name collision with the imported sample).
//
// XREAL quirks preserved intentionally — do not "fix" in isolation:
//  - Output is fixed4(b, g, r, 1): the R/B swap compensates for the native
//    plane order (plane 1 = V, plane 2 = U) upstream in XREALRGBCameraTexture.
//  - GammaToLinearSpace: the YUV->RGB constants produce a gamma-space color;
//    project color space is Linear, so convert. Keep project on Linear.
Shader "XrealApp/YUVToRGB"
{
    Properties
    {
        _MainTex("Y (luma)", 2D) = "black" {}
        _UTex("U", 2D) = "black" {}
        _VTex("V", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            sampler2D _MainTex;
            sampler2D _UTex;
            sampler2D _VTex;
            float4 _MainTex_ST;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed y = tex2D(_MainTex, i.uv).a;
                fixed u = tex2D(_UTex, i.uv).a;
                fixed v = tex2D(_VTex, i.uv).a;

                float r = y + 1.4022 * v - 0.7011;
                float g = y - 0.3456 * u - 0.7145 * v + 0.53005;
                float b = y + 1.771 * u - 0.8855;

                fixed4 col = fixed4(b, g, r, 1); // deliberate swap, see header
                col.rgb = GammaToLinearSpace(col.rgb);
                return col;
            }
            ENDCG
        }
    }
}
