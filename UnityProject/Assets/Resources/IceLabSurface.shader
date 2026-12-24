Shader "IceLab/Surface" {
 Properties { _MainTex("Texture", 2D) = "white" {} _BumpMap("Normal", 2D) = "bump" {} _RoughTex("Roughness", 2D) = "white" {} _UseRoughness("Use map", Range(0,1))=0 _Color("Tint", Color) = (1,1,1,1) _Glossiness("Smoothness", Range(0,1))=.4 }
 SubShader {
  Tags { "RenderType"="Opaque" }
  LOD 200
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows
  #pragma target 3.0
  fixed4 _Color;
  sampler2D _MainTex; sampler2D _BumpMap; sampler2D _RoughTex; half _UseRoughness;
  half _Glossiness;
  struct Input { float3 worldPos; float2 uv_MainTex; float2 uv_BumpMap; float2 uv_RoughTex; };
  void surf(Input IN, inout SurfaceOutputStandard o) {
   o.Albedo = _Color.rgb * tex2D(_MainTex, IN.uv_MainTex).rgb;
   o.Normal = UnpackNormal(tex2D(_BumpMap, IN.uv_BumpMap));
   o.Smoothness = lerp(_Glossiness,1-tex2D(_RoughTex, IN.uv_RoughTex).r,_UseRoughness);
   o.Metallic = 0;
   o.Alpha = 1;
  }
  ENDCG
 }
 FallBack "Diffuse"
}
