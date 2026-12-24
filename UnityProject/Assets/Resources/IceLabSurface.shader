Shader "IceLab/Surface" {
 Properties { _Color("Tint", Color) = (1,1,1,1) _Glossiness("Smoothness", Range(0,1))=.4 }
 SubShader {
  Tags { "RenderType"="Opaque" }
  LOD 200
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows
  #pragma target 3.0
  fixed4 _Color;
  half _Glossiness;
  struct Input { float3 worldPos; };
  void surf(Input IN, inout SurfaceOutputStandard o) {
   o.Albedo = _Color.rgb;
   o.Smoothness = _Glossiness;
   o.Metallic = 0;
   o.Alpha = 1;
  }
  ENDCG
 }
 FallBack "Diffuse"
}
