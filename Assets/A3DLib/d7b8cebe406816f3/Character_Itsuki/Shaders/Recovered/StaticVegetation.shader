Shader "PipelineRecovered/StaticVegetation" {
Properties {
_MainTex("Albedo alpha",2D)="white"{} _Color("Tint",Color)=(1,1,1,1) _Cutoff("Cutoff",Range(0,1))=.5 _Intensity("Colour intensity",Float)=1 _RecoveryMode("Author colour formula",Float)=0
_GradientMap("Author shading gradient",2D)="white"{} _FillMap("Author fill",2D)="white"{} _FillImpact("Fill impact",Float)=0 _FillScale("Fill scale",Float)=1
_Masks("Author masks",2D)="black"{} _LeafTintTop("Leaf top",Color)=(1,1,1,1) _LeafTintBottom("Leaf bottom",Color)=(1,1,1,1) _StemTint("Stem",Color)=(1,1,1,1) _FlowerTint("Flower",Color)=(1,1,1,1) _Fruit("Fruit",Color)=(1,1,1,1) _AOTintVert("Vertex AO",Color)=(1,1,1,1) _CapTint1("Cap1",Color)=(1,1,1,1) _CapTint2("Cap2",Color)=(1,1,1,1) _AOTint("AO",Color)=(1,1,1,1) _SoilTint("Soil",Color)=(1,1,1,1) _GlobalTint("Global",Color)=(1,1,1,1) _FoliageLightColor("Light",Color)=(1,1,1,1) _FoliageDarkColor("Dark",Color)=(1,1,1,1)
}
SubShader { Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" } Cull Off
Pass { Tags { "LightMode"="ForwardBase" }
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "UnityCG.cginc"
#include "Lighting.cginc"
sampler2D _MainTex,_Masks,_GradientMap,_FillMap;float _FillImpact,_FillScale;float4 _MainTex_ST,_Masks_ST,_Color;float _Cutoff,_RecoveryMode,_Intensity;
float4 _LeafTintTop,_LeafTintBottom,_StemTint,_FlowerTint,_Fruit,_AOTintVert,_CapTint1,_CapTint2,_AOTint,_SoilTint,_GlobalTint,_FoliageLightColor,_FoliageDarkColor;
struct appdata {float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;float4 color:COLOR;};
struct v2f {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float3 normal:TEXCOORD1;float4 color:COLOR;float2 rawuv:TEXCOORD2;};
v2f vert(appdata v){v2f o;o.pos=UnityObjectToClipPos(v.vertex);o.uv=TRANSFORM_TEX(v.uv,_MainTex);o.rawuv=v.uv;o.normal=UnityObjectToWorldNormal(v.normal);o.color=v.color;return o;}
fixed4 frag(v2f i):SV_Target {
float4 c=tex2D(_MainTex,i.uv);clip(c.a-_Cutoff);float3 rgb=c.rgb*_Color.rgb*_Intensity;float4 mask=tex2D(_Masks,i.rawuv*_Masks_ST.xy+_Masks_ST.zw);
if(_RecoveryMode>.5&&_RecoveryMode<1.5){float stem=step(abs(mask.r-.25),.01),flower=step(abs(mask.r-.5),.02),fruit=step(abs(mask.r-.75),.02);float3 leaf=lerp(_AOTintVert.rgb,1,i.color.r)*lerp(_LeafTintBottom.rgb,_LeafTintTop.rgb,i.color.g);rgb=saturate(c.rgb*lerp(leaf,stem*_StemTint.rgb+flower*_FlowerTint.rgb+fruit*_Fruit.rgb,stem+flower+fruit));}
else if(_RecoveryMode>1.5&&_RecoveryMode<2.5){rgb=lerp(c.rgb*_StemTint.rgb,c.rgb*_CapTint2.rgb,mask.g);rgb=lerp(rgb,c.rgb*_CapTint1.rgb,mask.r);rgb=lerp(rgb*_AOTint.rgb,rgb,i.color.rgb);}
else if(_RecoveryMode>2.5&&_RecoveryMode<3.5)rgb=c.rgb*_SoilTint.rgb;
else if(_RecoveryMode>3.5&&_RecoveryMode<4.5)rgb=c.rgb*lerp(_FoliageLightColor.rgb,_FoliageDarkColor.rgb,i.rawuv.y);
else if(_RecoveryMode>4.5&&_RecoveryMode<5.5)rgb=i.color.rgb*_GlobalTint.rgb;
if(_RecoveryMode>5.5){float shade=saturate(.5+.5*dot(normalize(i.normal),normalize(_WorldSpaceLightPos0.xyz))+(tex2D(_FillMap,i.rawuv*_FillScale).r-.5)*_FillImpact);rgb=tex2D(_GradientMap,float2(shade,.5)).rgb;}
float light=.55+.45*abs(dot(normalize(i.normal),normalize(_WorldSpaceLightPos0.xyz)));return fixed4(rgb*light,1);}
ENDCG
} } Fallback Off }