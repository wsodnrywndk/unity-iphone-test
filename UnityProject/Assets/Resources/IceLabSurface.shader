Shader "IceLab/Surface" {
 Properties { _MainTex("Texture", 2D) = "white" {} _Color("Tint", Color) = (1,1,1,1) _Glossiness("Smoothness", Range(0,1))=.4 }
 SubShader {
  Tags { "RenderType"="Opaque" }
  LOD 200
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows
  #pragma target 3.0
  fixed4 _Color;
  sampler2D _MainTex;
  half _Glossiness;
  struct Input { float3 worldPos; float2 uv_MainTex; };
  void surf(Input IN, inout SurfaceOutputStandard o) {
   o.Albedo = _Color.rgb * tex2D(_MainTex, IN.uv_MainTex).rgb;
   o.Smoothness = _Glossiness;
   o.Metallic = 0;
   o.Alpha = 1;
  }
  ENDCG
 }
 FallBack "Diffuse"
}
