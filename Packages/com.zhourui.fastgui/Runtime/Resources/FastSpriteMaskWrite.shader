Shader "Hidden/FastGUI/FastSpriteMaskWrite"
{
    Properties
    {
        _MainTex ("Mask", 2D) = "white" {}
        _AlphaTex ("External Alpha", 2D) = "white" {}
        _EnableExternalAlpha ("Use External Alpha", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.2
        _FastSpriteMaskBit ("Stencil Bit", Float) = 128
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        ColorMask 0
        Stencil { Ref [_FastSpriteMaskBit] WriteMask [_FastSpriteMaskBit] Comp Always Pass Replace }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex, _AlphaTex;
            fixed _EnableExternalAlpha;
            UNITY_INSTANCING_BUFFER_START(MaskProps)
                UNITY_DEFINE_INSTANCED_PROP(float, _Cutoff)
            UNITY_INSTANCING_BUFFER_END(MaskProps)
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            v2f vert(appdata_base input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                v2f o;
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.pos = UnityObjectToClipPos(input.vertex);
                o.uv = input.texcoord.xy;
                return o;
            }
            fixed4 frag(v2f input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                fixed alpha = tex2D(_MainTex, input.uv).a;
                if (_EnableExternalAlpha > 0.5) { alpha = tex2D(_AlphaTex, input.uv).r; }
                clip(alpha - (fixed)UNITY_ACCESS_INSTANCED_PROP(MaskProps, _Cutoff));
                return 0;
            }
            ENDCG
        }
    }
}
