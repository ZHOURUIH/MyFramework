Shader "FastGUI/SDF"
{
	Properties
	{
		_MainTex("Font Atlas", 2D) = "white" {}
		[HDR]_FaceColor("Face Color", Color) = (1,1,1,1)
		_FaceDilate("Face Dilate", Range(-1,1)) = 0
		_WeightNormal("Weight Normal", Float) = 0
		_WeightBold("Weight Bold", Float) = 0.75
		[HDR]_OutlineColor("Outline Color", Color) = (0,0,0,1)
		_OutlineWidth("Outline Width", Range(0,1)) = 0
		_OutlineSoftness("Outline Softness", Range(0,1)) = 0
		_ScaleRatioA("Scale Ratio A", Float) = 1
		_GradientScale("Gradient Scale", Float) = 5
		[HDR]_UnderlayColor("Shadow Color", Color) = (0,0,0,0.5)
		_UnderlayOffsetX("Shadow Offset X", Range(-1,1)) = 0
		_UnderlayOffsetY("Shadow Offset Y", Range(-1,1)) = 0
		_UnderlayDilate("Shadow Dilate", Range(-1,1)) = 0
		_UnderlaySoftness("Shadow Softness", Range(0,1)) = 0
		_ScaleRatioC("Shadow Scale Ratio", Float) = 1

		_StencilComp("Stencil Comparison", Float) = 8
		_Stencil("Stencil ID", Float) = 0
		_StencilOp("Stencil Operation", Float) = 0
		_StencilWriteMask("Stencil Write Mask", Float) = 255
		_StencilReadMask("Stencil Read Mask", Float) = 255
		_ColorMask("Color Mask", Float) = 15
		_UseUIAlphaClip("Use Alpha Clip", Float) = 0
	}
	SubShader
	{
		Tags
		{
			"Queue"="Transparent"
			"IgnoreProjector"="True"
			"RenderType"="Transparent"
		}
		Stencil
		{
			Ref [_Stencil]
			Comp [_StencilComp]
			Pass [_StencilOp]
			ReadMask [_StencilReadMask]
			WriteMask [_StencilWriteMask]
		}
		Cull Off
		Lighting Off
		ZWrite Off
		ZTest Always
		Blend One OneMinusSrcAlpha
		ColorMask [_ColorMask]

		Pass
		{
			CGPROGRAM
			#pragma target 3.0
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_local _ OUTLINE_ON
			#pragma multi_compile_local _ UNDERLAY_ON
			#include "UnityCG.cginc"

			struct appdata
			{
				float4 vertex : POSITION;
				fixed4 color : COLOR;
				float4 uv : TEXCOORD0;
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				fixed4 vertexColor : COLOR;
				float2 uv : TEXCOORD0;
				float sdfScale : TEXCOORD1;
				#if defined(UNDERLAY_ON)
				float2 shadowUV : TEXCOORD2;
				#endif
			};

			sampler2D _MainTex;
			fixed4 _FaceColor;
			float _FaceDilate;
			float _WeightNormal;
			float _WeightBold;
			fixed4 _OutlineColor;
			float _OutlineWidth;
			float _OutlineSoftness;
			float _ScaleRatioA;
			float _GradientScale;
			float _UseUIAlphaClip;
			#if defined(UNDERLAY_ON)
			float4 _MainTex_TexelSize;
			fixed4 _UnderlayColor;
			float _UnderlayOffsetX;
			float _UnderlayOffsetY;
			float _UnderlayDilate;
			float _UnderlaySoftness;
			float _ScaleRatioC;
			#endif

			v2f vert(appdata input)
			{
				v2f output;
				output.vertex = UnityObjectToClipPos(input.vertex);
				output.vertexColor = input.color;
				output.uv = input.uv.xy;
				float2 pixelSize = output.vertex.w / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
				float worldScale = length(unity_ObjectToWorld._m01_m11_m21);
				output.sdfScale = rsqrt(dot(pixelSize, pixelSize)) * input.uv.w * worldScale * _GradientScale;
				#if defined(UNDERLAY_ON)
				output.shadowUV = output.uv - float2(_UnderlayOffsetX, _UnderlayOffsetY) * _ScaleRatioC * _GradientScale * _MainTex_TexelSize.xy;
				#endif
				return output;
			}

			fixed4 frag(v2f input) : SV_Target
			{
				float sdfScale = max(abs(input.sdfScale), 0.000001);
				float scale = sdfScale / (1 + _OutlineSoftness * _ScaleRatioA * sdfScale);
				float weight = input.sdfScale < 0 ? _WeightBold : _WeightNormal;
				float threshold = 0.5 - (weight * 0.25 + _FaceDilate) * _ScaleRatioA * 0.5;
				float distance = (tex2D(_MainTex, input.uv).a - threshold) * scale + 0.5;
				fixed4 face = fixed4(input.vertexColor.rgb, 1) * _FaceColor;
				face.rgb *= face.a;
				#if defined(OUTLINE_ON)
				float outline = _OutlineWidth * _ScaleRatioA * 0.5 * scale;
				fixed4 edge = _OutlineColor;
				edge.rgb *= edge.a;
				edge = lerp(face, edge, sqrt(saturate(2 * outline)));
				fixed4 result = lerp(edge, face, saturate(distance - outline)) * saturate(distance + outline);
				#else
				fixed4 result = face * saturate(distance);
				#endif
				#if defined(UNDERLAY_ON)
				float shadowScale = sdfScale / (1 + _UnderlaySoftness * _ScaleRatioC * sdfScale);
				float shadowThreshold = threshold - _UnderlayDilate * _ScaleRatioC * 0.5;
				float shadow = saturate((tex2D(_MainTex, input.shadowUV).a - shadowThreshold) * shadowScale + 0.5);
				float shadowAlpha = _UnderlayColor.a * shadow * (1 - result.a);
				result += fixed4(_UnderlayColor.rgb * shadowAlpha, shadowAlpha);
				#endif
				result *= input.vertexColor.a;

				if (_UseUIAlphaClip > 0.5)
				{
					clip(result.a - 0.001);
				}
				return result;
			}
			ENDCG
		}
	}
}
