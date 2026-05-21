// Simple URP-compatible point-cloud shader that reads a StructuredBuffer<_Points>
// and renders each entry as a point sprite. Matches the GalaxyPoint layout in C#.

Shader "Galaxy/PointCloudUnlit"
{
Properties
{
_PointSize ("Point Size Multiplier", Float) = 10.0 // global point size scale
_UseTempColor ("Use Temperature Color", Float) = 0.0
_TempLogMin ("Temp Log Min", Float) = 0.0
_TempLogMax ("Temp Log Max", Float) = 1.0
_HasTempData ("Has Temp Data", Float) = 0.0
_TempColorLow ("Temp Color Low", Color) = (0.0, 0.0, 0.4, 1.0)
_TempColorMid ("Temp Color Mid", Color) = (0.1, 0.3, 1.0, 1.0)
_TempColorHigh ("Temp Color High", Color) = (1.0, 0.0, 0.0, 1.0)
_UseAgeColor ("Use Star Age Color", Float) = 0.0
_UseMetalColor ("Use Star Metal Color", Float) = 0.0
_UseMetalOxColor ("Use Star Metal Ox Color", Float) = 0.0
_UseDMAgeColor ("Use DM Age Color", Float) = 0.0
_AgeLogMin ("Age Log Min", Float) = 0.0
_AgeLogMax ("Age Log Max", Float) = 1.0
_HasAgeData ("Has Age Data", Float) = 0.0
_AgeColorLow ("Age Color Low", Color) = (1.0, 1.0, 1.0, 1.0)
_AgeColorHigh ("Age Color High", Color) = (1.0, 1.0, 0.0, 1.0)
_DMAgeColorLow ("DM Age Color Low (Grey)", Color) = (0.2, 0.2, 0.2, 1.0) // TODO make these more interesting maybe grene to red to see better
_DMAgeColorHigh ("DM Age Color High (White)", Color) = (1.0, 1.0, 1.0, 1.0)
_MetalLogMin ("Metal Log Min", Float) = 0.0
_MetalLogMax ("Metal Log Max", Float) = 1.0
_HasMetalData ("Has Metal Data", Float) = 0.0
_MetalColorLow ("Metal Color Low", Color) = (0.0, 0.0, 0.4, 1.0)
_MetalColorMid ("Metal Color Mid", Color) = (0.3, 0.7, 1.0, 1.0)
_MetalColorHigh ("Metal Color High", Color) = (1.0, 0.0, 0.0, 1.0)
_MetalOxLogMin ("Metal Ox Log Min", Float) = 0.0
_MetalOxLogMax ("Metal Ox Log Max", Float) = 1.0
_HasMetalOxData ("Has Metal Ox Data", Float) = 0.0
_MetalOxColorLow ("Metal Ox Color Low", Color) = (1.0, 0.95, 0.6, 1.0)
_MetalOxColorHigh ("Metal Ox Color High", Color) = (1.0, 0.5, 0.0, 1.0)
}
SubShader
{
    Tags { "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            Cull Off // no polygon faces to cull anyway
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            // URP core includes (matrix helpers, etc.)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // Must match C# GalaxyPoint layout:
            // float3 position; float4 color; float size; float4 pad;
            struct GalaxyPoint
            {
                float3 position;
                float4 color;
                float  size;
                float4 pad;
            };

            // Structured buffer filled from C# via SetBuffer("_Points", buffer)
            StructuredBuffer<GalaxyPoint> _Points;
            float _PointSize;
            float _UseTempColor;
            float _TempLogMin;
            float _TempLogMax;
            float _HasTempData;
            float4 _TempColorLow;
            float4 _TempColorMid;
            float4 _TempColorHigh;
            float _UseAgeColor;
            float _UseMetalColor;
            float _UseMetalOxColor;
            float _UseDMAgeColor;
            float _AgeLogMin;
            float _AgeLogMax;
            float _HasAgeData;
            float4 _AgeColorLow;
            float4 _AgeColorHigh;
            float4 _DMAgeColorLow;
            float4 _DMAgeColorHigh;
            float _MetalLogMin;
            float _MetalLogMax;
            float _HasMetalData;
            float4 _MetalColorLow;
            float4 _MetalColorMid;
            float4 _MetalColorHigh;
            float _MetalOxLogMin;
            float _MetalOxLogMax;
            float _HasMetalOxData;
            float4 _MetalOxColorLow;
            float4 _MetalOxColorHigh;

            float NormalizeLogScalar(float value, float hasData, float logMin, float logMax)
            {
                if (hasData < 0.5 || value <= 0.0)
                    return 0.0;

                float denom = max(logMax - logMin, 1e-6);
                return saturate((log10(max(value, 1e-6)) - logMin) / denom);
            }

            struct Attributes
            {
                uint vertexID : SV_VertexID; // index into _Points
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float4 color       : COLOR0;
                float  pointSize   : PSIZE;   // size in pixels
            };

            Varyings vert(Attributes v)
            {
                Varyings o;

                GalaxyPoint p = _Points[v.vertexID];

                // Positions are in world space; transform to clip space
                float3 worldPos = p.position;
                float4 clipPos  = TransformWorldToHClip(worldPos);
                o.positionHCS   = clipPos;

                // Color and alpha from data (alpha clamped to sane range)
                float temp = max(p.pad.y, 0.0);
                float tempDenom = max(_TempLogMax - _TempLogMin, 1e-6);
                float tempT = saturate((log10(max(temp, 1e-6)) - _TempLogMin) / tempDenom);
                float3 tempRgb = (tempT < 0.5)
                    ? lerp(_TempColorLow.rgb, _TempColorMid.rgb, tempT / 0.5)
                    : lerp(_TempColorMid.rgb, _TempColorHigh.rgb, (tempT - 0.5) / 0.5);
                float age = NormalizeLogScalar(p.pad.y, _HasAgeData, _AgeLogMin, _AgeLogMax);
                float metal = NormalizeLogScalar(p.pad.z, _HasMetalData, _MetalLogMin, _MetalLogMax);
                float metalOx = NormalizeLogScalar(p.pad.w, _HasMetalOxData, _MetalOxLogMin, _MetalOxLogMax);

                float3 ageRgb = lerp(_AgeColorLow.rgb, _AgeColorHigh.rgb, age);
                float3 dmAgeRgb = lerp(_DMAgeColorLow.rgb, _DMAgeColorHigh.rgb, age);
                float3 metalRgb = (metal < 0.5)
                    ? lerp(_MetalColorLow.rgb, _MetalColorMid.rgb, metal / 0.5)
                    : lerp(_MetalColorMid.rgb, _MetalColorHigh.rgb, (metal - 0.5) / 0.5);
                float3 metalOxRgb = lerp(_MetalOxColorLow.rgb, _MetalOxColorHigh.rgb, metalOx);

                float3 colorRgb = p.color.rgb;
                colorRgb = lerp(colorRgb, tempRgb, _UseTempColor * _HasTempData);
                colorRgb = lerp(colorRgb, dmAgeRgb, _UseDMAgeColor);
                colorRgb = lerp(colorRgb, ageRgb, _UseAgeColor * (1.0 - _UseDMAgeColor));
                colorRgb = lerp(colorRgb, metalRgb, _UseMetalColor);
                colorRgb = lerp(colorRgb, metalOxRgb, _UseMetalOxColor);
                o.color = float4(colorRgb, p.color.a);
                o.color.a = saturate(o.color.a);

                // Final on-screen point size: per-point size * global multiplier
                o.pointSize = p.size * _PointSize;

                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return i.color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}